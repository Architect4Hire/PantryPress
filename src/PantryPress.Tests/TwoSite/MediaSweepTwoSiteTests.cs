using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Idempotency;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Posts;
using PantryPress.MigrationService;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.TwoSite;

// PP6.7, tenancy.md rules 1, 8, and 10: the sweep and the uses index, site by site. A sweep lists and removes only under the
// site its message was staged under: one under B naming A's photo - its id and its hash - is a sweep of no photo, and A's
// files, every one past its grace, stay; the same id and file on both sites are two photos, and sweeping B's leftovers never
// touches A's; and what a sweep stages again carries the site it ran under. The uses index is site-owned: in the floor, and a
// photo's uses on one site say nothing on the other.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaSweepTwoSiteTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Old = Start - TimeSpan.FromDays(60);

    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaPublic _public = new();
    private TwoSiteHarness _harness = null!;
    private ServiceProvider _worker = null!;

    public MediaSweepTwoSiteTests(MigratedDatabase database) => _database = database;

    public async Task InitializeAsync()
    {
        var connection = await _database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName)
            ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");
        _harness = await TwoSiteHarness.CreateAsync(_database);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddAccountsIdentitySchema();
        services.AddPantryPressDbContext((_, options) => options.UseSqlServer(connection, MigrationServiceExtensions.UseMigrationsAssembly));
        services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Start));
        services.AddApplicationClock();
        services.AddIdempotency(new ConfigurationBuilder().Build());
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddMediaSweep(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Remove"] = "true" }).Build());
        services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
        services.AddOutboxDispatcher(new ConfigurationBuilder().Build());
        _worker = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        // Tests in this collection run one at a time; sweeps other tests left pending are not this class's to deliver.
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .Where(m => m.Type == MediaSweepDueMessage.OutboxType && m.State == OutboxState.Pending)
            .ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        await _worker.DisposeAsync();
        await _harness.DisposeAsync();
    }

    // B's sweep naming A's ready photo by its id and its hash: on B there is no such photo, so it reads as gone - and its
    // folders are named under B, where nothing of A's is. A's files, every one past its grace and an old pin among them, stay.
    [Fact]
    public async Task A_sweep_under_B_naming_As_photo_removes_nothing_of_As()
    {
        var world = await _harness.SeedAsync("mst-cross");
        var a = await ReadyWithFilesAsync(world.A.Id, new MediaAssetId(Guid.NewGuid()));
        var before = _public.Files.Keys.Order(StringComparer.Ordinal).ToList();

        await SweepAsync(world.B.Id, a);

        Assert.Equal(before, _public.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0, _public.Removals);

        // A's own sweep takes A's old pin, and only it.
        await SweepAsync(world.A.Id, a);
        Assert.DoesNotContain(MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), "pin-100-100.jpg"), _public.Files.Keys);
        Assert.Equal(before.Count - 1, _public.Files.Count);
    }

    // The same id and the same file on both sites: A's photo ready, B's deleted with its files left behind. B's sweep takes
    // B's leftovers, from B's folder, and every file of A's stays.
    [Fact]
    public async Task Sweeping_Bs_leftovers_never_touches_As_twin()
    {
        var world = await _harness.SeedAsync("mst-twin");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = await ReadyWithFilesAsync(world.A.Id, id);
        var bFolder = MediaDerivatives.Folder(world.B.Id, id, a.ContentHash);
        _public.Put(world.B.Id, bFolder, "w320.jpg", Old);
        _public.Put(world.B.Id, bFolder, "pin-100-100.jpg", Old);
        var aFiles = _public.NamesIn(world.A.Id, Folder(world.A.Id, a));

        await SweepAsync(world.B.Id, a);

        Assert.Empty(_public.NamesIn(world.B.Id, bFolder));
        Assert.Equal(aFiles, _public.NamesIn(world.A.Id, Folder(world.A.Id, a)));
        Assert.All(_public.Files.Keys, key => Assert.StartsWith($"{world.A.Id.Value:D}/", key, StringComparison.Ordinal));
    }

    // What a sweep stages again for later carries the site it ran under, and no other.
    [Fact]
    public async Task A_sweep_staged_again_carries_its_own_site()
    {
        var world = await _harness.SeedAsync("mst-again");
        var id = new MediaAssetId(Guid.NewGuid());
        var hash = MediaAssetRows.Hash("young leftovers");
        _public.Put(world.B.Id, MediaDerivatives.Folder(world.B.Id, id, hash), "w320.jpg", Start - TimeSpan.FromDays(1));

        await using (var scope = _harness.In(world.B.Id))
        {
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(
                new MediaSweepDueMessage(id.Value, Convert.ToHexStringLower(hash)),
                SiteScope.Current,
                Start);
            await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().SaveChangesAsync();
        }

        while (await _worker.GetRequiredService<PantryPress.Worker.Outbox.OutboxProcessor>().RunOnceAsync(CancellationToken.None) > 0)
        {
        }

        // A succeeded message's payload is cleared, so the sweeps are told by their site: each test seeds sites of its own.
        var sweeps = await MessagesAsync(MediaSweepDueMessage.OutboxType, world.B.Id);
        Assert.Equal(2, sweeps.Count);
        Assert.Empty(await MessagesAsync(MediaSweepDueMessage.OutboxType, world.A.Id));
        Assert.All(sweeps, m => Assert.Equal(world.B.Id.Value, m.SiteId));
        Assert.Single(sweeps, m => m.State == OutboxState.Pending);
    }

    // The uses index is site-owned: in the floor - A's rows read, changed, and removed by A alone.
    [Fact]
    public async Task The_uses_index_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("mst-index");
        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<PostPhotoUse>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewDraft($"uses-{Guid.NewGuid():N}");
                db.Add(post);
                var use = new PostPhotoUse { PostId = post.Id, MediaAssetId = new MediaAssetId(Guid.NewGuid()), Place = PostPhotoPlace.Body };
                db.Add(use);
                return Task.FromResult(use);
            },
            set => set.SetProperty(u => u.Place, PostPhotoPlace.Published),
            _ => { });
    }

    private async Task<MediaAsset> ReadyWithFilesAsync(SiteId site, MediaAssetId id)
    {
        var row = MediaAssetRows.NewReady(site, id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.FocalMovedAt), Old);
        await _harness.ChangeAsync(site, db => db.Add(row));
        foreach (var variant in MediaDerivatives.Plan(row.Width!.Value, row.Height!.Value, row.FocalX, row.FocalY))
        {
            _public.Put(site, Folder(site, row), variant.Name, Old);
        }

        _public.Put(site, Folder(site, row), "pin-100-100.jpg", Old);
        return row;
    }

    private static string Folder(SiteId site, MediaAsset row) => MediaDerivatives.Folder(site, row.Id, row.ContentHash);

    private Task SweepAsync(SiteId site, MediaAsset photo) =>
        MediaScanWorkerTests.DeliverAsync(_worker, new MediaSweepDueMessage(photo.Id.Value, Convert.ToHexStringLower(photo.ContentHash)), site);

    private async Task<List<OutboxMessage>> MessagesAsync(string type, SiteId site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }
}
