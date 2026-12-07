using System.Diagnostics.Metrics;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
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
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.Media;

// PP6.7 (MED-004; Template G): the sweep of what readers are sent, through the Worker's own registration and its outbox
// processor, over the migrated database, with the store in memory. It ships in dry run - deciding exactly, removing nothing; it
// removes only what no plan names, and nothing inside the grace period, looking again when that is due; a gone or refused
// photo's files go; and it is safe however it is delivered - held to its time, twice at once, again, after a Worker dies or
// stops, through a store that fails for a while or for good - and in a race with a making or a focal point moved back. The
// other site is MediaSweepTwoSiteTests'; the rules are MediaSweepRulesTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaSweepWorkerTests : IAsyncLifetime
{
    private const int MaxAttempts = 6;
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Grace = MediaSweep.GracePeriod;

    private readonly MigratedDatabase _database;
    private readonly InMemoryMediaPublic _public = new();
    private readonly List<ServiceProvider> _workers = [];
    private TwoSiteHarness _harness = null!;
    private string _connectionString = string.Empty;

    public MediaSweepWorkerTests(MigratedDatabase database)
    {
        _database = database;
    }

    private FakeTimeProvider Time { get; } = new(Start);

    public async Task InitializeAsync()
    {
        _connectionString = await _database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName)
            ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");
        _harness = await TwoSiteHarness.CreateAsync(_database);

        // Tests in this collection run one at a time; sweeps other tests left pending are not this class's to deliver.
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .Where(m => (m.Type == MediaSweepDueMessage.OutboxType || m.Type == MediaDerivativesDueMessage.OutboxType)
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

    // Dry run is the default: the old pin is decided on exactly as a removing sweep would, and stays where it is.
    [Fact]
    public async Task A_dry_run_reports_an_old_pin_and_removes_nothing()
    {
        var world = await _harness.SeedAsync("msw-dry");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace - TimeSpan.FromDays(1));
        var worker = AddWorker(remove: null);
        Assert.False(worker.GetRequiredService<IOptions<MediaSweepOptions>>().Value.Remove);
        var before = _public.NamesIn(world.A.Id, folder);
        await StageAsync(world.A.Id, photo, Start);

        await DrainAsync([Processor(worker)]);

        Assert.Equal(before, _public.NamesIn(world.A.Id, folder));
        Assert.Contains(OldPin, before);
        Assert.Equal(0, _public.Removals);

        // What it reported is looked at again a grace period on, so turning removing on later still takes it.
        var sweeps = await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType);
        Assert.Single(sweeps, m => (m.State, m.Attempts) == (OutboxState.Succeeded, 1));
        Assert.Equal(Start + Grace, Assert.Single(sweeps, m => m.State == OutboxState.Pending).AvailableAt);

        Time.SetUtcNow(Start + Grace);
        await DrainAsync([Processor(AddWorker())]);
        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
        Assert.DoesNotContain(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType), m => m.State == OutboxState.Pending);
    }

    // The dry run's report: each file it would remove logged by name, and counted by its action alone; a removing sweep counts
    // what it removed; a sweep with nothing due records nothing.
    [Fact]
    public async Task The_sweep_reports_each_file_and_counts_it_by_its_action()
    {
        var world = await _harness.SeedAsync("msw-report");
        var (photo, _) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var hash = (await RowAsync(world.A.Id, photo)).ContentHash;
        var (moved, _) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - TimeSpan.FromDays(1));
        var movedHash = (await RowAsync(world.A.Id, moved)).ContentHash;

        var dry = AddWorker(remove: false, extra: services => services.AddFakeLogging());
        using (var files = new MetricCollector<long>(dry.GetRequiredService<IMeterFactory>(), "PantryPress.Media", "pantrypress.media.sweep.files"))
        {
            await DeliverAsync(dry, photo, hash, world.A.Id);
            await DeliverAsync(dry, moved, movedHash, world.A.Id);

            var measured = Assert.Single(files.GetMeasurementSnapshot());
            Assert.Equal(1, measured.Value);
            Assert.Equal(["action"], measured.Tags.Keys);
            Assert.Equal("would-remove", measured.Tags["action"]);
            Assert.Contains(
                dry.GetFakeLogCollector().GetSnapshot(),
                log => log.Message.Contains("would remove", StringComparison.Ordinal)
                    && log.Message.Contains(OldPin, StringComparison.Ordinal)
                    && log.Message.Contains(photo.Value.ToString(), StringComparison.Ordinal));
        }

        var removing = AddWorker();
        using var removed = new MetricCollector<long>(removing.GetRequiredService<IMeterFactory>(), "PantryPress.Media", "pantrypress.media.sweep.files");
        await DeliverAsync(removing, photo, hash, world.A.Id);
        var measurement = Assert.Single(removed.GetMeasurementSnapshot());
        Assert.Equal((1L, "removed"), (measurement.Value, measurement.Tags["action"]));
    }

    // A point with no date - never moved since PP6.7 - is judged by the row's last change, which is no earlier than any move.
    [Fact]
    public async Task A_point_with_no_date_is_judged_by_the_rows_last_change()
    {
        var world = await _harness.SeedAsync("msw-undated");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: null);
        var changed = Start - TimeSpan.FromDays(1);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == photo).UpdatedAt = changed);
        await StageAsync(world.A.Id, photo, Start);

        await DrainAsync([Processor(AddWorker())]);

        Assert.Contains(OldPin, _public.NamesIn(world.A.Id, folder));
        Assert.Equal(changed + Grace, Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType), m => m.State == OutboxState.Pending).AvailableAt);
    }

    // Removing: the pin no plan names goes, and every file the plan names stays, however old.
    [Fact]
    public async Task A_removing_sweep_takes_an_old_pin_and_nothing_the_plan_names()
    {
        var world = await _harness.SeedAsync("msw-remove");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var plan = await PlanAsync(world.A.Id, photo);
        await StageAsync(world.A.Id, photo, Start);

        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(plan.Order(StringComparer.Ordinal), _public.NamesIn(world.A.Id, folder));
        Assert.Empty(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
    }

    // Moved two days ago: nothing goes, and the sweep holds itself until the grace has passed since the move - not before.
    [Fact]
    public async Task Nothing_goes_inside_the_grace_and_the_sweep_looks_again_when_it_has_passed()
    {
        var world = await _harness.SeedAsync("msw-grace");
        var moved = Start - TimeSpan.FromDays(2);
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: moved);
        var worker = AddWorker();
        await StageAsync(world.A.Id, photo, Start);

        await DrainAsync([Processor(worker)]);

        Assert.Contains(OldPin, _public.NamesIn(world.A.Id, folder));
        var again = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType), m => m.State == OutboxState.Pending);
        Assert.Equal(moved + Grace, again.AvailableAt);

        // A tick before its time it is not delivered; at its time it removes the pin and stages no further look.
        Time.SetUtcNow(moved + Grace - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Assert.Contains(OldPin, _public.NamesIn(world.A.Id, folder));

        Time.SetUtcNow(moved + Grace);
        await DrainAsync([Processor(worker)]);
        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
        Assert.All(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType), m => Assert.Equal(OutboxState.Succeeded, m.State));
    }

    // A deleted photo's files - left by a removal that failed - are swept by its id and hash, once each has had the grace; one
    // written later (a making that got there after the delete) waits for its own.
    [Fact]
    public async Task A_deleted_photos_leftovers_are_swept_by_its_id_and_hash()
    {
        var world = await _harness.SeedAsync("msw-gone");
        var id = new MediaAssetId(Guid.NewGuid());
        var hash = MediaAssetRows.Hash("gone tart");
        var folder = MediaDerivatives.Folder(world.A.Id, id, hash);
        _public.Put(world.A.Id, folder, "w320.jpg", Start - TimeSpan.FromDays(30));
        _public.Put(world.A.Id, folder, "w640.jpg", Start - TimeSpan.FromDays(1));
        await StageAsync(world.A.Id, id, hash, Start);

        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal(["w640.jpg"], _public.NamesIn(world.A.Id, folder));
        var again = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType), m => m.State == OutboxState.Pending);
        Assert.Equal(Start - TimeSpan.FromDays(1) + Grace, again.AvailableAt);
    }

    // A refused photo owes readers nothing: whatever was left for it goes once it has had the grace.
    [Fact]
    public async Task A_refused_photos_files_are_swept()
    {
        var world = await _harness.SeedAsync("msw-refused");
        var row = MediaAssetRows.NewIn(world.A.Id, MediaStatus.Rejected);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        var folder = MediaDerivatives.Folder(world.A.Id, row.Id, row.ContentHash);
        _public.Put(world.A.Id, folder, "w320.jpg", Start - Grace);
        await StageAsync(world.A.Id, row.Id, row.ContentHash, Start);

        await DrainAsync([Processor(AddWorker())]);

        Assert.Empty(_public.NamesIn(world.A.Id, folder));
    }

    // A photo not ready yet owes no files and has nothing listed or swept.
    [Theory]
    [InlineData(MediaStatus.Staged)]
    [InlineData(MediaStatus.Accepted)]
    public async Task A_photo_not_ready_is_left_alone(MediaStatus status)
    {
        var world = await _harness.SeedAsync("msw-not-ready");
        var row = MediaAssetRows.NewIn(world.A.Id, status);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(row));
        await StageAsync(world.A.Id, row.Id, row.ContentHash, Start);

        await DrainAsync([Processor(AddWorker())]);

        Assert.Equal((0, 0), (_public.Lists, _public.Removals));
    }

    // Two deliveries at once - a lease that ran out under a slow one - both decide, both remove, and each file is gone once:
    // removing a file already gone is no failure.
    [Fact]
    public async Task Two_deliveries_of_one_sweep_at_once_remove_each_file_once()
    {
        var world = await _harness.SeedAsync("msw-twice");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var plan = await PlanAsync(world.A.Id, photo);
        var hash = (await RowAsync(world.A.Id, photo)).ContentHash;
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _public.AfterListKept = async token =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                both.TrySetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        };
        var worker = AddWorker();

        await Task.WhenAll(DeliverAsync(worker, photo, hash, world.A.Id), DeliverAsync(worker, photo, hash, world.A.Id));

        Assert.Equal(plan.Order(StringComparer.Ordinal), _public.NamesIn(world.A.Id, folder));
    }

    // Delivered again, a sweep finds nothing left to remove and removes nothing more.
    [Fact]
    public async Task A_sweep_delivered_again_removes_nothing_more()
    {
        var world = await _harness.SeedAsync("msw-again");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var hash = (await RowAsync(world.A.Id, photo)).ContentHash;
        var worker = AddWorker();
        await DeliverAsync(worker, photo, hash, world.A.Id);
        var (removals, names) = (_public.Removals, _public.NamesIn(world.A.Id, folder));

        await DeliverAsync(worker, photo, hash, world.A.Id);

        Assert.Equal(removals, _public.Removals);
        Assert.Equal(names, _public.NamesIn(world.A.Id, folder));
    }

    // The store away for a while: the sweep is retried and finishes.
    [Fact]
    public async Task A_store_that_cannot_be_reached_is_retried()
    {
        var world = await _harness.SeedAsync("msw-retry");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var worker = AddWorker();
        await StageAsync(world.A.Id, photo, Start);
        _public.FailLists = 1;
        _public.FailRemoves = 1;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        var sweep = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 3), (sweep.State, sweep.Attempts));
        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
    }

    // The store never back: poisoned at the last attempt, for an operator; nothing was removed, and the photo is as it was.
    [Fact]
    public async Task A_store_that_never_comes_back_poisons_the_sweep_and_removes_nothing()
    {
        var world = await _harness.SeedAsync("msw-poison");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var before = (await RowAsync(world.A.Id, photo)).Version;
        var worker = AddWorker(maxAttempts: 2);
        await StageAsync(world.A.Id, photo, Start);
        _public.FailLists = int.MaxValue;

        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        var sweep = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal((OutboxState.Poisoned, 2, nameof(MediaStorageUnavailableException)), (sweep.State, sweep.Attempts, sweep.LastError));
        Assert.Contains(OldPin, _public.NamesIn(world.A.Id, folder));
        Assert.Equal(before, (await RowAsync(world.A.Id, photo)).Version);
    }

    // A Worker that claimed and started the sweep and died: once the lease runs out another delivers it, once.
    [Fact]
    public async Task A_Worker_that_dies_mid_sweep_leaves_it_for_another_which_finishes_it()
    {
        var world = await _harness.SeedAsync("msw-crash");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var dead = AddWorker();
        await StageAsync(world.A.Id, photo, Start);
        var store = dead.GetRequiredService<IOutboxStore>();
        var claimed = Assert.Single(await store.ClaimAsync([MediaSweepDueMessage.OutboxType], 16, CancellationToken.None));
        Assert.NotNull(await store.StartAsync(claimed, CancellationToken.None));

        Time.Advance(Lease);
        await DrainAsync([Processor(AddWorker())]);

        var sweep = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal((OutboxState.Succeeded, 2), (sweep.State, sweep.Attempts));
        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
    }

    // The Worker stopping mid-sweep hands it back with its attempt charged and nothing removed; the next finishes it.
    [Fact]
    public async Task A_Worker_stopped_mid_sweep_hands_it_back_and_the_next_finishes_it()
    {
        var world = await _harness.SeedAsync("msw-stop");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var stopping = AddWorker();
        await StageAsync(world.A.Id, photo, Start);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _public.AfterListKept = async token =>
        {
            _public.AfterListKept = null;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        using var stop = new CancellationTokenSource();

        var run = Processor(stopping).RunOnceAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        Assert.Equal(1, await run.WaitAsync(TimeSpan.FromSeconds(30)));

        var handedBack = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal((OutboxState.Pending, 1, (Guid?)null), (handedBack.State, handedBack.Attempts, handedBack.LeaseToken));
        Assert.Contains(OldPin, _public.NamesIn(world.A.Id, folder));

        Time.Advance(TimeSpan.FromMinutes(1));
        await DrainAsync([Processor(AddWorker())]);
        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
    }

    // A making that keeps a file while the sweep looks - one the listing never saw, or one too young - keeps it.
    [Fact]
    public async Task A_file_a_making_keeps_while_the_sweep_looks_is_kept()
    {
        var world = await _harness.SeedAsync("msw-making");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        _public.Put(world.A.Id, folder, "pin-1-1.jpg", Start - TimeSpan.FromHours(1));
        _public.Clock = () => Start;
        _public.AfterListKept = _ =>
        {
            _public.AfterListKept = null;
            _public.Put(world.A.Id, folder, "pin-2-2.jpg", Start);
            return Task.CompletedTask;
        };

        await StageAsync(world.A.Id, photo, Start);
        await DrainAsync([Processor(AddWorker())]);

        var names = _public.NamesIn(world.A.Id, folder);
        Assert.Contains("pin-1-1.jpg", names);
        Assert.Contains("pin-2-2.jpg", names);
        Assert.DoesNotContain(OldPin, names);
    }

    // The point moved back to the old pin's place while the sweep looked: the sweep, deciding from the row it read, removes
    // that pin - and reading the row again after, finds its plan names it once more, so the making is staged to make it again.
    [Fact]
    public async Task A_point_moved_back_while_the_sweep_looks_has_its_pin_made_again()
    {
        var world = await _harness.SeedAsync("msw-back");
        var (photo, folder) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        _public.AfterListKept = async _ =>
        {
            _public.AfterListKept = null;
            await _harness.ChangeAsync(world.A.Id, db =>
            {
                var row = db.Set<MediaAsset>().Single(m => m.Id == photo);
                row.Edit(row.AltText, row.Caption, row.Credit, OldFocal, OldFocal, Start);
            });
        };

        await StageAsync(world.A.Id, photo, Start);
        await DrainAsync([Processor(AddWorker())]);

        Assert.DoesNotContain(OldPin, _public.NamesIn(world.A.Id, folder));
        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal(OutboxState.Pending, making.State);
    }

    // What no retry can mend is poisoned at once, nothing listed: no site, no hash, and a hash that is not this photo's bytes.
    [Fact]
    public async Task A_sweep_that_names_nothing_this_server_made_is_a_permanent_failure()
    {
        var world = await _harness.SeedAsync("msw-permanent");
        var (photo, _) = await ReadyWithOldPinAsync(world.A.Id, movedAt: Start - Grace);
        var worker = AddWorker();
        var hash = Convert.ToHexStringLower(MediaAssetRows.Hash("lemon tart"));

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            MediaScanWorkerTests.DeliverAsync(worker, new MediaSweepDueMessage(photo.Value, hash), site: null));
        foreach (var bad in new[] { string.Empty, hash.ToUpperInvariant(), hash[..62], hash + "00" })
        {
            await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
                MediaScanWorkerTests.DeliverAsync(worker, new MediaSweepDueMessage(photo.Value, bad), world.A.Id));
        }

        Assert.Equal(0, _public.Lists);
        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => MediaScanWorkerTests.DeliverAsync(
            worker,
            new MediaSweepDueMessage(photo.Value, Convert.ToHexStringLower(MediaAssetRows.Hash("another tart"))),
            world.A.Id));
        Assert.Equal((0, 0), (_public.Lists, _public.Removals));
    }

    // Unset, the Worker's own configuration is the dry run, and binding nothing is too.
    [Fact]
    public void The_Worker_ships_in_dry_run()
    {
        Assert.False(new MediaSweepOptions().Remove);
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var path = Path.Combine(DomainSource.Project.Parent!.FullName, "PantryPress.Worker", file);
            Assert.True(File.Exists(path), path);
            var shipped = new ConfigurationBuilder().AddJsonFile(path).Build();
            Assert.False(shipped.GetSection(MediaSweepOptions.Section).Get<MediaSweepOptions>()?.Remove ?? false, file);
        }
    }

    private const short OldFocal = 100;

    private static readonly string OldPin = $"pin-{OldFocal}-{OldFocal}.jpg";

    /// <summary>
    /// A ready photo whose focal point moved from (100, 100) to its own at <paramref name="movedAt"/>, with every file its plan
    /// names and the old pin, all kept long ago.
    /// </summary>
    private async Task<(MediaAssetId Photo, string Folder)> ReadyWithOldPinAsync(SiteId site, DateTimeOffset? movedAt)
    {
        var row = MediaAssetRows.NewReady(site);
        MediaAssetRows.Plant(row, nameof(MediaAsset.FocalMovedAt), movedAt);
        await _harness.ChangeAsync(site, db => db.Add(row));
        var folder = MediaDerivatives.Folder(site, row.Id, row.ContentHash);
        var old = Start - TimeSpan.FromDays(60);
        foreach (var variant in MediaDerivatives.Plan(row.Width!.Value, row.Height!.Value, row.FocalX, row.FocalY))
        {
            _public.Put(site, folder, variant.Name, old);
        }

        _public.Put(site, folder, OldPin, old);
        return (row.Id, folder);
    }

    private async Task<IReadOnlyList<string>> PlanAsync(SiteId site, MediaAssetId photo)
    {
        var row = await RowAsync(site, photo);
        return [.. MediaDerivatives.Plan(row.Width!.Value, row.Height!.Value, row.FocalX, row.FocalY).Select(v => v.Name)];
    }

    private async Task StageAsync(SiteId site, MediaAssetId photo, DateTimeOffset availableAt) =>
        await StageAsync(site, photo, (await RowAsync(site, photo)).ContentHash, availableAt);

    /// <summary>Stages a sweep as a move or a delete would have, held until <paramref name="availableAt"/>.</summary>
    private async Task StageAsync(SiteId site, MediaAssetId photo, byte[] hash, DateTimeOffset availableAt)
    {
        await using var scope = _harness.In(site);
        scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(
            new MediaSweepDueMessage(photo.Value, Convert.ToHexStringLower(hash)),
            SiteScope.Current,
            availableAt);
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().SaveChangesAsync();
    }

    // A Worker of its own over the shared database, composed as Program composes the sweep, removing unless told otherwise.
    private ServiceProvider AddWorker(int maxAttempts = MaxAttempts, bool? remove = true, Action<IServiceCollection>? extra = null)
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
        var sweep = new Dictionary<string, string?>();
        if (remove is { } removing)
        {
            sweep["Remove"] = removing ? "true" : "false";
        }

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
        services.AddMediaSweep(new ConfigurationBuilder().AddInMemoryCollection(sweep).Build());
        services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public));
        services.AddOutboxDispatcher(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        extra?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _workers.Add(provider);
        return provider;
    }

    private static Task DeliverAsync(ServiceProvider worker, MediaAssetId photo, byte[] hash, SiteId site) =>
        MediaScanWorkerTests.DeliverAsync(worker, new MediaSweepDueMessage(photo.Value, Convert.ToHexStringLower(hash)), site);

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
}
