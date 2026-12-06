using System.Text.Json;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Audit;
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
using PantryPress.Domain.Modules.Media.Repositories;
using PantryPress.MigrationService;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.TwoSite;

// PP6.3, tenancy.md rules 8 and 10: the scan gate works on the site its message was staged under and no other. A message
// staged under site B naming A's photo reads no result, copies nothing, and decides nothing - exactly as a random id does;
// the same photo id on both sites reaches each site's own file and its own result; and a removal under B never touches A's
// files. Every file is named from the entered site, so the result read, the bytes copied, and the files removed are B's.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaScanTwoSiteTests : IAsyncLifetime
{
    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaStaging _staging = new();
    private readonly InMemoryMediaOriginals _originals = new();
    private readonly InMemoryMediaNormalized _normalized = new();
    private readonly InMemoryMediaPublic _public = new();
    private readonly ScriptedScanVerdicts _verdicts;
    private TwoSiteHarness _harness = null!;
    private ServiceProvider _worker = null!;

    public MediaScanTwoSiteTests(MigratedDatabase database)
    {
        _database = database;
        _verdicts = new ScriptedScanVerdicts(_staging);
    }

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
        services.Replace(ServiceDescriptor.Singleton<IMediaStaging>(_staging));
        services.Replace(ServiceDescriptor.Singleton<IMediaOriginals>(_originals));
        services.Replace(ServiceDescriptor.Singleton<IMediaNormalized>(_normalized));
        services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
        services.Replace(ServiceDescriptor.Singleton<IMediaScanVerdicts>(_verdicts));
        services.AddOutboxDispatcher(new ConfigurationBuilder().Build());
        _worker = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public async Task DisposeAsync()
    {
        await _worker.DisposeAsync();
        await _harness.DisposeAsync();
    }

    // B's scan naming A's real photo is a scan of no photo: indistinguishable from a random id, and A's photo, its file, and
    // its result are untouched - whether A's result is clean or malicious.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_scan_under_B_naming_As_photo_reads_and_decides_nothing(bool aIsMalicious)
    {
        var world = await _harness.SeedAsync("mst-cross");
        var photo = await UploadAsync(world.A.Id, world.A.Owner);
        if (aIsMalicious)
        {
            _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Malicious);
        }

        var before = await RowAsync(world.A.Id, photo);
        var file = _staging.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)];

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaScanDueMessage(photo.Value), world.B.Id);
        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaScanDueMessage(Guid.NewGuid()), world.B.Id);

        Assert.Equal(0, _verdicts.Reads);
        Assert.Empty(_originals.Files);
        var after = await RowAsync(world.A.Id, photo);
        Assert.Equal(MediaStatus.Staged, after.Status);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(file, _staging.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);
        Assert.Empty(await RowsAsync(world.B.Id));
    }

    // The same id on both sites - malicious on A, clean on B - each scan reads its own site's file and result: A refused with
    // nothing kept, B accepted with B's own bytes, and each delivery only ever under its own site's folder.
    [Fact]
    public async Task Twins_are_each_decided_by_their_own_sites_file_and_result()
    {
        var world = await _harness.SeedAsync("mst-twins");
        var id = new MediaAssetId(Guid.NewGuid());
        var aFile = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 6_000);
        var bFile = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 7_000);
        await StageTwinAsync(world.A.Id, id, aFile);
        await StageTwinAsync(world.B.Id, id, bFile);
        _verdicts.Set(world.A.Id, id, MediaScanVerdict.Malicious);

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaScanDueMessage(id.Value), world.B.Id);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.B.Id, id)).Status);
        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, id)).Status);
        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, id)], _originals.Files.Keys);
        Assert.Equal(bFile, _originals.Files[MediaAsset.OriginalBlobName(world.B.Id, id)]);
        Assert.Equal(aFile, _staging.Files[MediaAsset.OriginalBlobName(world.A.Id, id)]);

        // The reading B's acceptance staged (PP6.4) is B's alone, for its own twin.
        var reading = Assert.Single(await MessagesAsync(world.B.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal(id.Value, JsonSerializer.Deserialize<MediaNormalizeDueMessage>(reading.Payload!, OutboxRules.Json)!.AssetId);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaScanDueMessage(id.Value), world.A.Id);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, id)).Status);
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.B.Id, id)).Status);
        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, id)], _originals.Files.Keys);

        // The refusal's removal and its audit entry are A's, never B's (tenancy.md, operator tables).
        Assert.Single(await RemovalMessagesAsync(world.A.Id));
        Assert.Empty(await RemovalMessagesAsync(world.B.Id));
        Assert.Single(await MalwareEntriesAsync(world.A.Id));
        Assert.Empty(await MalwareEntriesAsync(world.B.Id));
        Assert.Empty(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
    }

    // A removal staged under B naming A's refused photo - or B's own twin, which is accepted, not refused - removes nothing
    // anywhere; A's own removal takes A's files and leaves B's twin, original included.
    [Fact]
    public async Task A_removal_under_B_never_touches_As_files()
    {
        var world = await _harness.SeedAsync("mst-removal");
        var id = new MediaAssetId(Guid.NewGuid());
        await StageTwinAsync(world.A.Id, id, MediaUploadFacadeTests.Photo(MediaType.Png, 3_000), MediaStatus.Rejected);
        await StageTwinAsync(world.B.Id, id, MediaUploadFacadeTests.Photo(MediaType.Png, 4_000), MediaStatus.Accepted);
        _originals.Put(world.A.Id, id, [1, 2, 3]);
        _originals.Put(world.B.Id, id, [4, 5, 6]);
        _normalized.Put(world.A.Id, id, [7, 8, 9]);
        _normalized.Put(world.B.Id, id, [10, 11, 12]);

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaFileRemovalMessage(id.Value), world.B.Id);

        Assert.Contains(MediaAsset.OriginalBlobName(world.A.Id, id), _staging.Files.Keys);
        Assert.Contains(MediaAsset.OriginalBlobName(world.B.Id, id), _staging.Files.Keys);
        Assert.Equal(2, _originals.Files.Count);
        Assert.Equal(2, _normalized.Files.Count);
        Assert.Equal((0, 0, 0), (_staging.Removals, _originals.Removals, _normalized.Removals));

        await MediaScanWorkerTests.DeliverAsync(_worker, new MediaFileRemovalMessage(id.Value), world.A.Id);

        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, id)], _staging.Files.Keys);
        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, id)], _originals.Files.Keys);
        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, id)], _normalized.Files.Keys);
        Assert.Equal([4, 5, 6], _originals.Files[MediaAsset.OriginalBlobName(world.B.Id, id)]);
        Assert.Equal([10, 11, 12], _normalized.Files[MediaAsset.OriginalBlobName(world.B.Id, id)]);
    }

    // PP6.6: a deleted photo's removal works on the site it was staged under alone. The same id on both sites, A's still there
    // and B's deleted: B's message - carrying A's hash, as a forged one would - removes B's files and nothing of A's, and the
    // same message under A finds A's row and removes nothing.
    [Fact]
    public async Task A_deleted_photos_removal_under_B_never_touches_As_files()
    {
        var world = await _harness.SeedAsync("mst-deleted");
        var id = new MediaAssetId(Guid.NewGuid());
        var aFile = MediaUploadFacadeTests.Photo(MediaType.Png, 3_000);
        await StageTwinAsync(world.A.Id, id, aFile, MediaStatus.Staged);
        await _staging.StageAsync(world.B.Id, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Png, 4_000)), CancellationToken.None);
        var aHash = System.Security.Cryptography.SHA256.HashData(aFile);
        var aFolder = MediaDerivatives.Folder(world.A.Id, id, aHash);
        _originals.Put(world.A.Id, id, [1, 2, 3]);
        _originals.Put(world.B.Id, id, [4, 5, 6]);
        _normalized.Put(world.A.Id, id, [7, 8, 9]);
        _normalized.Put(world.B.Id, id, [10, 11, 12]);
        _public.Put(world.A.Id, aFolder, "w320.jpg", [13]);
        var message = new MediaPhotoDeletedMessage(id.Value, Convert.ToHexStringLower(aHash));

        await MediaScanWorkerTests.DeliverAsync(_worker, message, world.B.Id);

        var a = MediaAsset.OriginalBlobName(world.A.Id, id);
        Assert.Equal([a], _staging.Files.Keys);
        Assert.Equal([a], _originals.Files.Keys);
        Assert.Equal([a], _normalized.Files.Keys);
        Assert.Equal(["w320.jpg"], _public.NamesIn(world.A.Id, aFolder));

        await MediaScanWorkerTests.DeliverAsync(_worker, message, world.A.Id);

        Assert.Equal([a], _staging.Files.Keys);
        Assert.Equal([1, 2, 3], _originals.Files[a]);
        Assert.Equal(["w320.jpg"], _public.NamesIn(world.A.Id, aFolder));
    }

    // tenancy.md's floor for the gate's new read: the locked row a decision is saved through. Working as A, every id either
    // site was given is asked after, and only A's comes back.
    [Fact]
    public async Task The_locked_read_a_decision_is_saved_through_is_the_entered_sites_alone()
    {
        var world = await _harness.SeedAsync("mst-tracked");
        var made = new List<MediaAssetId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var asset = MediaAssetRows.NewStaged();
                made.Add(asset.Id);
                db.Add(asset);
                return Task.FromResult(asset);
            },
            async services =>
            {
                var repository = services.GetRequiredService<MediaAssetRepository>();
                var keys = new List<object?[]>();
                foreach (var each in made)
                {
                    if (await repository.FindLockedAsync(each, CancellationToken.None) is { } found)
                    {
                        keys.Add([found.SiteId, found.Id]);
                    }
                }

                return keys;
            });
    }

    private async Task<MediaAssetId> UploadAsync(SiteId site, Domain.Modules.Accounts.Contracts.AccountId uploader)
    {
        await using var scope = _harness.In(site);
        var result = await scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>().UploadAsync(
            uploader,
            new MediaUploadRequest("IMG_0042.jpg"),
            new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 5_000)),
            CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return new MediaAssetId(result.Value.Id);
    }

    // A photo of the site with the given id and file, staged as an upload leaves it (or refused), the row agreeing with the file.
    private async Task StageTwinAsync(SiteId site, MediaAssetId id, byte[] file, MediaStatus status = MediaStatus.Staged)
    {
        await _staging.StageAsync(site, id, new MemoryStream(file), CancellationToken.None);
        var row = MediaAssetRows.NewIn(site, status, id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.SizeBytes), (long)file.Length);
        MediaAssetRows.Plant(row, nameof(MediaAsset.ContentHash), System.Security.Cryptography.SHA256.HashData(file));
        await _harness.ChangeAsync(site, db => db.Add(row));
    }

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>()
            .AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private Task<List<OutboxMessage>> RemovalMessagesAsync(SiteId site) => MessagesAsync(site, MediaFileRemovalMessage.OutboxType);

    private async Task<List<OutboxMessage>> MessagesAsync(SiteId site, string type)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }

    private async Task<List<AuditEntry>> MalwareEntriesAsync(SiteId site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<AuditEntry>()
            .AsNoTracking()
            .Where(e => e.Action == MediaAudit.MalwareFound && e.SiteId == site.Value)
            .ToListAsync();
    }

    private async Task<List<MediaAsset>> RowsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().AsNoTracking().ToListAsync();
    }
}
