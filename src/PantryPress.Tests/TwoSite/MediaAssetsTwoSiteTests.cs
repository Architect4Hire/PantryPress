using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.TwoSite;

// PP6.1: a photo is site-owned (PP-D06), in the two-site world (tenancy.md, "Two-site test"). The table owes the floor - the
// filter, the stamp, and the token hold through its set - and what it adds: two sites may hold the very same id and the very
// same file, a write on one never reaches the other's, and no row can point at another site's file. The read that says
// which photos a post may name is PostPhotosTwoSiteTests' (PP6.1a); the library's routes owe their own (PP6.6).
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaAssetsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_photo_is_isolated()
    {
        var world = await _harness.SeedAsync("mda-iso");

        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var asset = MediaAssetRows.NewStaged();
                db.Add(asset);
                return Task.FromResult(asset);
            },
            set => set.SetProperty(m => m.Caption, "Changed"),
            m => m.Caption = "Changed");
    }

    // The key leads with the site, and a file's hash names nothing across sites: both sites hold the same id and the same
    // file, and each finds only its own, by either. Deleting A's leaves B's exactly as it was written.
    [Fact]
    public async Task Two_sites_may_hold_the_same_id_and_file_and_each_reaches_only_its_own()
    {
        var world = await _harness.SeedAsync("mda-same");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = MediaAssetRows.NewReady(world.A.Id, id);
        var b = MediaAssetRows.NewReady(world.B.Id, id);
        (a.Caption, b.Caption) = ("A's", "B's");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        await using (var scope = _harness.In(world.A.Id))
        {
            var set = Db(scope).Set<MediaAsset>();
            Assert.Equal("A's", (await set.AsNoTracking().SingleAsync(m => m.Id == id)).Caption);
            Assert.Equal("A's", (await set.AsNoTracking().SingleAsync(m => m.ContentHash == a.ContentHash)).Caption);
            Assert.Equal(1, await set.Where(m => m.ContentHash == a.ContentHash).ExecuteUpdateAsync(s => s.SetProperty(m => m.Credit, "A")));
            Assert.Equal(1, await set.Where(m => m.Id == id).ExecuteDeleteAsync());
        }

        await using (var scope = _harness.In(world.B.Id))
        {
            var read = await Db(scope).Set<MediaAsset>().AsNoTracking().SingleAsync(m => m.ContentHash == a.ContentHash);
            Assert.Equal((world.B.Id, id, "B's", "Photo: Sam", $"{world.B.Id}/{id}"), (read.SiteId, read.Id, read.Caption, read.Credit, read.OriginalBlob));
        }
    }

    // Nothing makes a file unique on a site either: one site may hold the same file twice, with its own words for each.
    [Fact]
    public async Task One_site_may_hold_the_same_file_twice()
    {
        var world = await _harness.SeedAsync("mda-twice");

        await _harness.ChangeAsync(
            world.A.Id,
            db => db.AddRange(MediaAssetRows.NewReady(world.A.Id), MediaAssetRows.NewReady(world.A.Id)));

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(2, await Db(scope).Set<MediaAsset>().CountAsync());
    }

    // The row's own site and id are what its blob name must be, so B can never be made to point at A's file: not on the way
    // in - even for the very same id - not by a later save, and not past EF Core.
    [Fact]
    public async Task A_photo_never_points_at_another_sites_file()
    {
        var world = await _harness.SeedAsync("mda-blob");
        var a = MediaAssetRows.NewReady(world.A.Id);
        var b = MediaAssetRows.NewStaged();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        AssertRefused(await Assert.ThrowsAsync<DbUpdateException>(
            () => _harness.ChangeAsync(world.B.Id, db => db.Add(MediaAssetRows.NewReady(world.A.Id, a.Id)))));
        AssertRefused(await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(world.B.Id, db =>
        {
            var row = db.Set<MediaAsset>().Single(m => m.Id == b.Id);
            MediaAssetRows.Plant(row, nameof(MediaAsset.OriginalBlob), a.OriginalBlob);
            MediaAssetRows.Plant(row, nameof(MediaAsset.Status), MediaStatus.Accepted);
        })));
        AssertRefused(await Assert.ThrowsAsync<SqlException>(async () =>
        {
            await using var scope = _harness.In(world.B.Id);
            await Db(scope).Set<MediaAsset>().Where(m => m.Id == b.Id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.OriginalBlob, a.OriginalBlob)
                .SetProperty(m => m.Status, MediaStatus.Accepted));
        }));

        await using var after = _harness.In(world.B.Id);
        var read = await Db(after).Set<MediaAsset>().AsNoTracking().SingleAsync();
        Assert.Equal((b.Id, null, MediaStatus.Staged), (read.Id, read.OriginalBlob, read.Status));
    }

    private static void AssertRefused(Exception error)
    {
        var sql = Assert.IsType<SqlException>(error is DbUpdateException ? error.InnerException : error);
        Assert.Equal(CheckViolation, sql.Number);
        Assert.Contains($"\"{MediaAssetConfiguration.OriginalBlobConstraintName}\"", sql.Message, StringComparison.Ordinal);
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
