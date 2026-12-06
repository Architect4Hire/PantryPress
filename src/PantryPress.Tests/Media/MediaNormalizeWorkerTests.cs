using System.Text.Json;
using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using ImageMagick;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Idempotency;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.MigrationService;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.Media;

// PP6.4 (MED-001, MED-002; Template G): reading an accepted photo into its normalized copy, through the Worker's own
// composition - scanning and normalizing as Program registers them, every registration checked - and its outbox processor, over
// the migrated database, with the stores and the scan's result in memory and the real photo reader. An upload is scanned,
// accepted, read upright and stripped, and made ready, once, however many Workers compete, after a Worker dies, after a
// failure, and after one stopped partway; what cannot be read, is too large, or has lost its original is refused for good with
// its files removed; and a store that never comes back poisons the reading with the photo left accepted, never ready. The
// other site is MediaNormalizeTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaNormalizeWorkerTests : IAsyncLifetime
{
    private const int MaxAttempts = 6;
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);

    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaStaging _staging = new();
    private readonly InMemoryMediaOriginals _originals = new();
    private readonly InMemoryMediaNormalized _normalized = new();
    private readonly InMemoryMediaPublic _public = new();
    private readonly List<ServiceProvider> _workers = [];
    private readonly ScriptedScanVerdicts _verdicts;
    private TwoSiteHarness _harness = null!;
    private string _connectionString = string.Empty;

    public MediaNormalizeWorkerTests(MigratedDatabase database)
    {
        _database = database;
        _verdicts = new ScriptedScanVerdicts(_staging);
    }

    private FakeTimeProvider Time { get; } = new(Start);

    public async Task InitializeAsync()
    {
        _connectionString = await _database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName)
            ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");
        _harness = await TwoSiteHarness.CreateAsync(_database, domainServices: services =>
        {
            MediaUploadFacadeTests.UseStaging(_staging)(services);
            services.AddSingleton<IClock>(new FixedClock(Start));
        });

        // Tests in this collection run one at a time; media work other tests left pending is not this class's to deliver.
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .Where(m => (m.Type == MediaScanDueMessage.OutboxType || m.Type == MediaFileRemovalMessage.OutboxType
                    || m.Type == MediaNormalizeDueMessage.OutboxType || m.Type == MediaDerivativesDueMessage.OutboxType
                    || m.Type == MediaPhotoDeletedMessage.OutboxType)
                && m.State == OutboxState.Pending)
            .ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.DisposeAsync();
        }

        await _harness.DisposeAsync();
    }

    // The whole way: an upload stored sideways with a location is scanned, accepted, and - from the message the acceptance
    // staged - read upright into a copy with no metadata, and made ready at the size it is seen. Its original is untouched.
    [Fact]
    public async Task An_upload_is_scanned_read_upright_and_made_ready_once()
    {
        var world = await _harness.SeedAsync("mnw-whole");
        var file = TestPhotos.JpegWithOrientation(Orientation.RightTop, 64, 48);
        var photo = await UploadAsync(world.A.Id, world.A.Author, file);
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, 48, 64), (row.Status, row.Width, row.Height));
        Assert.Equal(Start + TimeSpan.FromSeconds(15), row.UpdatedAt);
        Assert.Equal(file, _originals.Files[Name(world.A.Id, photo)]);

        var copy = _normalized.Files[Name(world.A.Id, photo)];
        Assert.Equal(new PhotoSize(48, 64), NormalizedHeader.Read(copy));
        Assert.DoesNotContain((byte)0xE1, TestPhotos.JpegMarkers(copy));
        Assert.True(TestPhotos.Near(TestPhotos.Blue, TestPhotos.PixelAt(copy, 40, 8)));

        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 1), (reading.State, reading.Attempts));
        Assert.Empty(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));

        // Ready is what may be named (PP6.1a).
        await using var scope = _harness.In(world.A.Id);
        Assert.Equal([photo], await scope.ServiceProvider.GetRequiredService<IMediaReferences>().FindUsableAsync([photo], CancellationToken.None));
    }

    // A phone's HEIC the whole way: converted, upright once, ready at its seen size.
    [Fact]
    public async Task A_heic_upload_is_converted_and_made_ready()
    {
        var world = await _harness.SeedAsync("mnw-heic");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.SidewaysHeic());

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaType.Heic, MediaStatus.Ready, 3024, 4032), (row.Type, row.Status, row.Width, row.Height));
        Assert.Equal(TestPhotos.SidewaysHeic(), _originals.Files[Name(world.A.Id, photo)]);
        Assert.Equal(0xD8, _normalized.Files[Name(world.A.Id, photo)][1]);
    }

    // Transparency is kept: the copy is a PNG.
    [Fact]
    public async Task A_photo_with_transparency_is_kept_as_a_png()
    {
        var world = await _harness.SeedAsync("mnw-alpha");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Png(30, 20, transparentBottom: true));

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal("IHDR", TestPhotos.PngChunks(_normalized.Files[Name(world.A.Id, photo)])[0]);
    }

    // Scanned clean but not a photo that can be read, or larger than may be read: refused for good at the reading, its
    // removal staged in the same commit and delivered - original gone, no copy made - and nothing audited. The reading itself
    // completes, never retried.
    [Theory]
    [InlineData("unreadable")]
    [InlineData("too-large")]
    public async Task A_photo_that_cannot_be_read_is_refused_and_its_files_removed(string kind)
    {
        var world = await _harness.SeedAsync("mnw-refuse");
        var file = kind == "unreadable"
            ? MediaUploadFacadeTests.Photo(MediaType.Jpeg, 9_000)
            : TestPhotos.Png(20_001, 2, alpha: false, sixteenBits: false, (_, _) => (1, 2, 3, 255));
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Rejected, (string?)null, (int?)null), (row.Status, row.OriginalBlob, row.Width));
        Assert.Equal(kind == "unreadable" ? MediaProblem.Unreadable : MediaProblem.TooLarge, row.Problem);
        Assert.Empty(_originals.Files);
        Assert.Empty(_normalized.Files);
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType)).State);
        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 1), (reading.State, reading.Attempts));
        Assert.Empty(await AuditAsync(world.A.Id));
    }

    // Accepted, and its original gone since: it can never be read, so it is refused rather than retried for ever.
    [Fact]
    public async Task An_accepted_photo_whose_original_is_gone_is_refused()
    {
        var world = await _harness.SeedAsync("mnw-gone");
        var photo = await AcceptedAsync(world.A.Id, file: null);

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Rejected, MediaProblem.OriginalMissing), (row.Status, row.Problem));
        Assert.Single(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));
    }

    // Template G's replay: a reading delivered again once the photo is ready - or refused - opens nothing and changes nothing.
    [Fact]
    public async Task A_reading_delivered_again_after_its_decision_reads_and_changes_nothing()
    {
        var world = await _harness.SeedAsync("mnw-replay");
        var good = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var bad = await AcceptedAsync(world.A.Id, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 4_000));
        var worker = AddWorker();
        await DeliverAsync(worker, good, world.A.Id);
        await DeliverAsync(worker, bad, world.A.Id);
        var (goodBefore, badBefore) = (await RowAsync(world.A.Id, good), await RowAsync(world.A.Id, bad));
        var (opens, copy) = (_originals.Opens, _normalized.Files[Name(world.A.Id, good)]);

        await DeliverAsync(worker, good, world.A.Id);
        await DeliverAsync(worker, bad, world.A.Id);

        Assert.Equal(opens, _originals.Opens);
        Assert.Equal(goodBefore.Version, (await RowAsync(world.A.Id, good)).Version);
        Assert.Equal(badBefore.Version, (await RowAsync(world.A.Id, bad)).Version);
        Assert.Same(copy, _normalized.Files[Name(world.A.Id, good)]);
        Assert.Single(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));
    }

    // A delivery kept the copy and went no further: the next reads the size from that copy and makes the photo ready, never
    // reading the original again or writing over the copy.
    [Fact]
    public async Task A_copy_kept_by_an_earlier_delivery_is_measured_not_made_again()
    {
        var world = await _harness.SeedAsync("mnw-kept");
        var photo = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var kept = TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg);
        _normalized.Put(world.A.Id, photo, kept);

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, 30, 20), (row.Status, row.Width, row.Height));
        Assert.Equal(0, _originals.Opens);
        Assert.Same(kept, _normalized.Files[Name(world.A.Id, photo)]);
    }

    // ...and a file there that is no copy - cut short - is removed and the copy made again.
    [Fact]
    public async Task A_damaged_copy_is_made_again()
    {
        var world = await _harness.SeedAsync("mnw-damaged");
        var photo = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        _normalized.Put(world.A.Id, photo, [0xFF, 0xD8, 0xFF]);

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(new PhotoSize(30, 20), NormalizedHeader.Read(_normalized.Files[Name(world.A.Id, photo)]));
    }

    // Refused by something else while its copy was being kept: it stays refused, and the copy just kept is taken back out.
    [Fact]
    public async Task A_photo_refused_while_its_copy_was_kept_stays_refused_and_keeps_no_copy()
    {
        var world = await _harness.SeedAsync("mnw-race");
        var photo = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        _normalized.BeforeKeep = async _ =>
        {
            _normalized.BeforeKeep = null;
            await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).Reject(MediaProblem.Unreadable));
        };

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_normalized.Files);
    }

    // PP6.6: deleted while its copy was being kept, the same - the copy is taken back out - and a reading delivered again for
    // a photo gone takes out a copy a failed removal left behind, by a name that follows from the site and the id alone.
    [Fact]
    public async Task A_photo_deleted_while_its_copy_was_kept_keeps_no_copy()
    {
        var world = await _harness.SeedAsync("mnw-deleted");
        var photo = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        _normalized.BeforeKeep = async _ =>
        {
            _normalized.BeforeKeep = null;
            await _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == photo)));
        };
        var worker = AddWorker();

        await DeliverAsync(worker, photo, world.A.Id);
        Assert.Empty(_normalized.Files);

        _normalized.Put(world.A.Id, photo, [1, 2, 3]);
        await DeliverAsync(worker, photo, world.A.Id);
        Assert.Empty(_normalized.Files);
    }

    // A photo not accepted yet - which no reading is ever staged for - is left as it is.
    [Fact]
    public async Task A_staged_photo_is_not_read()
    {
        var world = await _harness.SeedAsync("mnw-staged");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal((0, 0), (_originals.Opens, _normalized.Opens));
    }

    [Fact]
    public async Task Competing_Workers_make_each_photo_ready_once()
    {
        var world = await _harness.SeedAsync("mnw-compete");
        var photos = new List<(MediaAssetId Id, int Width)>();
        for (var i = 0; i < 6; i++)
        {
            photos.Add((await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(20 + i, 10), MagickFormat.Jpeg)), 20 + i));
        }

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker()), Processor(AddWorker()), Processor(AddWorker())]);

        foreach (var (id, width) in photos)
        {
            var row = await RowAsync(world.A.Id, id);
            Assert.Equal((MediaStatus.Ready, width, 10), (row.Status, row.Width, row.Height));
        }

        Assert.Equal(6, _normalized.Files.Count);
        Assert.All(
            await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType),
            m => Assert.Equal((OutboxState.Succeeded, 1), (m.State, m.Attempts)));
    }

    // Two deliveries of one reading at once - a lease that ran out under a slow one - both read, and the row's lock takes their
    // decisions in turn: ready once, one copy, nothing removed.
    [Fact]
    public async Task Two_deliveries_of_one_reading_at_once_make_it_ready_once()
    {
        var world = await _harness.SeedAsync("mnw-twice");
        var photo = await AcceptedAsync(world.A.Id, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _normalized.BeforeKeep = async token =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                both.TrySetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        };
        var worker = AddWorker();

        await Task.WhenAll(DeliverAsync(worker, photo, world.A.Id), DeliverAsync(worker, photo, world.A.Id));

        Assert.Equal(2, arrived);
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Single(_normalized.Files);
        Assert.Equal(0, _normalized.Removals);
    }

    // A Worker that claimed and started the reading and died: once the lease runs out another delivers it, once.
    [Fact]
    public async Task A_Worker_that_dies_mid_reading_leaves_it_for_another_which_makes_it_ready_once()
    {
        var world = await _harness.SeedAsync("mnw-crash");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var dead = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(dead).RunOnceAsync(CancellationToken.None));
        var store = dead.GetRequiredService<IOutboxStore>();
        var claimed = Assert.Single(await store.ClaimAsync([MediaNormalizeDueMessage.OutboxType], 16, CancellationToken.None));
        Assert.NotNull(await store.StartAsync(claimed, CancellationToken.None));

        Time.Advance(Lease);
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 2), (reading.State, reading.Attempts));
    }

    // The store could not be reached - to look for a kept copy, then to keep one: retried after the outbox's backoff, and the
    // third look makes the photo ready.
    [Fact]
    public async Task A_store_that_cannot_be_reached_is_retried()
    {
        var world = await _harness.SeedAsync("mnw-retry");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var worker = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        _normalized.FailOpens = 1;
        _normalized.FailNextKeep = true;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 3), (reading.State, reading.Attempts));
    }

    // A store that never comes back: the reading is poisoned at its last attempt for an operator, and the photo is left
    // accepted - closed, never ready, and never refused for the store's fault.
    [Fact]
    public async Task A_store_that_never_comes_back_poisons_the_reading_and_the_photo_stays_accepted()
    {
        var world = await _harness.SeedAsync("mnw-poison");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var worker = AddWorker(maxAttempts: 2);
        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        _normalized.FailOpens = int.MaxValue;

        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Poisoned, 2, nameof(MediaStorageUnavailableException)), (reading.State, reading.Attempts, reading.LastError));
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));
    }

    // From review: a reader that fails for its host's reasons - memory, the temporary file, a reader missing from the build - is
    // retried, never a refusal of the photo; once it can read, the photo is made ready. One that never can poisons the
    // reading with the photo left accepted.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_reader_that_fails_for_its_hosts_reasons_is_retried_never_a_refusal(bool recovers)
    {
        var (failures, state, status) = recovers
            ? (1, OutboxState.Succeeded, MediaStatus.Ready)
            : (int.MaxValue, OutboxState.Poisoned, MediaStatus.Accepted);
        var world = await _harness.SeedAsync("mnw-host");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var reader = new FailingReader(failures);
        var worker = AddWorker(maxAttempts: 3, extra: services => services.Replace(ServiceDescriptor.Singleton<IPhotoNormalizer>(reader)));
        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        for (var i = 0; i < 3; i++)
        {
            await Processor(worker).RunOnceAsync(CancellationToken.None);
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        var reading = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal(state, reading.State);
        Assert.Equal(status, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));
        if (state == OutboxState.Poisoned)
        {
            Assert.Equal(nameof(PhotoReaderUnavailableException), reading.LastError);
        }
    }

    // The Worker stopping mid-reading hands it back with its attempt charged and the photo still accepted; the next Worker
    // makes it ready once.
    [Fact]
    public async Task A_Worker_stopped_mid_reading_hands_it_back_and_the_next_makes_it_ready_once()
    {
        var world = await _harness.SeedAsync("mnw-stop");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, TestPhotos.Convert(TestPhotos.Png(30, 20), MagickFormat.Jpeg));
        var stopping = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(stopping).RunOnceAsync(CancellationToken.None));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _normalized.BeforeKeep = async token =>
        {
            _normalized.BeforeKeep = null;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        using var stop = new CancellationTokenSource();

        var run = Processor(stopping).RunOnceAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        Assert.Equal(1, await run.WaitAsync(TimeSpan.FromSeconds(30)));

        var handedBack = Assert.Single(await MessagesAsync(world.A.Id, MediaNormalizeDueMessage.OutboxType));
        Assert.Equal((OutboxState.Pending, 1, (Guid?)null), (handedBack.State, handedBack.Attempts, handedBack.LeaseToken));
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_normalized.Files);

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(AddWorker())]);
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Single(_normalized.Files);
    }

    // A message staged with no site reads no photo, which retrying cannot change: poisoned at once, nothing opened.
    [Fact]
    public async Task A_reading_with_no_site_is_a_permanent_failure()
    {
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            MediaScanWorkerTests.DeliverAsync(worker, new MediaNormalizeDueMessage(Guid.NewGuid()), site: null));
        Assert.Equal((0, 0), (_originals.Opens, _normalized.Opens));
    }

    // As Program composes it, without the in-memory stores: the real reader, one for the process, and the reading's handler.
    [Fact]
    public async Task The_Worker_reads_photos_with_one_real_reader()
    {
        var worker = AddWorker(inMemory: false, extra: services => services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true")));

        await using var scope = worker.CreateAsyncScope();
        var reader = Assert.IsType<MagickPhotoNormalizer>(scope.ServiceProvider.GetRequiredService<IPhotoNormalizer>());
        Assert.Same(reader, worker.GetRequiredService<IPhotoNormalizer>());
        Assert.IsType<AzureBlobMediaNormalized>(scope.ServiceProvider.GetRequiredService<IMediaNormalized>());
        Assert.Single(worker.GetServices<OutboxHandlerRegistration>(), r => r.Type == MediaNormalizeDueMessage.OutboxType);
    }

    // Through the real store (Azurite): an accepted photo's original in media-originals is read into media-normalized under
    // the same name, and the photo made ready.
    [Fact]
    public async Task An_original_is_read_into_its_copy_through_the_real_store()
    {
        var world = await _harness.SeedAsync("mnw-real");
        var service = new BlobServiceClient(await _database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));
        var photo = new MediaAssetId(Guid.NewGuid());
        await new AzureBlobMediaOriginals(service).KeepAsync(
            world.A.Id,
            photo,
            new MemoryStream(TestPhotos.JpegWithOrientation(Orientation.RightTop)),
            CancellationToken.None);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(MediaAssetRows.NewIn(world.A.Id, MediaStatus.Accepted, photo)));
        var worker = AddWorker(inMemory: false, extra: services => services.AddSingleton(service));

        await DeliverAsync(worker, photo, world.A.Id);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, 48, 64), (row.Status, row.Width, row.Height));
        var copy = service.GetBlobContainerClient(MediaStorage.NormalizedContainer).GetBlobClient(Name(world.A.Id, photo));
        var content = (await copy.DownloadContentAsync()).Value;
        Assert.Equal(new PhotoSize(48, 64), NormalizedHeader.Read(content.Content.ToArray()));
        Assert.Equal(("application/octet-stream", "attachment"), (content.Details.ContentType, content.Details.ContentDisposition));
    }

    private static string Name(SiteId site, MediaAssetId id) => MediaAsset.OriginalBlobName(site, id);

    private async Task<MediaAssetId> UploadAsync(SiteId site, AccountId uploader, byte[] file)
    {
        await using var scope = _harness.In(site);
        var result = await scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>().UploadAsync(
            uploader,
            new MediaUploadRequest("IMG_0042"),
            new MemoryStream(file),
            CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return new MediaAssetId(result.Value.Id);
    }

    /// <summary>An accepted photo of <paramref name="site"/>, its original <paramref name="file"/> - or none kept - as a JPEG.</summary>
    private async Task<MediaAssetId> AcceptedAsync(SiteId site, byte[]? file)
    {
        var row = MediaAssetRows.NewIn(site, MediaStatus.Accepted);
        await _harness.ChangeAsync(site, db => db.Add(row));
        if (file is not null)
        {
            _originals.Put(site, row.Id, file);
        }

        return row.Id;
    }

    // A Worker of its own over the shared database, composed as Program composes Media's share: scanning and normalizing, the
    // fake clock, and every registration checked when it is built; the stores and the scan's result in memory unless asked.
    private ServiceProvider AddWorker(int maxAttempts = MaxAttempts, bool inMemory = true, Action<IServiceCollection>? extra = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Lease"] = Lease.ToString(),
            ["MaxAttempts"] = maxAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["RetryBase"] = "00:00:05",
            ["RetryCap"] = "00:00:30",
            ["BatchSize"] = "16",
            ["MaxParallelism"] = "4",
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddAccountsIdentitySchema();
        services.AddPantryPressDbContext((_, options) => options.UseSqlServer(_connectionString, sql =>
        {
            MigrationServiceExtensions.UseMigrationsAssembly(sql);
            sql.EnableRetryOnFailure();
        }));
        services.AddSingleton<TimeProvider>(Time);
        services.AddApplicationClock();
        services.AddIdempotency(new ConfigurationBuilder().Build());
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());

        // As Program registers them.
        services.AddMediaScanning(useDevelopmentScanner: false);
        services.AddMediaNormalizing();
        if (inMemory)
        {
            services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true"));
            services.Replace(ServiceDescriptor.Singleton<IMediaStaging>(_staging));
            services.Replace(ServiceDescriptor.Singleton<IMediaOriginals>(_originals));
            services.Replace(ServiceDescriptor.Singleton<IMediaNormalized>(_normalized));
            services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
            services.Replace(ServiceDescriptor.Singleton<IMediaScanVerdicts>(_verdicts));
        }

        services.AddOutboxDispatcher(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        extra?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _workers.Add(provider);
        return provider;
    }

    private static Task DeliverAsync(ServiceProvider worker, MediaAssetId photo, SiteId site) =>
        MediaScanWorkerTests.DeliverAsync(worker, new MediaNormalizeDueMessage(photo.Value), site);

    private static OutboxProcessor Processor(ServiceProvider worker) => worker.GetRequiredService<OutboxProcessor>();

    private static Task DrainAsync(IEnumerable<OutboxProcessor> workers) =>
        Task.WhenAll(workers.Select(worker => Task.Run(async () =>
        {
            while (await worker.RunOnceAsync(CancellationToken.None) > 0)
            {
            }
        })));

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>()
            .AsNoTracking().SingleAsync(m => m.Id == id);
    }

    // Each test seeds sites of its own, so a site's messages of a type are this test's.
    private async Task<List<OutboxMessage>> MessagesAsync(SiteId site, string type)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }

    private async Task<List<AuditEntry>> AuditAsync(SiteId site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<AuditEntry>()
            .AsNoTracking()
            .Where(e => e.SiteId == site.Value)
            .ToListAsync();
    }

    // The real reader, failing for its host's reasons the first given number of times.
    private sealed class FailingReader(int failures) : IPhotoNormalizer
    {
        private readonly MagickPhotoNormalizer _real = new();
        private int _left = failures;

        public Task<PhotoNormalization> NormalizeAsync(Stream original, MediaType type, CancellationToken cancellationToken) =>
            Interlocked.Decrement(ref _left) >= 0
                ? throw new PhotoReaderUnavailableException()
                : _real.NormalizeAsync(original, type, cancellationToken);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
