using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using ImageMagick;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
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

// PP6.5 (MED-002, RND-006; Template G): making what readers are sent, through the Worker's own composition - scanning,
// normalizing, and these derivatives as Program registers them, every registration checked - and its outbox processor, over
// the migrated database, with the stores in memory and the real image library. An upload is scanned, read, made ready, and
// then sent as every width and format and as its pin, once, however many Workers compete, after a Worker dies, after a
// failure, and after one stopped partway; a photo not ready owes nothing; a refused photo keeps nothing; and a normalized
// copy that is gone or will not read poisons the message with the photo left ready, never taken away from readers. The other
// site is MediaDerivativesTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaDerivativesWorkerTests : IAsyncLifetime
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

    public MediaDerivativesWorkerTests(MigratedDatabase database)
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

    // The whole way: an upload is scanned, read, made ready, and - from the message that reading staged - sent as every width
    // and format its own size allows, plus its pin, each at the size planned and of the type it will be served as.
    [Fact]
    public async Task A_ready_photo_is_sent_as_every_width_and_its_pin_once()
    {
        var world = await _harness.SeedAsync("mdw-whole");
        var photo = await UploadAsync(world.A.Id, world.A.Author, Jpeg(700, 500));
        var worker = AddWorker();

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(worker)]);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, 700, 500), (row.Status, row.Width, row.Height));
        var plan = MediaDerivatives.Plan(700, 500, row.FocalX, row.FocalY);
        Assert.Equal(
            plan.Select(v => v.Name).Order(StringComparer.Ordinal),
            _public.NamesIn(world.A.Id, FolderOf(world.A.Id, row)));

        foreach (var variant in plan)
        {
            var kept = _public.Files[MediaDerivatives.BlobName(world.A.Id, FolderOf(world.A.Id, row), variant.Name)];
            Assert.Equal(MediaDerivatives.ContentType(variant.Format), kept.ContentType);
            using var image = new MagickImage(kept.Content);
            Assert.Equal(((uint)variant.Width, (uint)variant.Height), (image.Width, image.Height));
        }

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 1), (making.State, making.Attempts));
    }

    // Nothing is made for a photo too small to fill a rung beyond its own width, and nothing is ever stretched.
    [Fact]
    public async Task A_small_photo_is_sent_at_its_own_size_alone()
    {
        var world = await _harness.SeedAsync("mdw-small");
        var photo = await ReadyAsync(world.A.Id, Jpeg(240, 180), 240, 180);

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        Assert.Equal(
            ["pin-333-667.jpg", "w240.avif", "w240.jpg", "w240.webp"],
            _public.NamesIn(world.A.Id, await FolderAsync(world.A.Id, photo)));
    }

    // A delivery that kept only part of the set: the next keeps what is left, and makes nothing that is already there.
    [Fact]
    public async Task A_part_of_the_set_kept_earlier_is_finished_and_not_made_again()
    {
        var world = await _harness.SeedAsync("mdw-part");
        var photo = await ReadyAsync(world.A.Id, Jpeg(700, 500), 700, 500);
        var folder = await FolderAsync(world.A.Id, photo);
        var plan = MediaDerivatives.Plan(700, 500, 333, 667);
        foreach (var variant in plan.Take(4))
        {
            _public.Put(world.A.Id, folder, variant.Name, [1, 2, 3]);
        }

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        Assert.Equal(plan.Count, _public.NamesIn(world.A.Id, folder).Count);

        // The four put there earlier are exactly as they were: a file is never made or written again under its own name.
        foreach (var variant in plan.Take(4))
        {
            Assert.Equal([1, 2, 3], _public.Files[MediaDerivatives.BlobName(world.A.Id, folder, variant.Name)].Content);
        }

        Assert.Equal(plan.Count - 4, _public.Keeps);
    }

    // Template G's replay: a making delivered again once the photo has everything it owes opens nothing and keeps nothing.
    [Fact]
    public async Task A_making_delivered_again_keeps_and_reads_nothing_more()
    {
        var world = await _harness.SeedAsync("mdw-replay");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker();
        await DeliverAsync(worker, photo, world.A.Id);
        var (opens, keeps, files) = (_normalized.Opens, _public.Keeps, _public.Files.Count);

        await DeliverAsync(worker, photo, world.A.Id);

        Assert.Equal((opens, keeps, files), (_normalized.Opens, _public.Keeps, _public.Files.Count));
        Assert.All(
            await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType),
            m => Assert.Equal(OutboxState.Succeeded, m.State));
    }

    // A photo not ready owes nothing: one still waiting for its scan, and one accepted whose reading is poisoned and which
    // has no copy at all. Neither is read for, and the reading that makes it ready stages the making again.
    [Theory]
    [InlineData("staged")]
    [InlineData("accepted")]
    public async Task A_photo_that_is_not_ready_is_sent_nothing(string status)
    {
        var world = await _harness.SeedAsync("mdw-notready");
        var row = MediaAssetRows.NewIn(world.A.Id, status == "staged" ? MediaStatus.Staged : MediaStatus.Accepted);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));

        await DeliverAsync(AddWorker(), row.Id, world.A.Id);

        Assert.Empty(_public.Files);
        Assert.Equal((0, 0), (_normalized.Opens, _public.Lists));
        Assert.Equal(status == "staged" ? MediaStatus.Staged : MediaStatus.Accepted, (await RowAsync(world.A.Id, row.Id)).Status);
    }

    // A photo refused for good keeps nothing: files a delivery kept just as it was refused are taken back out.
    [Fact]
    public async Task A_refused_photo_keeps_nothing()
    {
        var world = await _harness.SeedAsync("mdw-refused");
        var row = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var folder = await FolderAsync(world.A.Id, row.Id);
        _public.Put(world.A.Id, folder, "w320.jpg", [1, 2, 3]);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).Reject(MediaProblem.Unreadable));

        await DeliverAsync(AddWorker(), row.Id, world.A.Id);

        Assert.Empty(_public.Files);
        Assert.Equal(0, _normalized.Opens);
    }

    // ...and a refusal's own removal takes them too, whichever file of the photo's it is for (PP6.3's message).
    [Fact]
    public async Task A_refusals_removal_takes_what_readers_were_sent()
    {
        var world = await _harness.SeedAsync("mdw-removal");
        var row = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var folder = await FolderAsync(world.A.Id, row.Id);
        _public.Put(world.A.Id, folder, "w320.jpg", [1, 2, 3]);
        _public.Put(world.A.Id, folder, "pin-333-667.jpg", [4, 5, 6]);
        _originals.Put(world.A.Id, row.Id, [7]);
        _normalized.Put(world.A.Id, row.Id, [8]);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).Reject(MediaProblem.Unreadable));

        await MediaScanWorkerTests.DeliverAsync(AddWorker(), new MediaFileRemovalMessage(row.Id.Value), world.A.Id);

        Assert.Empty(_public.Files);
        Assert.Empty(_originals.Files);
        Assert.Empty(_normalized.Files);
    }

    // One site, two rows, the very same file: each keeps its own files, and refusing one takes only its own. Without the
    // photo's id in the folder the two would share one, and this refusal - for a reason that says nothing about the bytes -
    // would take the live row's files while it went on being usable, with nothing to make them again.
    [Fact]
    public async Task Two_photos_of_one_site_holding_the_same_file_keep_their_own_files()
    {
        var world = await _harness.SeedAsync("mdw-twins");
        var copy = Jpeg(400, 300);
        var live = await ReadyAsync(world.A.Id, copy, 400, 300);
        var doomed = await ReadyAsync(world.A.Id, copy, 400, 300);
        var worker = AddWorker();
        await DeliverAsync(worker, live, world.A.Id);
        await DeliverAsync(worker, doomed, world.A.Id);

        var (liveFolder, doomedFolder) = (await FolderAsync(world.A.Id, live), await FolderAsync(world.A.Id, doomed));
        Assert.NotEqual(liveFolder, doomedFolder);
        var plan = MediaDerivatives.Plan(400, 300, 333, 667);
        Assert.Equal(plan.Count, _public.NamesIn(world.A.Id, liveFolder).Count);
        Assert.Equal(plan.Count, _public.NamesIn(world.A.Id, doomedFolder).Count);

        // The second is refused for good - a scan that never answered, say - and its files are removed.
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == doomed).Reject(MediaProblem.Unreadable));
        await MediaScanWorkerTests.DeliverAsync(worker, new MediaFileRemovalMessage(doomed.Value), world.A.Id);

        Assert.Empty(_public.NamesIn(world.A.Id, doomedFolder));
        Assert.Equal(plan.Count, _public.NamesIn(world.A.Id, liveFolder).Count);
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, live)).Status);
    }

    // A copy that is not the size the photo is recorded at cannot be this photo's: nothing is made, rather than every file
    // stretched to a shape the photo never had.
    [Fact]
    public async Task A_copy_of_another_size_is_not_stretched_to_the_plan()
    {
        var world = await _harness.SeedAsync("mdw-mismatch");
        var photo = await ReadyAsync(world.A.Id, Jpeg(401, 300), 400, 300);
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverAsync(worker, photo, world.A.Id));

        Assert.Empty(_public.Files);
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
    }

    // The copy a ready photo was read from is gone: no retry can mend that, so the making is poisoned at once for an
    // operator - and the photo is left ready, because readers may be seeing it and the fault is not its own.
    [Fact]
    public async Task A_ready_photo_whose_copy_is_gone_poisons_the_making_and_stays_ready()
    {
        var world = await _harness.SeedAsync("mdw-gone");
        var row = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverAsync(worker, row.Id, world.A.Id));

        // PP6.6: still ready, and the blogger is told it was not prepared for readers.
        var after = await RowAsync(world.A.Id, row.Id);
        Assert.Equal((MediaStatus.Ready, MediaProblem.CopyUnusable), (after.Status, after.Problem));
        Assert.Empty(_public.Files);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaFileRemovalMessage.OutboxType));
    }

    // ...and one whose copy is there but is no copy any more is the same: poisoned, the photo left ready, never refused.
    [Fact]
    public async Task A_ready_photo_whose_copy_will_not_read_poisons_the_making_and_stays_ready()
    {
        var world = await _harness.SeedAsync("mdw-damaged");
        var photo = await ReadyAsync(world.A.Id, [0xFF, 0xD8, 0xFF], 400, 300);
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverAsync(worker, photo, world.A.Id));

        var after = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, MediaProblem.CopyUnusable), (after.Status, after.Problem));
        Assert.Empty(_public.Files);
    }

    // PP6.6: a copy over the byte limit - a very large see-through photo's lossless copy - is the one problem an operator can
    // act on, so it is kept apart from the others; the blogger is told the same as for any copy that cannot be used.
    [Fact]
    public async Task A_copy_too_large_to_read_is_kept_as_its_own_problem()
    {
        var world = await _harness.SeedAsync("mdw-bytes");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker(extra: services =>
            services.Replace(ServiceDescriptor.Singleton<IPhotoDerivatives>(new AnsweringRenderer(PhotoRendering.TooManyBytes))));

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverAsync(worker, photo, world.A.Id));

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, MediaProblem.CopyTooLarge, Start), (row.Status, row.Problem, row.UpdatedAt));
        Assert.Equal(MediaPhotoProblem.NotPrepared, MediaPhotoRules.Told(row.Problem));
        Assert.Empty(_public.Files);
    }

    // PP6.6: a photo told it was not prepared is told so no longer once its files are made after all - a copy put right by an
    // operator, and the making staged again.
    [Fact]
    public async Task A_photo_that_was_not_prepared_is_told_it_is_once_its_files_are_made()
    {
        var world = await _harness.SeedAsync("mdw-mended");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).MarkNotPrepared(MediaProblem.CopyUnusable));

        await DeliverAsync(AddWorker(), photo, world.A.Id);

        var row = await RowAsync(world.A.Id, photo);
        Assert.Equal((MediaStatus.Ready, (MediaProblem?)null), (row.Status, row.Problem));
        Assert.Equal(MediaDerivatives.Plan(400, 300, 333, 667).Count, _public.NamesIn(world.A.Id, FolderOf(world.A.Id, row)).Count);
    }

    // ...and one with nothing to make, every file already there, is told so too, without a file read.
    [Fact]
    public async Task A_photo_that_was_not_prepared_and_has_every_file_is_told_it_is()
    {
        var world = await _harness.SeedAsync("mdw-already");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker();
        await DeliverAsync(worker, photo, world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).MarkNotPrepared(MediaProblem.CopyUnusable));
        var opens = _normalized.Opens;

        await DeliverAsync(worker, photo, world.A.Id);

        Assert.Null((await RowAsync(world.A.Id, photo)).Problem);
        Assert.Equal(opens, _normalized.Opens);
    }

    // PP6.6, from review: a photo deleted while its files were being made - its removal taking the copy, so the reading finds
    // none - is no broken copy: nothing is owed, nothing is poisoned, and no problem is written to a row that is gone.
    [Fact]
    public async Task A_photo_deleted_while_its_files_were_made_is_not_poisoned_as_a_broken_copy()
    {
        var world = await _harness.SeedAsync("mdw-deleted-render");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker(extra: services => services.Replace(ServiceDescriptor.Singleton<IPhotoDerivatives>(new AnsweringRenderer(
            PhotoRendering.Unreadable,
            () => _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == photo)))))));

        await DeliverAsync(worker, photo, world.A.Id);

        Assert.Empty(_public.Files);
    }

    // PP6.5's recorded leak, closed (PP6.6): a photo deleted - or refused - between its files being made and kept, with its
    // removal run in that moment, would keep the files the delivery then wrote, with nothing to remove them. The delivery reads
    // the row again once they are kept and takes them back out itself.
    [Theory]
    [InlineData("deleted")]
    [InlineData("refused")]
    public async Task A_photo_gone_while_its_files_were_kept_keeps_none_of_them(string how)
    {
        var world = await _harness.SeedAsync("mdw-gone-mid");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var folder = await FolderAsync(world.A.Id, photo);
        var worker = AddWorker();
        _public.BeforeKeep = async token =>
        {
            _public.BeforeKeep = null;
            await _harness.ChangeAsync(world.A.Id, db =>
            {
                var row = db.Set<MediaAsset>().Single(m => m.Id == photo);
                if (how == "deleted")
                {
                    db.Remove(row);
                }
                else
                {
                    row.Reject(MediaProblem.Unreadable);
                }
            });

            // Its removal, run now - before this delivery keeps anything - finds nothing to remove.
            await _public.RemoveAllAsync(world.A.Id, folder, token);
        };

        await DeliverAsync(worker, photo, world.A.Id);

        Assert.Empty(_public.NamesIn(world.A.Id, folder));
        Assert.True(_public.Keeps > 0);
    }

    // The store could not be reached - to list, then to keep: retried after the outbox's backoff, and the third look sends
    // the photo.
    [Fact]
    public async Task A_store_that_cannot_be_reached_is_retried()
    {
        var world = await _harness.SeedAsync("mdw-retry");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker();
        await StageAsync(world.A.Id, photo);
        _public.FailLists = 1;
        _public.FailKeeps = 1;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 3), (making.State, making.Attempts));
        Assert.Equal(
            MediaDerivatives.Plan(400, 300, 333, 667).Count,
            _public.NamesIn(world.A.Id, await FolderAsync(world.A.Id, photo)).Count);
    }

    // A store that never comes back: the making is poisoned at its last attempt for an operator, and the photo is left
    // ready - a store that cannot be written takes no photo away from readers.
    [Fact]
    public async Task A_store_that_never_comes_back_poisons_the_making_and_the_photo_stays_ready()
    {
        var world = await _harness.SeedAsync("mdw-poison");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker(maxAttempts: 2);
        await StageAsync(world.A.Id, photo);
        _public.FailLists = int.MaxValue;

        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Poisoned, 2, nameof(MediaStorageUnavailableException)), (making.State, making.Attempts, making.LastError));
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
    }

    // A reader that fails for its host's reasons - memory, the temporary file, a reader missing from the build - is retried,
    // never a refusal and never a poisoning of the photo.
    [Fact]
    public async Task A_reader_that_fails_for_its_hosts_reasons_is_retried()
    {
        var world = await _harness.SeedAsync("mdw-host");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var worker = AddWorker(extra: services =>
            services.Replace(ServiceDescriptor.Singleton<IPhotoDerivatives>(new FailingRenderer(1))));
        await StageAsync(world.A.Id, photo);

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 2), (making.State, making.Attempts));
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
    }

    [Fact]
    public async Task Competing_Workers_send_each_photo_once()
    {
        var world = await _harness.SeedAsync("mdw-compete");
        var photos = new List<MediaAssetId>();
        for (var i = 0; i < 5; i++)
        {
            photos.Add(await UploadAsync(world.A.Id, world.A.Owner, Jpeg(300 + (i * 10), 200)));
        }

        Time.Advance(TimeSpan.FromSeconds(15));
        await DrainAsync([Processor(AddWorker()), Processor(AddWorker()), Processor(AddWorker())]);

        foreach (var photo in photos)
        {
            var row = await RowAsync(world.A.Id, photo);
            Assert.Equal(
                MediaDerivatives.Plan(row.Width!.Value, row.Height!.Value, row.FocalX, row.FocalY).Count,
                _public.NamesIn(world.A.Id, FolderOf(world.A.Id, row)).Count);
        }

        Assert.All(
            await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType),
            m => Assert.Equal((OutboxState.Succeeded, 1), (m.State, m.Attempts)));
    }

    // Two deliveries of one making at once - a lease that ran out under a slow one - both make the files, and each is kept
    // once: a file is written only where nothing is, so the second delivery's bytes are never put over the first's.
    [Fact]
    public async Task Two_deliveries_of_one_making_at_once_keep_each_file_once()
    {
        var world = await _harness.SeedAsync("mdw-twice");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _public.BeforeKeep = async token =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                both.TrySetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        };
        var worker = AddWorker();

        await Task.WhenAll(DeliverAsync(worker, photo, world.A.Id), DeliverAsync(worker, photo, world.A.Id));

        var plan = MediaDerivatives.Plan(400, 300, 333, 667);
        Assert.Equal(plan.Count, _public.NamesIn(world.A.Id, await FolderAsync(world.A.Id, photo)).Count);
        Assert.Equal(0, _public.Removals);
    }

    // A Worker that claimed and started the making and died: once the lease runs out another delivers it, once.
    [Fact]
    public async Task A_Worker_that_dies_mid_making_leaves_it_for_another_which_finishes_it_once()
    {
        var world = await _harness.SeedAsync("mdw-crash");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var dead = AddWorker();
        await StageAsync(world.A.Id, photo);
        var store = dead.GetRequiredService<IOutboxStore>();
        var claimed = Assert.Single(await store.ClaimAsync([MediaDerivativesDueMessage.OutboxType], 16, CancellationToken.None));
        Assert.NotNull(await store.StartAsync(claimed, CancellationToken.None));

        Time.Advance(Lease);
        await DrainAsync([Processor(AddWorker())]);

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 2), (making.State, making.Attempts));
        Assert.Equal(
            MediaDerivatives.Plan(400, 300, 333, 667).Count,
            _public.NamesIn(world.A.Id, await FolderAsync(world.A.Id, photo)).Count);
    }

    // The Worker stopping mid-making hands it back with its attempt charged and the photo still ready; the next finishes it.
    [Fact]
    public async Task A_Worker_stopped_mid_making_hands_it_back_and_the_next_finishes_it()
    {
        var world = await _harness.SeedAsync("mdw-stop");
        var photo = await ReadyAsync(world.A.Id, Jpeg(400, 300), 400, 300);
        var stopping = AddWorker();
        await StageAsync(world.A.Id, photo);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _public.BeforeKeep = async token =>
        {
            _public.BeforeKeep = null;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        using var stop = new CancellationTokenSource();

        var run = Processor(stopping).RunOnceAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        Assert.Equal(1, await run.WaitAsync(TimeSpan.FromSeconds(30)));

        var handedBack = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Pending, 1, (Guid?)null), (handedBack.State, handedBack.Attempts, handedBack.LeaseToken));
        Assert.Equal(MediaStatus.Ready, (await RowAsync(world.A.Id, photo)).Status);
        Assert.Empty(_public.Files);

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(AddWorker())]);
        Assert.Equal(
            MediaDerivatives.Plan(400, 300, 333, 667).Count,
            _public.NamesIn(world.A.Id, await FolderAsync(world.A.Id, photo)).Count);
    }

    // A message staged with no site reads no photo, which retrying cannot change: poisoned at once, nothing opened.
    [Fact]
    public async Task A_making_with_no_site_is_a_permanent_failure()
    {
        var worker = AddWorker();

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            MediaScanWorkerTests.DeliverAsync(worker, new MediaDerivativesDueMessage(Guid.NewGuid()), site: null));
        Assert.Equal((0, 0), (_normalized.Opens, _public.Lists));
    }

    // As Program composes it, without the in-memory stores: one image library for the process behind both the interfaces it
    // answers, the public store's own gateway, and the making's handler.
    [Fact]
    public async Task The_Worker_sends_photos_with_one_real_image_library()
    {
        var worker = AddWorker(inMemory: false, extra: services => services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true")));

        await using var scope = worker.CreateAsyncScope();
        var library = Assert.IsType<MagickPhotoNormalizer>(scope.ServiceProvider.GetRequiredService<IPhotoDerivatives>());
        Assert.Same(library, scope.ServiceProvider.GetRequiredService<IPhotoNormalizer>());
        Assert.Same(library, worker.GetRequiredService<MagickPhotoNormalizer>());
        Assert.IsType<AzureBlobMediaPublic>(scope.ServiceProvider.GetRequiredService<IMediaPublic>());
        Assert.Single(worker.GetServices<OutboxHandlerRegistration>(), r => r.Type == MediaDerivativesDueMessage.OutboxType);
    }

    // Through the real store (Azurite): a ready photo's copy in media-normalized becomes files in media-public under the
    // site's id, the photo's folder, and each file's own name, served as its type and held for a year.
    [Fact]
    public async Task A_copy_becomes_files_in_the_public_container_through_the_real_store()
    {
        var world = await _harness.SeedAsync("mdw-real");
        var service = new BlobServiceClient(await _database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));
        var row = MediaAssetRows.NewReady(world.A.Id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Width), 400);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Height), 300);
        await new AzureBlobMediaNormalized(service).KeepAsync(
            world.A.Id,
            row.Id,
            new MemoryStream(Jpeg(400, 300)),
            CancellationToken.None);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var worker = AddWorker(inMemory: false, extra: services => services.AddSingleton(service));

        await DeliverAsync(worker, row.Id, world.A.Id);

        var folder = FolderOf(world.A.Id, row);
        var container = service.GetBlobContainerClient(MediaStorage.PublicContainer);
        foreach (var variant in MediaDerivatives.Plan(400, 300, row.FocalX, row.FocalY))
        {
            var kept = (await container.GetBlobClient(MediaDerivatives.BlobName(world.A.Id, folder, variant.Name))
                .DownloadContentAsync()).Value;
            Assert.Equal(
                (MediaDerivatives.ContentType(variant.Format), "public, max-age=31536000, immutable"),
                (kept.Details.ContentType, kept.Details.CacheControl));
            using var image = new MagickImage(kept.Content.ToArray());
            Assert.Equal(((uint)variant.Width, (uint)variant.Height), (image.Width, image.Height));
        }
    }

    private static byte[] Jpeg(int width, int height) => TestPhotos.Convert(TestPhotos.Png(width, height), MagickFormat.Jpeg);

    private static string FolderOf(SiteId site, MediaAsset row) => MediaDerivatives.Folder(site, row.Id, row.ContentHash);

    private async Task<string> FolderAsync(SiteId site, MediaAssetId photo) => FolderOf(site, await RowAsync(site, photo));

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

    /// <summary>A ready photo of <paramref name="site"/> whose normalized copy is <paramref name="copy"/>.</summary>
    private async Task<MediaAssetId> ReadyAsync(SiteId site, byte[] copy, int width, int height)
    {
        var row = MediaAssetRows.NewReady(site);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Width), width);
        MediaAssetRows.Plant(row, nameof(MediaAsset.Height), height);
        await _harness.ChangeAsync(site, db => db.Add(row));
        _normalized.Put(site, row.Id, copy);
        return row.Id;
    }

    /// <summary>Stages the making of <paramref name="photo"/>'s files as its reading would have, so the outbox delivers it.</summary>
    private async Task StageAsync(SiteId site, MediaAssetId photo)
    {
        await using var scope = _harness.In(site);
        var outbox = scope.ServiceProvider.GetRequiredService<PantryPress.Domain.Managers.Outbox.IOutbox>();
        outbox.Enqueue(new MediaDerivativesDueMessage(photo.Value), SiteScope.Current);
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().SaveChangesAsync();
    }

    // A Worker of its own over the shared database, composed as Program composes Media's share: scanning, normalizing, and
    // the making, the fake clock, and every registration checked when it is built; the stores in memory unless asked.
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
        services.AddMediaDerivatives();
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
        MediaScanWorkerTests.DeliverAsync(worker, new MediaDerivativesDueMessage(photo.Value), site);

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

    // The real image library, failing for its host's reasons the first given number of times.
    private sealed class FailingRenderer(int failures) : IPhotoDerivatives
    {
        private readonly MagickPhotoNormalizer _real = new();
        private int _left = failures;

        public Task<PhotoRendering> RenderAsync(
            Stream copy,
            PhotoSize expected,
            IReadOnlyList<DerivativeVariant> wanted,
            CancellationToken cancellationToken) =>
            Interlocked.Decrement(ref _left) >= 0
                ? throw new PhotoReaderUnavailableException()
                : _real.RenderAsync(copy, expected, wanted, cancellationToken);
    }

    // An image library that gives one answer whatever it is asked, without reading the copy - after doing something else
    // first, when a test asks it to.
    private sealed class AnsweringRenderer(PhotoRendering answer, Func<Task>? meanwhile = null) : IPhotoDerivatives
    {
        public async Task<PhotoRendering> RenderAsync(
            Stream copy,
            PhotoSize expected,
            IReadOnlyList<DerivativeVariant> wanted,
            CancellationToken cancellationToken)
        {
            if (meanwhile is not null)
            {
                await meanwhile();
            }

            return answer;
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
