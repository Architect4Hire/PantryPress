using System.Text.Json;
using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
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
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.MigrationService;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.Media;

// PP6.3 (MED-001, PSEC-006; Template G): the malware scanning gate through the Worker's own composition - the registration
// Program makes, built with every registration checked - and its outbox processor, over the migrated database, with the
// stores and the scan's result in memory (the real ones are AzureBlobMediaScanTests'). An upload is looked at only once its
// first look is due; a clean file is kept exactly as uploaded and the photo accepted, once, however many Workers compete,
// after a Worker dies, after a failure, and after one stopped partway; anything else refuses it for good with its files
// removed, malware audited; a photo with no result waits, and is refused - never poisoned - when it has waited long enough.
// The other site is MediaScanTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaScanWorkerTests : IAsyncLifetime
{
    private const int MaxAttempts = 6;
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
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

    public MediaScanWorkerTests(MigratedDatabase database)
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

        // Tests in this collection run one at a time; scans other tests left pending are not this class's to deliver.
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

    [Fact]
    public async Task A_clean_upload_waits_for_its_first_look_then_is_kept_exactly_and_accepted_once()
    {
        var world = await _harness.SeedAsync("msw-clean");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 300_000);
        var photo = await UploadAsync(world.A.Id, world.A.Author, file);
        var worker = AddWorker();

        // Held for its first look, a few seconds after the upload.
        var held = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((Start, Start + TimeSpan.FromSeconds(15)), (held.CreatedAt, held.AvailableAt));
        Assert.Equal(0, await Processor(worker).RunOnceAsync(CancellationToken.None));

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal(MediaStatus.Accepted, row.Status);
        Assert.Equal(MediaAsset.OriginalBlobName(world.A.Id, photo), row.OriginalBlob);
        Assert.Equal(Start + TimeSpan.FromSeconds(15), row.UpdatedAt);
        Assert.Null(row.Width);
        Assert.Equal(file, _originals.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);

        // The staged copy is tidied away once the original is kept; nothing is refused, removed, or audited.
        Assert.DoesNotContain(MediaAsset.OriginalBlobName(world.A.Id, photo), _staging.Files.Keys);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 1), (message.State, message.Attempts));
        Assert.Empty(await RemovalMessagesAsync(world.A.Id));
        Assert.Empty(await AuditAsync(world.A.Id));
        Assert.Equal(1, _verdicts.Reads);

        // Accepted is not Ready: nothing may name the photo until PP6.4 has read it.
        await using var scope = _harness.In(world.A.Id);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IMediaReferences>().FindUsableAsync([photo], CancellationToken.None));

        // ...which the acceptance staged in its own commit (PP6.4): once, on A, for that photo, due at once.
        var reading = Assert.Single(await NormalizeMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Pending, Start + TimeSpan.FromSeconds(15)), (reading.State, reading.AvailableAt));
        Assert.Equal(photo.Value, JsonSerializer.Deserialize<MediaNormalizeDueMessage>(reading.Payload!, OutboxRules.Json)!.AssetId);
    }

    [Fact]
    public async Task Malware_refuses_the_photo_for_good_audits_it_and_removes_its_files()
    {
        var world = await _harness.SeedAsync("msw-malware");
        var photo = await UploadAsync(world.A.Id, world.A.Author, MediaUploadFacadeTests.Photo(MediaType.Png, 50_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Malicious);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal(MediaStatus.Rejected, row.Status);
        Assert.Equal(MediaProblem.Malicious, row.Problem);
        Assert.Null(row.OriginalBlob);
        Assert.Equal(Start + TimeSpan.FromSeconds(15), row.UpdatedAt);
        Assert.Empty(_originals.Files);
        Assert.DoesNotContain(MediaAsset.OriginalBlobName(world.A.Id, photo), _staging.Files.Keys);
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await RemovalMessagesAsync(world.A.Id)).State);
        Assert.Empty(await NormalizeMessagesAsync(world.A.Id));

        // Ids and codes alone: PantryPress itself, on the photo, on the site it was uploaded to.
        var entry = Assert.Single(await AuditAsync(world.A.Id));
        Assert.Equal(
            (MediaAudit.MalwareFound, "system", (Guid?)null, MediaAudit.TargetKind, photo.Value.ToString("D"), (string?)null),
            (entry.Action, entry.ActorKind, entry.ActorId, entry.TargetKind, entry.TargetId, entry.Reason));
    }

    // Fail closed: a scan that failed, skipped the file, or said something unknown is no clean result. Refused, not audited.
    [Theory]
    [InlineData("scan-error")]
    [InlineData("not-scanned")]
    [InlineData("unknown-result")]
    public async Task A_scan_that_did_not_say_clean_refuses_the_photo(string detail)
    {
        var world = await _harness.SeedAsync("msw-unchecked");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.WebP, 9_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.NotChecked(detail));

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal((MediaStatus.Rejected, MediaProblem.NotChecked), Refused(await RowAsync(world.A.Id, photo)));
        Assert.Empty(_originals.Files);
        Assert.Empty(_staging.Files);
        Assert.Single(await RemovalMessagesAsync(world.A.Id));
        Assert.Empty(await AuditAsync(world.A.Id));
    }

    // Staging's own rule removed the file before it was looked at: refused, never waited on.
    [Fact]
    public async Task A_photo_whose_staged_file_is_gone_is_refused()
    {
        var world = await _harness.SeedAsync("msw-gone");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Heic, 70_000));
        await _staging.RemoveAsync(world.A.Id, photo, CancellationToken.None);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal((MediaStatus.Rejected, MediaProblem.StagedFileMissing), Refused(await RowAsync(world.A.Id, photo)));
        Assert.Empty(_originals.Files);
    }

    // No result yet: the outbox looks again after its backoff, and the result that comes in then decides.
    [Fact]
    public async Task A_scan_not_finished_is_looked_at_again_and_its_result_then_decides()
    {
        var world = await _harness.SeedAsync("msw-pending");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Pending);
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        var waiting = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Pending, 1), (waiting.State, waiting.Attempts));
        Assert.Equal(nameof(MediaScanPendingException), waiting.LastError);
        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);

        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(_staging.VersionOf(world.A.Id, photo)));
        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(worker)]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 2), (message.State, message.Attempts));
    }

    // A photo is waited for an hour from its upload and no longer: then it is refused as never checked, and the message
    // completes rather than being poisoned.
    [Fact]
    public async Task A_photo_still_waiting_an_hour_after_its_upload_is_refused_and_its_message_completes()
    {
        var world = await _harness.SeedAsync("msw-timeout");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Pending);
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(worker)]);

        Assert.Equal((MediaStatus.Rejected, MediaProblem.ScanTimedOut), Refused(await RowAsync(world.A.Id, photo)));
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 3), (message.State, message.Attempts));
        Assert.Single(await RemovalMessagesAsync(world.A.Id));
        Assert.Empty(_staging.Files);
    }

    // However the outbox is set, its last attempt refuses a photo still waiting rather than letting it be poisoned with the
    // photo left staged for ever.
    [Fact]
    public async Task The_outboxs_last_attempt_refuses_a_photo_still_waiting()
    {
        var world = await _harness.SeedAsync("msw-last");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Pending);
        var worker = AddWorker(maxAttempts: 2);

        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(worker)]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 2), (message.State, message.Attempts));
    }

    // The bytes found are not the ones uploaded - another size or SHA-256 than the row settled - so they are never kept: the
    // photo is refused, and the original written from them goes with its staged file.
    [Fact]
    public async Task Bytes_that_are_not_the_upload_are_never_kept()
    {
        var world = await _harness.SeedAsync("msw-differs");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _staging.Replace(world.A.Id, photo, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_001));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(_staging.VersionOf(world.A.Id, photo)));

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal((MediaStatus.Rejected, MediaProblem.NotTheUpload), Refused(await RowAsync(world.A.Id, photo)));
        Assert.Empty(_originals.Files);
        Assert.Empty(_staging.Files);
    }

    // PP6.6: each refusal keeps its reason on the row - which the blogger is told only coarsely - and a refused photo's
    // problem is never one a ready photo has.
    private static (MediaStatus, MediaProblem?) Refused(MediaAsset row) => (row.Status, row.Problem);

    // A clean result about one version of the file, and another version there now: the bytes read are never the unscanned
    // ones. The photo waits for the next look, whose result is about the file as it stands.
    [Fact]
    public async Task A_file_written_again_since_its_clean_result_is_not_copied_and_waits()
    {
        var world = await _harness.SeedAsync("msw-changed");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var scanned = _staging.VersionOf(world.A.Id, photo);
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(scanned));
        _staging.Replace(world.A.Id, photo, file);
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
        Assert.Equal(OutboxState.Pending, Assert.Single(await ScanMessagesAsync(world.A.Id)).State);
    }

    // A delivery kept the original and went no further: the next one finds it there, reads it again, and accepts the photo
    // when it is the upload - never writing over it.
    [Fact]
    public async Task An_original_already_kept_by_an_earlier_delivery_is_judged_not_replaced()
    {
        var world = await _harness.SeedAsync("msw-kept");
        var file = MediaUploadFacadeTests.Photo(MediaType.Png, 40_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        _originals.Put(world.A.Id, photo, file);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(file, _originals.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);
    }

    // ...and when what is there is not the upload, the photo is refused and that file removed with its staged one.
    [Fact]
    public async Task An_original_already_there_that_is_not_the_upload_refuses_the_photo()
    {
        var world = await _harness.SeedAsync("msw-kept-wrong");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Png, 40_000));
        _originals.Put(world.A.Id, photo, MediaUploadFacadeTests.Photo(MediaType.Png, 40_001));

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
        Assert.Empty(_staging.Files);
    }

    // Decided by another delivery while this one was copying - refused, say, at the end of its wait - the photo stays refused,
    // and the original this one just kept is taken back out.
    [Fact]
    public async Task A_photo_refused_while_its_original_was_being_kept_stays_refused_and_keeps_no_original()
    {
        var world = await _harness.SeedAsync("msw-race");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _originals.BeforeKeep = async _ =>
        {
            _originals.BeforeKeep = null;
            await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).Reject(MediaProblem.Unreadable));
        };

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await ScanMessagesAsync(world.A.Id)).State);
    }

    // PP6.6: deleted while its original was being kept, the same - the original is taken back out - and a look delivered
    // again for a photo gone takes out an original a failed removal left behind.
    [Fact]
    public async Task A_photo_deleted_while_its_original_was_being_kept_keeps_no_original()
    {
        var world = await _harness.SeedAsync("msw-deleted-race");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _originals.BeforeKeep = async _ =>
        {
            _originals.BeforeKeep = null;
            await _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == photo)));
        };
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);
        Assert.Empty(_originals.Files);

        _originals.Put(world.A.Id, photo, [1, 2, 3]);
        await DeliverAsync(worker, new MediaScanDueMessage(photo.Value), world.A.Id);
        Assert.Empty(_originals.Files);
    }

    [Fact]
    public async Task Competing_Workers_accept_each_photo_once()
    {
        var world = await _harness.SeedAsync("msw-compete");
        var photos = new List<(MediaAssetId Id, byte[] File)>();
        for (var i = 0; i < 8; i++)
        {
            var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 5_000 + i);
            photos.Add((await UploadAsync(world.A.Id, world.A.Owner, file), file));
        }

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker()), Processor(AddWorker()), Processor(AddWorker())]);

        foreach (var (id, file) in photos)
        {
            Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, id)).Status);
            Assert.Equal(file, _originals.Files[MediaAsset.OriginalBlobName(world.A.Id, id)]);
        }

        Assert.Equal(8, _originals.Files.Count);
        Assert.All(await ScanMessagesAsync(world.A.Id), m => Assert.Equal((OutboxState.Succeeded, 1), (m.State, m.Attempts)));
        Assert.Equal(8, _verdicts.Reads);
    }

    // A Worker that claimed and started the look and died: once the lease runs out another delivers it, once.
    [Fact]
    public async Task A_Worker_that_dies_mid_look_leaves_it_for_another_which_accepts_once()
    {
        var world = await _harness.SeedAsync("msw-crash");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        var dead = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        var store = dead.GetRequiredService<IOutboxStore>();
        var claimed = Assert.Single(await store.ClaimAsync([MediaScanDueMessage.OutboxType], 16, CancellationToken.None));
        Assert.NotNull(await store.StartAsync(claimed, CancellationToken.None));

        Time.Advance(Lease);
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 2), (message.State, message.Attempts));
    }

    // The store could not be reached: the look is retried after the outbox's backoff and the retry accepts the photo.
    [Fact]
    public async Task A_store_that_cannot_be_reached_is_retried()
    {
        var world = await _harness.SeedAsync("msw-retry");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.FailReads = 1;
        _originals.FailNextKeep = true;
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 3), (message.State, message.Attempts));
    }

    // A store that never comes back: the message is poisoned at its last attempt for an operator, and the photo is left
    // staged - closed, never accepted.
    [Fact]
    public async Task A_store_that_never_comes_back_poisons_the_look_and_the_photo_stays_staged()
    {
        var world = await _harness.SeedAsync("msw-poison");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.FailReads = int.MaxValue;
        var worker = AddWorker(maxAttempts: 2);

        Time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Poisoned, 2), (message.State, message.Attempts));
        Assert.Equal(nameof(MediaStorageUnavailableException), message.LastError);
        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
    }

    // The Worker stopping mid-copy hands the look back with its attempt charged and the photo still staged; the next Worker
    // accepts it once.
    [Fact]
    public async Task A_Worker_stopped_mid_copy_hands_the_look_back_and_the_next_accepts_once()
    {
        var world = await _harness.SeedAsync("msw-stop");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _originals.BeforeKeep = async token =>
        {
            _originals.BeforeKeep = null;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        var stopping = AddWorker();
        using var stop = new CancellationTokenSource();
        Time.Advance(TimeSpan.FromSeconds(15));

        var run = Processor(stopping).RunOnceAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        Assert.Equal(1, await run.WaitAsync(TimeSpan.FromSeconds(30)));

        var handedBack = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Pending, 1, (Guid?)null), (handedBack.State, handedBack.Attempts, handedBack.LeaseToken));
        Assert.Equal(MediaStatus.Staged, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(AddWorker())]);
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(file, Assert.Single(_originals.Files).Value);
    }

    // A refusal's removal that cannot reach the store is retried until it can.
    [Fact]
    public async Task A_removal_that_cannot_reach_the_store_is_retried()
    {
        var world = await _harness.SeedAsync("msw-removal");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Malicious);
        _staging.FailNextRemove = true;
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);
        Assert.Contains(MediaAsset.OriginalBlobName(world.A.Id, photo), _staging.Files.Keys);
        Assert.Equal(OutboxState.Pending, Assert.Single(await RemovalMessagesAsync(world.A.Id)).State);

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(worker)]);
        Assert.Empty(_staging.Files);
        var removal = Assert.Single(await RemovalMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 2), (removal.State, removal.Attempts));
    }

    // A removal delivered again, or for a photo that is not refused, removes nothing more.
    [Fact]
    public async Task A_removal_acts_only_on_a_refused_photo()
    {
        var world = await _harness.SeedAsync("msw-removal-only");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var worker = AddWorker();

        await DeliverAsync(worker, new MediaFileRemovalMessage(photo.Value), world.A.Id);

        Assert.Equal(file, _staging.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);
        Assert.Equal(0, _staging.Removals);
    }

    // add-media-feature's malicious file, end to end on a developer's machine: the stand-in scanner reads the staged bytes and
    // refuses a real photo's start with the EICAR test string inside, and passes the same photo without it.
    [Fact]
    public async Task The_development_scanner_refuses_a_photo_holding_the_test_virus_and_passes_one_without()
    {
        var world = await _harness.SeedAsync("msw-eicar");
        var clean = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 20_000);
        byte[] infected = [.. clean.AsSpan(0, 10_000), .. EicarTestFile.Signature(), .. clean.AsSpan(10_000)];
        var good = await UploadAsync(world.A.Id, world.A.Owner, clean);
        var bad = await UploadAsync(world.A.Id, world.A.Owner, infected);
        var worker = AddWorker(developmentScanner: true);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, good)).Status);
        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, bad)).Status);
        Assert.Equal(clean, Assert.Single(_originals.Files).Value);
        Assert.Equal(MediaAudit.MalwareFound, Assert.Single(await AuditAsync(world.A.Id)).Action);
    }

    // As Program composes it, without the in-memory stores: Defender's reader everywhere but a developer's machine, where the
    // stand-in replaces it - never both, and every registration resolves.
    [Theory]
    [InlineData(false, typeof(DefenderMediaScanVerdicts))]
    [InlineData(true, typeof(DevelopmentMediaScanVerdicts))]
    public async Task The_Worker_reads_Defenders_result_everywhere_but_a_developers_machine(bool development, Type reader)
    {
        var worker = AddWorker(developmentScanner: development, inMemory: false, extra: services =>
            services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true")));

        await using var scope = worker.CreateAsyncScope();
        Assert.IsType(reader, scope.ServiceProvider.GetRequiredService<IMediaScanVerdicts>());
        Assert.Single(worker.GetServices<OutboxHandlerRegistration>(), r => r.Type == MediaScanDueMessage.OutboxType);
        Assert.Single(worker.GetServices<OutboxHandlerRegistration>(), r => r.Type == MediaFileRemovalMessage.OutboxType);
    }

    // Template G's replay: a look delivered again once the photo is decided reads no result, copies nothing, and changes
    // nothing - no second accept, refusal, removal, or audit entry.
    [Fact]
    public async Task A_scan_delivered_again_after_its_decision_reads_and_changes_nothing()
    {
        var world = await _harness.SeedAsync("msw-replay");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var good = await UploadAsync(world.A.Id, world.A.Owner, file);
        var bad = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 11_000));
        _verdicts.Set(world.A.Id, bad, MediaScanVerdict.Malicious);
        var worker = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);
        var (goodBefore, badBefore, reads) = (await RowAsync(world.A.Id, good), await RowAsync(world.A.Id, bad), _verdicts.Reads);

        await DeliverAsync(worker, new MediaScanDueMessage(good.Value), world.A.Id);
        await DeliverAsync(worker, new MediaScanDueMessage(bad.Value), world.A.Id);

        Assert.Equal(reads, _verdicts.Reads);
        Assert.Equal(goodBefore.Version, (await RowAsync(world.A.Id, good)).Version);
        Assert.Equal(badBefore.Version, (await RowAsync(world.A.Id, bad)).Version);
        Assert.Equal(file, Assert.Single(_originals.Files).Value);
        Assert.Single(await RemovalMessagesAsync(world.A.Id));
        Assert.Single(await AuditAsync(world.A.Id));
        Assert.Single(await NormalizeMessagesAsync(world.A.Id));
    }

    // A refused photo keeps no original: one left behind - kept by a delivery just as another refused the photo, and not taken
    // back out - goes when the look is delivered again.
    [Fact]
    public async Task A_refused_photos_leftover_original_goes_when_its_look_comes_again()
    {
        var world = await _harness.SeedAsync("msw-leftover");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).Reject(MediaProblem.Unreadable));
        _originals.Put(world.A.Id, photo, [1, 2, 3]);

        await DeliverAsync(AddWorker(), new MediaScanDueMessage(photo.Value), world.A.Id);

        Assert.Empty(_originals.Files);
        Assert.Equal(0, _verdicts.Reads);
    }

    // A refusal that finds the photo decided meanwhile - accepted by another delivery while this one read its result -
    // changes nothing: the photo stays accepted with its original, and no removal or audit entry is written.
    [Fact]
    public async Task A_refusal_that_finds_the_photo_accepted_meanwhile_changes_nothing()
    {
        var world = await _harness.SeedAsync("msw-refuse-race");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Malicious);
        _verdicts.BeforeRead = async () =>
        {
            _verdicts.BeforeRead = null;
            await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).Accept());
        };

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(await RemovalMessagesAsync(world.A.Id));
        Assert.Empty(await AuditAsync(world.A.Id));
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await ScanMessagesAsync(world.A.Id)).State);
    }

    // PP6.4 (from review): a slow look that finds the photo accepted by another delivery - and already read and made ready,
    // which follows an acceptance within seconds - keeps its original. Only a photo refused meanwhile loses the copy just kept.
    [Fact]
    public async Task A_look_that_finds_the_photo_made_ready_meanwhile_keeps_its_original()
    {
        var world = await _harness.SeedAsync("msw-ready-race");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        _verdicts.BeforeRead = async () =>
        {
            _verdicts.BeforeRead = null;
            await _harness.ChangeAsync(world.A.Id, db =>
            {
                var row = db.Set<MediaAsset>().Single(m => m.Id == photo);
                row.Accept();
                row.MakeReady(40, 30);
            });
        };

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(file, _originals.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);
        Assert.Equal(0, _originals.Removals);
        Assert.Empty(await RemovalMessagesAsync(world.A.Id));
    }

    // Two deliveries of one photo's look at once - a lease that ran out under a slow one - both copy, and the row's lock
    // takes their decisions in turn: the photo is accepted once, its original kept, and nothing removed.
    [Fact]
    public async Task Two_deliveries_of_one_photos_look_at_once_accept_it_once_and_keep_its_original()
    {
        var world = await _harness.SeedAsync("msw-twice");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _originals.BeforeKeep = async token =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                both.TrySetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        };
        var worker = AddWorker();

        await Task.WhenAll(
            DeliverAsync(worker, new MediaScanDueMessage(photo.Value), world.A.Id),
            DeliverAsync(worker, new MediaScanDueMessage(photo.Value), world.A.Id));

        Assert.Equal(2, arrived);
        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(file, _originals.Files[MediaAsset.OriginalBlobName(world.A.Id, photo)]);
        Assert.Equal(0, _originals.Removals);
        Assert.Empty(await RemovalMessagesAsync(world.A.Id));
    }

    // The hash, not just the size: bytes of the very same length with one changed are never kept, whether found in staging
    // or already in the originals.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bytes_of_the_same_size_but_another_hash_are_never_kept(bool alreadyKept)
    {
        var world = await _harness.SeedAsync("msw-hash");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var other = (byte[])file.Clone();
        other[5_000] ^= 0xFF;
        if (alreadyKept)
        {
            _originals.Put(world.A.Id, photo, other);
        }
        else
        {
            _staging.Replace(world.A.Id, photo, other);
            _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(_staging.VersionOf(world.A.Id, photo)));
        }

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
        Assert.Empty(_staging.Files);
    }

    // add-media-feature's oversized file at the scan: bytes larger than any photo may be are refused at once - never a
    // failure retried until it is poisoned - whether found in staging or already in the originals.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_larger_than_any_photo_is_refused_at_once(bool alreadyKept)
    {
        var world = await _harness.SeedAsync("msw-oversized");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        var oversized = MediaUploadFacadeTests.Photo(MediaType.Jpeg, (int)MediaLimits.MaxUploadBytes + 1);
        if (alreadyKept)
        {
            _originals.Put(world.A.Id, photo, oversized);
        }
        else
        {
            _staging.Replace(world.A.Id, photo, oversized);
            _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(_staging.VersionOf(world.A.Id, photo)));
        }

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_originals.Files);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 1), (message.State, message.Attempts));
    }

    // A clean result, and the staged file gone by the time it is copied: refused, never waited on.
    [Fact]
    public async Task A_clean_result_for_a_file_gone_at_copy_time_refuses_the_photo()
    {
        var world = await _harness.SeedAsync("msw-gone-copy");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _verdicts.Set(world.A.Id, photo, MediaScanVerdict.Clean(_staging.VersionOf(world.A.Id, photo)));
        await _staging.RemoveAsync(world.A.Id, photo, CancellationToken.None);

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Single(await RemovalMessagesAsync(world.A.Id));
    }

    // Tidying the staged copy away is no part of the decision: a store that cannot be reached for it leaves the copy to
    // staging's own rule, and the photo is accepted on the first look all the same.
    [Fact]
    public async Task A_tidy_that_cannot_reach_staging_still_accepts_on_the_first_look()
    {
        var world = await _harness.SeedAsync("msw-tidy");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        _staging.FailNextRemove = true;

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Contains(MediaAsset.OriginalBlobName(world.A.Id, photo), _staging.Files.Keys);
        var message = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal((OutboxState.Succeeded, 1), (message.State, message.Attempts));
    }

    // PP6.4: a photo refused when it is read had a normalized copy, perhaps; its removal takes that too, with its original.
    [Fact]
    public async Task A_removal_takes_a_refused_photos_normalized_copy_too()
    {
        var world = await _harness.SeedAsync("msw-rm-normalized");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).Reject(MediaProblem.Unreadable));
        _originals.Put(world.A.Id, photo, [1, 2, 3]);
        _normalized.Put(world.A.Id, photo, [4, 5, 6]);

        await DeliverAsync(AddWorker(), new MediaFileRemovalMessage(photo.Value), world.A.Id);

        Assert.Empty(_staging.Files);
        Assert.Empty(_originals.Files);
        Assert.Empty(_normalized.Files);
    }

    // A removal for a photo that was accepted - not refused - removes nothing.
    [Fact]
    public async Task A_removal_for_an_accepted_photo_removes_nothing()
    {
        var world = await _harness.SeedAsync("msw-removal-accepted");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var worker = AddWorker();
        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);

        await DeliverAsync(worker, new MediaFileRemovalMessage(photo.Value), world.A.Id);

        Assert.Equal(MediaStatus.Accepted, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Equal(file, Assert.Single(_originals.Files).Value);
        Assert.Equal(0, _originals.Removals);
    }

    // PP6.6: a deleted photo's removal - from the message its delete staged, which carries its id and its original's hash, the
    // row being gone - takes every file kept for it: the staged upload, the original, the normalized copy, and everything
    // readers were sent. Safe to repeat.
    [Fact]
    public async Task A_deleted_photos_removal_takes_every_file_kept_for_it()
    {
        var world = await _harness.SeedAsync("msw-deleted");
        var photo = await UploadAsync(world.A.Id, world.A.Owner, MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000));
        var hash = (await RowAsync(world.A.Id, photo)).ContentHash;
        var folder = MediaDerivatives.Folder(world.A.Id, photo, hash);
        _originals.Put(world.A.Id, photo, [1, 2, 3]);
        _normalized.Put(world.A.Id, photo, [4, 5, 6]);
        _public.Put(world.A.Id, folder, "w320.avif", [7]);
        _public.Put(world.A.Id, folder, "pin-500-500.jpg", [8]);
        await _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == photo)));
        var worker = AddWorker();
        var message = new MediaPhotoDeletedMessage(photo.Value, Convert.ToHexStringLower(hash));

        await DeliverAsync(worker, message, world.A.Id);
        await DeliverAsync(worker, message, world.A.Id);

        Assert.Empty(_staging.Files);
        Assert.Empty(_originals.Files);
        Assert.Empty(_normalized.Files);
        Assert.Empty(_public.Files);
    }

    // ...only while no photo of that id is on the site, which a delete's message never finds: one that does removes nothing.
    [Fact]
    public async Task A_deleted_photos_removal_for_a_photo_still_there_removes_nothing()
    {
        var world = await _harness.SeedAsync("msw-deleted-not");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 10_000);
        var photo = await UploadAsync(world.A.Id, world.A.Owner, file);
        var hash = (await RowAsync(world.A.Id, photo)).ContentHash;
        _originals.Put(world.A.Id, photo, [1, 2, 3]);

        await DeliverAsync(AddWorker(), new MediaPhotoDeletedMessage(photo.Value, Convert.ToHexStringLower(hash)), world.A.Id);

        Assert.Equal(file, Assert.Single(_staging.Files).Value);
        Assert.Single(_originals.Files);
        Assert.Equal(0, _originals.Removals);
    }

    // A deleted photo's removal with no site, or with a hash this server never writes, names no folder of its own: poisoned at
    // once, with nothing removed.
    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("../../0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    public async Task A_deleted_photos_removal_with_no_hash_is_a_permanent_failure(string hash)
    {
        var world = await _harness.SeedAsync("msw-deleted-hash");
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            DeliverAsync(worker, new MediaPhotoDeletedMessage(Guid.NewGuid(), hash), world.A.Id));
        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            DeliverAsync(worker, new MediaPhotoDeletedMessage(Guid.NewGuid(), new string('a', 64)), site: null));
        Assert.Equal(0, _originals.Removals);
        Assert.Equal(0, _public.Removals);
    }

    // A message staged with no site reads no photo, which retrying cannot change: poisoned at once, nothing read.
    [Fact]
    public async Task A_look_or_a_removal_with_no_site_is_a_permanent_failure()
    {
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            DeliverAsync(worker, new MediaScanDueMessage(Guid.NewGuid()), site: null));
        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            DeliverAsync(worker, new MediaFileRemovalMessage(Guid.NewGuid()), site: null));
        Assert.Equal(0, _verdicts.Reads);
    }

    // Template F, end to end through the real store (Azurite) and Defender's reader, with the tag written as Defender writes
    // it: a clean upload is copied at the version scanned, accepted, and its staged copy tidied; a malicious one is refused
    // and both its files removed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Defenders_tag_decides_a_photo_through_the_real_store(bool clean)
    {
        var world = await _harness.SeedAsync("msw-real");
        var service = new BlobServiceClient(await _database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 6 * 1024 * 1024);
        var photo = new MediaAssetId(Guid.NewGuid());
        await new AzureBlobMediaStaging(service).StageAsync(world.A.Id, photo, new MemoryStream(file), CancellationToken.None);
        var row = MediaAssetRows.NewStaged(photo);
        MediaAssetRows.Plant(row, nameof(MediaAsset.SizeBytes), (long)file.Length);
        MediaAssetRows.Plant(row, nameof(MediaAsset.ContentHash), System.Security.Cryptography.SHA256.HashData(file));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var name = MediaAsset.OriginalBlobName(world.A.Id, photo);
        var staged = service.GetBlobContainerClient(MediaStorage.StagingContainer).GetBlobClient(name);
        await staged.SetTagsAsync(new Dictionary<string, string>
        {
            [DefenderMediaScanVerdicts.ResultTag] = clean ? DefenderMediaScanVerdicts.NoThreatsFound : DefenderMediaScanVerdicts.Malicious,
        });
        var worker = AddWorker(inMemory: false, extra: services => services.AddSingleton(service));

        await DeliverAsync(worker, new MediaScanDueMessage(photo.Value), world.A.Id);
        await DrainAsync([Processor(worker)]);

        var original = service.GetBlobContainerClient(MediaStorage.OriginalsContainer).GetBlobClient(name);
        Assert.Equal(clean ? MediaStatus.Accepted : MediaStatus.Rejected, (await RowAsync(world.A.Id, photo)).Status);
        Assert.False(await staged.ExistsAsync());
        Assert.Equal(clean, (bool)await original.ExistsAsync());
        if (clean)
        {
            Assert.Equal(file, (await original.DownloadContentAsync()).Value.Content.ToArray());
        }
    }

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

    // A Worker of its own over the shared database, composed as Program composes Media's share: the registration, the fake
    // clock, and every registration checked when it is built; the stores and the result in memory unless asked otherwise.
    private ServiceProvider AddWorker(
        int maxAttempts = MaxAttempts,
        bool developmentScanner = false,
        bool inMemory = true,
        Action<IServiceCollection>? extra = null)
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

        // As Program registers it.
        services.AddMediaScanning(useDevelopmentScanner: developmentScanner);
        if (inMemory)
        {
            // The stand-in scanner answers only against the emulator's account, which this client names.
            services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true"));
            services.Replace(ServiceDescriptor.Singleton<IMediaStaging>(_staging));
            services.Replace(ServiceDescriptor.Singleton<IMediaOriginals>(_originals));
            services.Replace(ServiceDescriptor.Singleton<IMediaNormalized>(_normalized));
            services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
            if (!developmentScanner)
            {
                services.Replace(ServiceDescriptor.Singleton<IMediaScanVerdicts>(_verdicts));
            }
        }

        services.AddOutboxDispatcher(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        extra?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _workers.Add(provider);
        return provider;
    }

    /// <summary>Delivers <paramref name="message"/> as the Worker's processor would, staged under <paramref name="site"/>.</summary>
    internal static async Task DeliverAsync<TMessage>(ServiceProvider worker, TMessage message, SiteId? site)
        where TMessage : IOutboxMessage
    {
        var registration = worker.GetServices<OutboxHandlerRegistration>().Single(r => r.Type == TMessage.OutboxType);
        await using var scope = worker.CreateAsyncScope();
        await registration.InvokeAsync(
            scope.ServiceProvider,
            JsonSerializer.Serialize(message, OutboxRules.Json),
            new OutboxDelivery(Guid.NewGuid(), site, 1),
            CancellationToken.None);
    }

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

    private Task<List<OutboxMessage>> ScanMessagesAsync(SiteId site) => MessagesAsync(site, MediaScanDueMessage.OutboxType);

    private Task<List<OutboxMessage>> RemovalMessagesAsync(SiteId site) => MessagesAsync(site, MediaFileRemovalMessage.OutboxType);

    private Task<List<OutboxMessage>> NormalizeMessagesAsync(SiteId site) => MessagesAsync(site, MediaNormalizeDueMessage.OutboxType);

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
            .Where(e => e.SiteId == site.Value && e.Action == MediaAudit.MalwareFound)
            .ToListAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
