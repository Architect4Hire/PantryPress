using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Media;

// PP6.1a (MED-001): which photos another module may name, against the migrated database. Only a ready photo of the entered
// site is; everything else is simply not in the answer. The other site is PostPhotosTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaReferencesTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Only_a_ready_photo_may_be_named()
    {
        var world = await _harness.SeedAsync("mrf-ready");
        var photos = Enum.GetValues<MediaStatus>().ToDictionary(s => s, s => MediaAssetRows.NewIn(world.A.Id, s));
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(photos.Values));

        var usable = await FindAsync(world.A.Id, [.. photos.Values.Select(p => p.Id), new MediaAssetId(Guid.NewGuid())]);

        Assert.Equal([photos[MediaStatus.Ready].Id], usable);
    }

    // Refused after it was ready (a late detection): it stops being one that may be named.
    [Fact]
    public async Task A_photo_refused_later_may_be_named_no_longer()
    {
        var world = await _harness.SeedAsync("mrf-late");
        var photo = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(photo));
        Assert.Equal([photo.Id], await FindAsync(world.A.Id, [photo.Id]));

        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo.Id).Reject(MediaProblem.Unreadable));

        Assert.Empty(await FindAsync(world.A.Id, [photo.Id]));
    }

    // A post may name more photos than a SQL command may have parameters (2,100), and may ask about one twice.
    [Fact]
    public async Task More_ids_than_a_command_may_have_parameters_are_asked_at_once()
    {
        var world = await _harness.SeedAsync("mrf-many");
        var ours = new[] { MediaAssetRows.NewReady(world.A.Id), MediaAssetRows.NewReady(world.A.Id) };
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(ours));
        var asked = Enumerable.Range(0, 24_000).Select(_ => new MediaAssetId(Guid.NewGuid())).ToList();

        var usable = await FindAsync(world.A.Id, [ours[0].Id, .. asked, ours[1].Id, ours[0].Id]);

        Assert.Equal(ours.Select(p => p.Id).ToHashSet(), usable);
    }

    // However many are asked about, the ids are one parameter beside the site's, so the query is one text with one plan.
    [Fact]
    public async Task The_ids_are_one_parameter_however_many_there_are()
    {
        var commands = new Commands();
        await using var harness = await TwoSiteHarness.CreateAsync(database, configure: options => options.AddInterceptors(commands));
        var world = await _harness.SeedAsync("mrf-one");

        foreach (var count in new[] { 1, 3, 40 })
        {
            await using var scope = harness.In(world.A.Id);
            await scope.ServiceProvider.GetRequiredService<IMediaReferences>().FindUsableAsync(
                [.. Enumerable.Range(0, count).Select(_ => new MediaAssetId(Guid.NewGuid()))],
                CancellationToken.None);
        }

        var sent = commands.Sent.Where(c => c.Text.Contains("[MediaAssets]", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, sent.Count);
        Assert.Single(sent.Select(c => c.Text).Distinct(StringComparer.Ordinal));
        Assert.All(sent, c => Assert.Equal(2, c.Parameters));
    }

    [Fact]
    public async Task Nothing_asked_is_nothing_answered()
    {
        var world = await _harness.SeedAsync("mrf-none");

        Assert.Empty(await FindAsync(world.A.Id, []));
    }

    private async Task<IReadOnlySet<MediaAssetId>> FindAsync(SiteId site, IReadOnlyCollection<MediaAssetId> ids)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IMediaReferences>().FindUsableAsync(ids, CancellationToken.None);
    }

    private sealed class Commands : DbCommandInterceptor
    {
        public List<(string Text, int Parameters)> Sent { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((command.CommandText, command.Parameters.Count));
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
