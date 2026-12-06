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

// PP6.4, tenancy.md rules 8 and 10: a photo is read on the site its message was staged under and no other. A reading staged
// under site B naming A's accepted photo opens nothing and decides nothing - exactly as a random id does; the same photo id on
// both sites reads each site's own original into its own copy, and refuses each on its own; and a removal under B never takes
// A's copy. Every file is named from the entered site, so the original read and the copy written or removed are B's.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaNormalizeTwoSiteTests : IAsyncLifetime
{
    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaStaging _staging = new();
    private readonly InMemoryMediaOriginals _originals = new();
    private readonly InMemoryMediaNormalized _normalized = new();
    private readonly InMemoryMediaPublic _public = new();
    private TwoSiteHarness _harness = null!;
    private ServiceProvider _worker = null!;

    public MediaNormalizeTwoSiteTests(MigratedDatabase database) => _database = database;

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

    // B's reading naming A's accepted photo is a reading of no photo: indistinguishable from a random id. Nothing is opened,
    // nothing written, and A's photo is untouched - still accepted, version and all.
    [Fact]
    public async Task A_reading_under_B_naming_As_photo_opens_and_decides_nothing()
    {
        var world = await _harness.SeedAsync("mnt-cross");
        var photo = await AcceptedAsync(world.A.Id, new MediaAssetId(Guid.NewGuid()), Readable(30, 20));
        var before = await RowAsync(world.A.Id, photo);

        await DeliverAsync(photo, world.B.Id);
        await DeliverAsync(new MediaAssetId(Guid.NewGuid()), world.B.Id);

        Assert.Equal((0, 0), (_originals.Opens, _normalized.Opens));
        Assert.Empty(_normalized.Files);
        var after = await RowAsync(world.A.Id, photo);
        Assert.Equal(MediaStatus.Accepted, after.Status);
        Assert.Equal(before.Version, after.Version);
        Assert.Empty(await RowsAsync(world.B.Id));
        Assert.Empty(await RemovalMessagesAsync(world.B.Id));
    }

    // A refused photo's reading removes a copy left behind - but only its own site's: B's reading naming A's refused photo, its
    // copy still there, is a reading of no photo, and A's copy stays exactly as it was. (Since PP6.6 a reading of no photo
    // removes a copy by the delivery's own site and the id, which is B's name and holds nothing.)
    [Fact]
    public async Task A_reading_under_B_naming_As_refused_photo_removes_nothing()
    {
        var world = await _harness.SeedAsync("mnt-cross-refused");
        var id = new MediaAssetId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(MediaAssetRows.NewIn(world.A.Id, MediaStatus.Rejected, id)));
        _normalized.Put(world.A.Id, id, [1, 2, 3]);

        await DeliverAsync(id, world.B.Id);

        Assert.Equal([MediaAsset.OriginalBlobName(world.A.Id, id)], _normalized.Files.Keys);
        Assert.Equal([1, 2, 3], _normalized.Files[MediaAsset.OriginalBlobName(world.A.Id, id)]);

        // A's own reading does finish the job.
        await DeliverAsync(id, world.A.Id);
        Assert.Empty(_normalized.Files);
    }

    // The same id on both sites - a readable original on A, an unreadable one on B - each reading reads its own site's
    // original: A ready at its own size with its copy under A's folder alone, B refused with its removal staged on B alone.
    [Fact]
    public async Task Twins_are_each_read_from_their_own_sites_original()
    {
        var world = await _harness.SeedAsync("mnt-twins");
        var id = new MediaAssetId(Guid.NewGuid());
        await AcceptedAsync(world.A.Id, id, Readable(30, 20));
        await AcceptedAsync(world.B.Id, id, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 3_000));

        await DeliverAsync(id, world.B.Id);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.B.Id, id)).Status);
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, id)).Status);
        Assert.Empty(_normalized.Files);

        await DeliverAsync(id, world.A.Id);

        var a = await RowAsync(world.A.Id, id);
        Assert.Equal((MediaStatus.Ready, 30, 20), (a.Status, a.Width, a.Height));
        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.B.Id, id)).Status);
        Assert.Equal([MediaAsset.OriginalBlobName(world.A.Id, id)], _normalized.Files.Keys);
        Assert.Single(await RemovalMessagesAsync(world.B.Id));
        Assert.Empty(await RemovalMessagesAsync(world.A.Id));

        // ...and A's reading staged the making of what readers are sent (PP6.5) under A's site alone, never B's, which was
        // refused and owes none (tenancy.md rule 10: an outbox message carries SiteScope.Current).
        Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Empty(await MessagesAsync(world.B.Id, MediaDerivativesDueMessage.OutboxType));
    }

    // A copy found under B's folder is B's own, never A's: B's reading measures what is under B's name and A's copy - kept, of
    // another size - plays no part, and stays exactly as it was.
    [Fact]
    public async Task A_kept_copy_is_only_ever_its_own_sites()
    {
        var world = await _harness.SeedAsync("mnt-kept");
        var id = new MediaAssetId(Guid.NewGuid());
        await AcceptedAsync(world.B.Id, id, Readable(30, 20));
        var aCopy = Readable(77, 11);
        _normalized.Put(world.A.Id, id, aCopy);

        await DeliverAsync(id, world.B.Id);

        var b = await RowAsync(world.B.Id, id);
        Assert.Equal((MediaStatus.Ready, 30, 20), (b.Status, b.Width, b.Height));
        Assert.Same(aCopy, _normalized.Files[MediaAsset.OriginalBlobName(world.A.Id, id)]);
        Assert.Equal(new PhotoSize(30, 20), NormalizedHeader.Read(_normalized.Files[MediaAsset.OriginalBlobName(world.B.Id, id)]));
    }

    // A removal staged under B - for B's own refused twin - takes B's copy and never A's, which is ready and keeps its copy.
    [Fact]
    public async Task A_removal_under_B_never_takes_As_copy()
    {
        var world = await _harness.SeedAsync("mnt-removal");
        var id = new MediaAssetId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(MediaAssetRows.NewIn(world.A.Id, MediaStatus.Ready, id)));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(MediaAssetRows.NewIn(world.B.Id, MediaStatus.Rejected, id)));
        _normalized.Put(world.A.Id, id, [1, 2, 3]);
        _normalized.Put(world.B.Id, id, [4, 5, 6]);

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaFileRemovalMessage(id.Value), world.B.Id);

        Assert.Equal([MediaAsset.OriginalBlobName(world.A.Id, id)], _normalized.Files.Keys);
        Assert.Equal([1, 2, 3], _normalized.Files[MediaAsset.OriginalBlobName(world.A.Id, id)]);
    }

    private static byte[] Readable(int width, int height) => TestPhotos.Convert(TestPhotos.Png(width, height), MagickFormat.Jpeg);

    private Task DeliverAsync(MediaAssetId photo, SiteId site) =>
        MediaScanWorkerTests.DeliverAsync(_worker, new MediaNormalizeDueMessage(photo.Value), site);

    // An accepted photo of the site with the given id and original, as the scan leaves one.
    private async Task<MediaAssetId> AcceptedAsync(SiteId site, MediaAssetId id, byte[] original)
    {
        await _harness.ChangeAsync(site, db => db.Add(MediaAssetRows.NewIn(site, MediaStatus.Accepted, id)));
        _originals.Put(site, id, original);
        return id;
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

    private Task<List<OutboxMessage>> RemovalMessagesAsync(SiteId site) =>
        MessagesAsync(site, MediaFileRemovalMessage.OutboxType);

    private async Task<List<OutboxMessage>> MessagesAsync(SiteId site, string type)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }
}
