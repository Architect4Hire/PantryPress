using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Media;

// PP6.8 (MED-005): a site's photo storage, through the facades, against the migrated database, with staging in memory and an
// allowance of a few kilobytes. What counts; an upload refused before a byte is read when it says its size, or when the
// library is full; one that said no size refused at its save, with its file taken back out; a refused or deleted photo
// freeing its room; two uploads that each fit alone never both kept; a landed commit never measured against itself; and the
// checks before a byte is read in their fixed order. The other site - its own allowance, and its own lock - is
// MediaStorageTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaStorageQuotaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const long Limit = 10_000;

    private readonly InMemoryMediaStaging _staging = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: Quota(_staging, Limit));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // Every photo that has, or will have, a file counts by its original's size; a refused one counts for nothing.
    [Fact]
    public async Task Usage_counts_every_photo_but_a_refused_one()
    {
        var world = await _harness.SeedAsync("msq-usage");
        await PlantAsync(world.A.Id, (MediaStatus.Staged, 1_000), (MediaStatus.Accepted, 200), (MediaStatus.Ready, 30), (MediaStatus.Rejected, 4_000));

        Assert.Equal(new MediaStorageUsage(1_230, Limit), await UsageAsync(_harness, world.A.Id));
    }

    [Fact]
    public async Task A_site_with_no_photos_uses_nothing() =>
        Assert.Equal(new MediaStorageUsage(0, Limit), await UsageAsync(_harness, (await _harness.SeedAsync("msq-empty")).A.Id));

    // Said to be larger than the room left: refused on its word, before a byte is read. One that fits exactly is kept.
    [Fact]
    public async Task A_declared_size_past_the_room_left_is_refused_before_anything_is_read()
    {
        var world = await _harness.SeedAsync("msq-declared");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit - 3_000));

        var refused = await UploadAsync(_harness, world.A.Id, world.A.Author, new UnreadableStream(), declared: 3_001);

        Assert.Same(MediaErrors.StorageFull, refused.Error);
        await AssertNothingNewAsync(world.A.Id, rows: 1);

        var exactly = await UploadAsync(_harness, world.A.Id, world.A.Author, Photo(3_000), declared: 3_000);
        Assert.True(exactly.IsSuccess, exactly.Error?.Code);
        Assert.Equal(new MediaStorageUsage(Limit, Limit), await UsageAsync(_harness, world.A.Id));
    }

    // A full library reads nothing of an upload that says no size: no byte could fit.
    [Fact]
    public async Task A_full_library_reads_nothing_of_an_upload_that_said_no_size()
    {
        var world = await _harness.SeedAsync("msq-full");
        await PlantAsync(world.A.Id, (MediaStatus.Accepted, Limit));

        var refused = await UploadAsync(_harness, world.A.Id, world.A.Owner, new UnreadableStream());

        Assert.Same(MediaErrors.StorageFull, refused.Error);
        await AssertNothingNewAsync(world.A.Id, rows: 1);
    }

    // A library kept past a smaller allowance (BILL-004): nothing in it is touched, and only a new upload is refused.
    [Fact]
    public async Task A_library_past_its_limit_keeps_everything_and_takes_nothing_more()
    {
        var world = await _harness.SeedAsync("msq-past");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit + 5_000));

        Assert.Equal(new MediaStorageUsage(Limit + 5_000, Limit), await UsageAsync(_harness, world.A.Id));
        Assert.Same(MediaErrors.StorageFull, (await UploadAsync(_harness, world.A.Id, world.A.Owner, Photo(100), declared: 100)).Error);
        await AssertNothingNewAsync(world.A.Id, rows: 1);
    }

    // Said no size and turned out too large for the room left: found at the save, with the bytes really read, under the site's
    // lock. No row, no scan, and the staged file taken back out.
    [Fact]
    public async Task An_upload_that_said_no_size_is_held_to_the_room_left_when_it_is_saved()
    {
        var world = await _harness.SeedAsync("msq-undeclared");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit - 1_000));

        var refused = await UploadAsync(_harness, world.A.Id, world.A.Owner, new MemoryStream(Photo(1_001)));

        Assert.Same(MediaErrors.StorageFull, refused.Error);
        Assert.Equal(1, _staging.Removals);
        await AssertNothingNewAsync(world.A.Id, rows: 1);

        var fits = await UploadAsync(_harness, world.A.Id, world.A.Owner, new MemoryStream(Photo(1_000)));
        Assert.True(fits.IsSuccess, fits.Error?.Code);
    }

    // A refused photo counts for nothing, and a deleted one has no row: either makes its room at once.
    [Fact]
    public async Task A_refused_or_deleted_photo_frees_its_room()
    {
        var world = await _harness.SeedAsync("msq-frees");
        await PlantAsync(world.A.Id, (MediaStatus.Rejected, Limit));
        var kept = await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit));

        Assert.Same(MediaErrors.StorageFull, (await UploadAsync(_harness, world.A.Id, world.A.Owner, Photo(100), declared: 100)).Error);

        await _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == kept[0])));
        var uploaded = await UploadAsync(_harness, world.A.Id, world.A.Owner, Photo(4_000), declared: 4_000);

        Assert.True(uploaded.IsSuccess, uploaded.Error?.Code);
        Assert.Equal(new MediaStorageUsage(4_000, Limit), await UsageAsync(_harness, world.A.Id));
    }

    // A commit that reached the server and lost its answer is retried with the row already there, which already counts: the
    // retry finds its own row and is saved, never refused for taking its own room twice.
    [Fact]
    public async Task A_landed_commit_is_never_measured_against_itself()
    {
        var fault = new LandedCommitFault();
        await using var harness = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure, domainServices: Quota(_staging, Limit));
        var world = await _harness.SeedAsync("msq-landed");

        var uploaded = await UploadAsync(harness, world.A.Id, world.A.Owner, new MemoryStream(Photo((int)Limit)));

        Assert.True(uploaded.IsSuccess, uploaded.Error?.Code);
        Assert.Equal(2, fault.Attempts);
        Assert.Equal(new MediaStorageUsage(Limit, Limit), await UsageAsync(_harness, world.A.Id));
        Assert.Single(await ScanMessagesAsync(world.A.Id));
    }

    // Two uploads that each fit alone and not together, both past the first look and staged before either is saved: the
    // second save waits for the first under the site's storage lock and counts it, so exactly one is kept. The first save is
    // held after its count until the other has counted too, or two seconds have passed - without the lock the other counts
    // meanwhile, before the first commits, and both are kept.
    [Fact]
    public async Task Two_uploads_that_fit_alone_but_not_together_are_never_both_kept()
    {
        var staging = new MeetingStaging(_staging, parties: 2);
        var held = new HeldFirstInsert(() => staging.Met);
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(held),
            domainServices: Quota(staging, Limit));
        var world = await _harness.SeedAsync("msq-race");

        var results = await Task.WhenAll(
            UploadAsync(harness, world.A.Id, world.A.Owner, new MemoryStream(Photo(6_000)), declared: 6_000),
            UploadAsync(harness, world.A.Id, world.A.Editor, new MemoryStream(Photo(6_000)), declared: 6_000));

        Assert.Equal(2, held.CountsAfterMeeting);
        Assert.Single(results, r => r.IsSuccess);
        Assert.Same(MediaErrors.StorageFull, Assert.Single(results, r => !r.IsSuccess).Error);
        Assert.Equal(new MediaStorageUsage(6_000, Limit), await UsageAsync(_harness, world.A.Id));
        Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Single(_staging.Files.Keys, k => k.StartsWith($"{world.A.Id.Value:D}/", StringComparison.Ordinal));
    }

    // The order is fixed (media.md): the name, then the photo's own limit, then the storage - so a full library still tells a
    // bad name or a photo too large for any library as just that.
    [Fact]
    public async Task A_full_library_still_answers_a_bad_name_or_too_large_a_photo_first()
    {
        var world = await _harness.SeedAsync("msq-order");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit));

        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>();
        var badName = await facade.UploadAsync(world.A.Owner, new MediaUploadRequest("../IMG_0042.jpg", 100), new UnreadableStream(), CancellationToken.None);
        var tooLarge = await facade.UploadAsync(world.A.Owner, new MediaUploadRequest("IMG_0042.jpg", MediaLimits.MaxUploadBytes + 1), new UnreadableStream(), CancellationToken.None);

        Assert.Equal("validation-failed", badName.Error!.Code);
        Assert.Same(MediaErrors.PhotoTooLarge, tooLarge.Error);
        await AssertNothingNewAsync(world.A.Id, rows: 1);
    }

    // A size said smaller than the file gets it read, and its save holds it to the bytes really read.
    [Fact]
    public async Task A_size_that_understates_the_file_is_held_to_the_bytes_read()
    {
        var world = await _harness.SeedAsync("msq-understated");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit - 1_000));

        var refused = await UploadAsync(_harness, world.A.Id, world.A.Owner, new MemoryStream(Photo(1_001)), declared: 100);

        Assert.Same(MediaErrors.StorageFull, refused.Error);
        Assert.Equal(1, _staging.Removals);
        await AssertNothingNewAsync(world.A.Id, rows: 1);
    }

    // Taking the file back out after a refusal at the save may fail too; the answer is still storage-full, and the file is
    // left for staging's own rule to remove within a week.
    [Fact]
    public async Task A_refusal_at_the_save_whose_file_cannot_be_removed_is_still_storage_full()
    {
        var staging = new InMemoryMediaStaging { FailNextRemove = true };
        await using var harness = await TwoSiteHarness.CreateAsync(database, domainServices: Quota(staging, Limit));
        var world = await _harness.SeedAsync("msq-cleanup");
        await PlantAsync(world.A.Id, (MediaStatus.Ready, Limit - 1_000));

        var refused = await UploadAsync(harness, world.A.Id, world.A.Owner, new MemoryStream(Photo(1_001)));

        Assert.Same(MediaErrors.StorageFull, refused.Error);
        Assert.Equal(1, staging.Removals);
        Assert.Single(staging.Files);
        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().CountAsync());
    }

    [Fact]
    public async Task With_no_site_usage_is_a_bug()
    {
        await using var scope = _harness.Scope();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IMediaStorageFacade>().GetUsageAsync(CancellationToken.None));
    }

    internal static Action<IServiceCollection> Quota(IMediaStaging staging, long limit) => services =>
    {
        MediaUploadFacadeTests.UseStaging(staging)(services);
        services.Configure<MediaQuotaOptions>(o => o.SiteBytes = limit);
    };

    internal static byte[] Photo(int size) => MediaUploadFacadeTests.Photo(MediaType.Jpeg, size);

    private static async Task<Result<MediaUploaded>> UploadAsync(
        TwoSiteHarness harness,
        SiteId site,
        AccountId uploader,
        byte[] file,
        long? declared = null) =>
        await UploadAsync(harness, site, uploader, new MemoryStream(file), declared);

    internal static async Task<Result<MediaUploaded>> UploadAsync(
        TwoSiteHarness harness,
        SiteId site,
        AccountId uploader,
        Stream file,
        long? declared = null)
    {
        await using var scope = harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>().UploadAsync(
            uploader,
            new MediaUploadRequest("IMG_0042.jpg", declared),
            file,
            CancellationToken.None);
    }

    internal static async Task<MediaStorageUsage> UsageAsync(TwoSiteHarness harness, SiteId site)
    {
        await using var scope = harness.In(site);
        var result = await scope.ServiceProvider.GetRequiredService<IMediaStorageFacade>().GetUsageAsync(CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    /// <summary>Photos of <paramref name="site"/> as far as each status, each of its own size; answers their ids.</summary>
    private Task<List<MediaAssetId>> PlantAsync(SiteId site, params (MediaStatus Status, long Size)[] photos) =>
        PlantAsync(_harness, site, photos);

    internal static async Task<List<MediaAssetId>> PlantAsync(TwoSiteHarness harness, SiteId site, params (MediaStatus Status, long Size)[] photos)
    {
        var rows = photos.Select(p =>
        {
            var row = MediaAssetRows.NewIn(site, p.Status);
            MediaAssetRows.Plant(row, nameof(MediaAsset.SizeBytes), p.Size);
            return row;
        }).ToList();
        await harness.ChangeAsync(site, db => db.AddRange(rows));
        return [.. rows.Select(r => r.Id)];
    }

    private async Task AssertNothingNewAsync(SiteId site, int rows)
    {
        Assert.DoesNotContain(_staging.Files.Keys, k => k.StartsWith($"{site.Value:D}/", StringComparison.Ordinal));
        await using var scope = _harness.In(site);
        Assert.Equal(rows, await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().CountAsync());
        Assert.Empty(await ScanMessagesAsync(site));
    }

    private async Task<List<OutboxMessage>> ScanMessagesAsync(SiteId site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == MediaScanDueMessage.OutboxType && m.SiteId == site.Value)
            .ToListAsync();
    }

    /// <summary>
    /// Staging that holds each upload once its file is whole until <paramref name="parties"/> have arrived (or ten seconds
    /// have passed), so every one is past the first look and staged before any is saved.
    /// </summary>
    private sealed class MeetingStaging(IMediaStaging inner, int parties) : IMediaStaging
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        /// <summary>Whether every upload has been staged.</summary>
        public bool Met => _all.Task.IsCompletedSuccessfully;

        public async Task StageAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
        {
            await inner.StageAsync(site, asset, content, cancellationToken);
            if (Interlocked.Increment(ref _arrived) == parties)
            {
                _all.SetResult();
            }

            await _all.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }

        public Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
            inner.RemoveAsync(site, asset, cancellationToken);

        public Task<StagedFileRead> OpenAsync(SiteId site, MediaAssetId asset, string? expectedVersion, CancellationToken cancellationToken) =>
            inner.OpenAsync(site, asset, expectedVersion, cancellationToken);
    }

    /// <summary>
    /// Once every upload is staged, counts the storage counts that follow, and holds the first photo row's insert until a
    /// second count has been made or two seconds have passed: under the site's lock the second count cannot come until the
    /// first save commits, so the hold runs out; without it the second count comes during the hold.
    /// </summary>
    private sealed class HeldFirstInsert(Func<bool> met) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _secondCount = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _counts;
        private int _inserts;

        public int CountsAfterMeeting => Volatile.Read(ref _counts);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (met() && command.CommandText.Contains("[MediaAssets]", StringComparison.Ordinal))
            {
                if (command.CommandText.Contains("SUM(", StringComparison.Ordinal) && Interlocked.Increment(ref _counts) == 2)
                {
                    _secondCount.TrySetResult();
                }
                else if (command.CommandText.Contains("INSERT INTO [MediaAssets]", StringComparison.Ordinal)
                    && Interlocked.Increment(ref _inserts) == 1)
                {
                    await Task.WhenAny(_secondCount.Task, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken));
                }
            }

            return result;
        }
    }

    /// <summary>A body that must not be read: reading it fails the test.</summary>
    private sealed class UnreadableStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The upload was read.");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The upload was read.");
    }
}
