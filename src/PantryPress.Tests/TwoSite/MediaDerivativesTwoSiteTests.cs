using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using ImageMagick;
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
using PantryPress.MigrationService;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.TwoSite;

// PP6.5, tenancy.md rules 8 and 10: a photo's files are made on the site its message was staged under and no other, and every
// file's name leads with that site. A making staged under site B naming A's ready photo reads nothing and keeps nothing -
// exactly as a random id does; the same file held by both sites is kept under two unrelated folders, so a public address
// proves nothing about who else holds it; and neither making nor removing B's ever touches A's.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaDerivativesTwoSiteTests : IAsyncLifetime
{
    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaStaging _staging = new();
    private readonly InMemoryMediaOriginals _originals = new();
    private readonly InMemoryMediaNormalized _normalized = new();
    private readonly InMemoryMediaPublic _public = new();
    private TwoSiteHarness _harness = null!;
    private ServiceProvider _worker = null!;

    public MediaDerivativesTwoSiteTests(MigratedDatabase database) => _database = database;

    public async Task InitializeAsync()
    {
        var connection = await _database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName)
            ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");
        _harness = await TwoSiteHarness.CreateAsync(_database, domainServices: MediaUploadFacadeTests.UseStaging(_staging));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddAccountsIdentitySchema();
        services.AddPantryPressDbContext((_, options) => options.UseSqlServer(connection, MigrationServiceExtensions.UseMigrationsAssembly));
        services.AddApplicationClock();
        services.AddIdempotency(new ConfigurationBuilder().Build());
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddMediaScanning(useDevelopmentScanner: false);
        services.AddMediaNormalizing();
        services.AddMediaDerivatives();
        services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true"));
        services.Replace(ServiceDescriptor.Singleton<IMediaStaging>(_staging));
        services.Replace(ServiceDescriptor.Singleton<IMediaOriginals>(_originals));
        services.Replace(ServiceDescriptor.Singleton<IMediaNormalized>(_normalized));
        services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
        services.Replace(ServiceDescriptor.Singleton<IMediaScanVerdicts>(new ScriptedScanVerdicts(_staging)));
        services.AddOutboxDispatcher(new ConfigurationBuilder().Build());
        _worker = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public async Task DisposeAsync()
    {
        await _worker.DisposeAsync();
        await _harness.DisposeAsync();
    }

    // B's making naming A's ready photo is a making of no photo: indistinguishable from a random id. Nothing is listed, read,
    // or kept, and A's photo and its files are untouched.
    [Fact]
    public async Task A_making_under_B_naming_As_photo_reads_and_keeps_nothing()
    {
        var world = await _harness.SeedAsync("mdt-cross");
        var id = new MediaAssetId(Guid.NewGuid());
        var row = await ReadyAsync(world.A.Id, id);
        var before = await RowAsync(world.A.Id, id);

        await DeliverAsync(id, world.B.Id);
        await DeliverAsync(new MediaAssetId(Guid.NewGuid()), world.B.Id);

        Assert.Equal((0, 0, 0), (_public.Lists, _public.Keeps, _normalized.Opens));
        Assert.Empty(_public.Files);
        var after = await RowAsync(world.A.Id, id);
        Assert.Equal(MediaStatus.Ready, after.Status);
        Assert.Equal(before.Version, after.Version);
        Assert.Empty(await RowsAsync(world.B.Id));

        // A's own making does send it, under A's folder alone.
        await DeliverAsync(id, world.A.Id);
        Assert.All(_public.Files.Keys, name => Assert.StartsWith($"{world.A.Id.Value:D}/", name, StringComparison.Ordinal));
        Assert.NotEmpty(_public.NamesIn(world.A.Id, Folder(world.A.Id, row)));
    }

    // The very same file on both sites: two unrelated folders, so a public address says nothing about who else holds it, and
    // one site's files are never the other's.
    [Fact]
    public async Task The_same_file_on_both_sites_is_kept_under_two_unrelated_folders()
    {
        var world = await _harness.SeedAsync("mdt-same-file");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = await ReadyAsync(world.A.Id, id);
        var b = await ReadyAsync(world.B.Id, id);
        Assert.Equal(a.ContentHash, b.ContentHash);

        await DeliverAsync(id, world.A.Id);
        await DeliverAsync(id, world.B.Id);

        var (folderA, folderB) = (Folder(world.A.Id, a), Folder(world.B.Id, b));
        Assert.NotEqual(folderA, folderB);
        Assert.Equal(_public.NamesIn(world.A.Id, folderA), _public.NamesIn(world.B.Id, folderB));
        Assert.NotEmpty(_public.NamesIn(world.A.Id, folderA));

        // Every name is under its own site, and no name of A's is ever under B's prefix.
        Assert.Empty(_public.NamesIn(world.B.Id, folderA));
        Assert.Empty(_public.NamesIn(world.A.Id, folderB));
    }

    // ...and making B's leaves A's exactly as they were, even where the two sites' photos share an id and a file.
    [Fact]
    public async Task Making_Bs_files_leaves_As_alone()
    {
        var world = await _harness.SeedAsync("mdt-leave");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = await ReadyAsync(world.A.Id, id);
        var b = await ReadyAsync(world.B.Id, id);
        await DeliverAsync(id, world.A.Id);
        var before = _public.NamesIn(world.A.Id, Folder(world.A.Id, a))
            .ToDictionary(n => n, n => _public.Files[MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), n)].Content);

        await DeliverAsync(id, world.B.Id);

        foreach (var (name, content) in before)
        {
            Assert.Same(content, _public.Files[MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), name)].Content);
        }

        Assert.NotEmpty(_public.NamesIn(world.B.Id, Folder(world.B.Id, b)));
    }

    // A refused photo's making removes files left behind - but only its own site's: B's making naming A's refused photo is a
    // making of no photo, and A's files stay exactly as they were.
    [Fact]
    public async Task A_making_under_B_naming_As_refused_photo_removes_nothing()
    {
        var world = await _harness.SeedAsync("mdt-cross-refused");
        var id = new MediaAssetId(Guid.NewGuid());
        var row = MediaAssetRows.NewIn(world.A.Id, MediaStatus.Rejected, id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        _public.Put(world.A.Id, Folder(world.A.Id, row), "w320.jpg", [1, 2, 3]);

        await DeliverAsync(id, world.B.Id);

        Assert.Equal(0, _public.Removals);
        Assert.Equal([1, 2, 3], _public.Files[MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, row), "w320.jpg")].Content);

        // A's own making does finish the job.
        await DeliverAsync(id, world.A.Id);
        Assert.Empty(_public.Files);
    }

    // A removal staged under B - for B's own refused twin, holding the very same file - takes B's files and never A's, which
    // is ready and keeps its own.
    [Fact]
    public async Task A_removal_under_B_never_takes_As_files()
    {
        var world = await _harness.SeedAsync("mdt-removal");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = MediaAssetRows.NewIn(world.A.Id, MediaStatus.Ready, id);
        var b = MediaAssetRows.NewIn(world.B.Id, MediaStatus.Rejected, id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));
        _public.Put(world.A.Id, Folder(world.A.Id, a), "w320.jpg", [1, 2, 3]);
        _public.Put(world.B.Id, Folder(world.B.Id, b), "w320.jpg", [4, 5, 6]);

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaFileRemovalMessage(id.Value), world.B.Id);

        Assert.Equal([MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), "w320.jpg")], _public.Files.Keys);
        Assert.Equal([1, 2, 3], _public.Files[MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), "w320.jpg")].Content);
    }

    // What is already kept under B's folder is B's own: B's making counts only its own site's files, and A's - the same names
    // under A's folder - never stand in for them.
    [Fact]
    public async Task Files_already_kept_are_only_ever_their_own_sites()
    {
        var world = await _harness.SeedAsync("mdt-kept");
        var id = new MediaAssetId(Guid.NewGuid());
        var a = await ReadyAsync(world.A.Id, id);
        var b = await ReadyAsync(world.B.Id, id);
        var plan = MediaDerivatives.Plan(a.Width!.Value, a.Height!.Value, a.FocalX, a.FocalY);
        foreach (var variant in plan)
        {
            _public.Put(world.A.Id, Folder(world.A.Id, a), variant.Name, [9]);
        }

        await DeliverAsync(id, world.B.Id);

        Assert.Equal(plan.Count, _public.Keeps);
        Assert.Equal(plan.Select(v => v.Name).Order(StringComparer.Ordinal), _public.NamesIn(world.B.Id, Folder(world.B.Id, b)));
        Assert.All(plan, v => Assert.Equal([9], _public.Files[MediaDerivatives.BlobName(world.A.Id, Folder(world.A.Id, a), v.Name)].Content));
    }

    private static string Folder(SiteId site, MediaAsset row) => MediaDerivatives.Folder(site, row.Id, row.ContentHash);

    private Task DeliverAsync(MediaAssetId photo, SiteId site) =>
        MediaScanWorkerTests.DeliverAsync(_worker, new MediaDerivativesDueMessage(photo.Value), site);

    // A ready photo of the site with the given id, its normalized copy a small readable one, as a reading leaves it.
    private async Task<MediaAsset> ReadyAsync(SiteId site, MediaAssetId id)
    {
        var row = MediaAssetRows.NewReady(site, id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Width), 300);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Height), 200);
        await _harness.ChangeAsync(site, db => db.Add(row));
        _normalized.Put(site, id, TestPhotos.Convert(TestPhotos.Png(300, 200), MagickFormat.Jpeg));
        return row;
    }

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>()
            .AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<List<MediaAsset>> RowsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().AsNoTracking().ToListAsync();
    }
}
