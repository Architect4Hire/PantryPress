using System.Text.Json;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PantryPress.Domain.Managers.Idempotency;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Sites;
using PantryPress.Tests.Recipes;
using PantryPress.MigrationService;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;
using PantryPress.Worker.Outbox;

namespace PantryPress.Tests.Posts;

// PP5.16 (Template G): a scheduled publish through the Worker's own composition - the narrow registrations Program makes,
// built with every registration checked - and its outbox processor, over the migrated database with the real account check.
// The message is not claimed before its time; once due it publishes the post once, however many Workers compete, after a
// Worker dies mid-delivery, and after a failure that is retried; a failure that never clears is poisoned with the post left
// set for its time; and a message staged under another site never reaches this site's post.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostScheduleWorkerTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int MaxAttempts = 3;
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly List<ServiceProvider> _workers = [];
    private readonly FailingPostSave _failing = new();

    // Each schedule's message, recorded when it is staged: a delivered message's payload is cleared, so it is found by id.
    private readonly Dictionary<PostId, Guid> _messages = [];
    private TwoSiteHarness _harness = null!;
    private string _connectionString = string.Empty;

    private FakeTimeProvider Time { get; } = new(Start);

    public async Task InitializeAsync()
    {
        _connectionString = await database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName)
            ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(new FixedClock(Start));
        });

        // Tests in this collection run one at a time; schedules other tests left pending are not this class's to deliver.
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .Where(m => m.Type == PostScheduleDueMessage.OutboxType && m.State == OutboxState.Pending)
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
    public async Task The_message_waits_for_its_time_and_then_publishes_the_post_once()
    {
        var world = await SeedAsync("psw-due");
        var post = await ScheduleAsync(world.A);
        var worker = AddWorker();

        Assert.Equal(0, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Time.Advance(December1 - Start - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await Processor(worker).RunOnceAsync(CancellationToken.None));
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post)).Status);

        Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));

        var row = await RowAsync(world.A, post);
        Assert.Equal((PostStatus.Publishing, (DateTimeOffset?)null), (row.Status, row.ScheduledAt));
        Assert.Single(await PublishedRevisionsAsync(world.A, post));
        var message = Assert.Single(await DueMessagesAsync(post));
        Assert.Equal((OutboxState.Succeeded, 1), (message.State, message.Attempts));
    }

    [Fact]
    public async Task Competing_Workers_publish_the_post_once()
    {
        var world = await SeedAsync("psw-compete");
        var posts = new List<PostId>();
        for (var i = 0; i < 6; i++)
        {
            posts.Add(await ScheduleAsync(world.A, $"compete-{i}"));
        }

        Time.Advance(December1 - Start);
        await DrainAsync([Processor(AddWorker()), Processor(AddWorker()), Processor(AddWorker())]);

        foreach (var post in posts)
        {
            Assert.Single(await PublishedRevisionsAsync(world.A, post));
            Assert.Single(await BuildMessagesAsync(post));
            Assert.Equal(OutboxState.Succeeded, Assert.Single(await DueMessagesAsync(post)).State);
        }
    }

    // A Worker that claimed and started the message and died: once the lease runs out another delivers it, once.
    [Fact]
    public async Task A_Worker_that_dies_mid_delivery_leaves_it_for_another_which_publishes_once()
    {
        var world = await SeedAsync("psw-crash");
        var post = await ScheduleAsync(world.A);
        var dead = AddWorker();
        Time.Advance(December1 - Start);
        var store = dead.GetRequiredService<IOutboxStore>();
        var claimed = Assert.Single(await store.ClaimAsync([PostScheduleDueMessage.OutboxType], 16, CancellationToken.None));
        Assert.NotNull(await store.StartAsync(claimed, CancellationToken.None));

        Time.Advance(Lease);
        await DrainAsync([Processor(AddWorker())]);

        Assert.Single(await PublishedRevisionsAsync(world.A, post));
        var message = Assert.Single(await DueMessagesAsync(post));
        Assert.Equal((OutboxState.Succeeded, 2), (message.State, message.Attempts));
    }

    // The post's own commit fails once: the outbox retries after its backoff, and the retry publishes it, once.
    [Fact]
    public async Task A_failure_is_retried_and_the_retry_publishes_once()
    {
        var world = await SeedAsync("psw-retry");
        var post = await ScheduleAsync(world.A);
        var worker = AddWorker();
        Time.Advance(December1 - Start);

        _failing.Remaining = 1;
        Assert.Equal(1, await Processor(worker).RunOnceAsync(CancellationToken.None));
        var waiting = Assert.Single(await DueMessagesAsync(post));
        Assert.Equal((OutboxState.Pending, 1), (waiting.State, waiting.Attempts));
        Assert.NotNull(waiting.LastError);
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post)).Status);

        Time.Advance(TimeSpan.FromMinutes(2));
        await DrainAsync([Processor(worker)]);

        Assert.Single(await PublishedRevisionsAsync(world.A, post));
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await DueMessagesAsync(post)).State);
    }

    // A failure that never clears is poisoned at its last attempt, kept for an operator, and the post stays set for its time.
    [Fact]
    public async Task A_failure_that_never_clears_is_poisoned_and_the_post_stays_set()
    {
        var world = await SeedAsync("psw-poison");
        var post = await ScheduleAsync(world.A);
        var worker = AddWorker();
        Time.Advance(December1 - Start);

        _failing.Remaining = int.MaxValue;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            await Processor(worker).RunOnceAsync(CancellationToken.None);
            Time.Advance(TimeSpan.FromMinutes(2));
        }

        _failing.Remaining = 0;
        var message = Assert.Single(await DueMessagesAsync(post));
        Assert.Equal((OutboxState.Poisoned, MaxAttempts), (message.State, message.Attempts));
        Assert.NotNull(message.Payload);
        var row = await RowAsync(world.A, post);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1), (row.Status, row.ScheduledAt));
        Assert.Empty(await PublishedRevisionsAsync(world.A, post));
    }

    // A message staged under B naming A's post - the same id, the same time, A's owner - enters B and finds no such post.
    [Fact]
    public async Task A_message_staged_under_another_site_never_reaches_this_sites_post()
    {
        var world = await SeedAsync("psw-other");
        var post = await ScheduleAsync(world.A);
        var before = await RowAsync(world.A, post);
        Time.Advance(December1 - Start);
        var worker = AddWorker();

        // Delivered as the processor delivers it - read from its payload, entering the site it was staged under - so the
        // handler works on B and reads A's post through B's filter, as no post at all.
        var registration = worker.GetServices<OutboxHandlerRegistration>().Single(r => r.Type == PostScheduleDueMessage.OutboxType);
        await using (var scope = worker.CreateAsyncScope())
        {
            await registration.InvokeAsync(
                scope.ServiceProvider,
                JsonSerializer.Serialize(new PostScheduleDueMessage(post.Value, December1, world.A.Owner.Value), OutboxRules.Json),
                new OutboxDelivery(Guid.NewGuid(), world.B.Id, 1),
                CancellationToken.None);
        }
        var after = await RowAsync(world.A, post);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(PostStatus.Scheduled, after.Status);
        Assert.Empty(await PublishedRevisionsAsync(world.A, post));
    }

    // The positive control for the test above: B's own twin, set for the same instant by B's owner, is published by B's
    // message, and A's post with the same id is left exactly as it was. The build's message is filed under B alone.
    [Fact]
    public async Task A_sites_message_publishes_its_own_twin_and_never_the_other_sites()
    {
        var world = await SeedAsync("psw-twins");
        _confirmed.Add(world.B.Owner);
        await ConfirmAsync(world.B.Owner);
        var id = new PostId(Guid.NewGuid());
        await ScheduleAsync(world.A, "twin", id);
        await ScheduleAsync(world.B, "twin", id);
        var before = await RowAsync(world.A, id);
        Time.Advance(December1 - Start);
        var worker = AddWorker();

        var registration = worker.GetServices<OutboxHandlerRegistration>().Single(r => r.Type == PostScheduleDueMessage.OutboxType);
        await using (var scope = worker.CreateAsyncScope())
        {
            await registration.InvokeAsync(
                scope.ServiceProvider,
                JsonSerializer.Serialize(new PostScheduleDueMessage(id.Value, December1, world.B.Owner.Value), OutboxRules.Json),
                new OutboxDelivery(Guid.NewGuid(), world.B.Id, 1),
                CancellationToken.None);
        }

        Assert.Equal(PostStatus.Publishing, (await RowAsync(world.B, id)).Status);
        Assert.Single(await PublishedRevisionsAsync(world.B, id));
        var after = await RowAsync(world.A, id);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(PostStatus.Scheduled, after.Status);
        Assert.Empty(await PublishedRevisionsAsync(world.A, id));
        Assert.Equal([world.B.Id.Value], (await BuildMessagesAsync(id)).Select(m => m.SiteId));
    }

    // PP6.1a: a photo is judged on the site the delivery entered (tenancy.md rule 10). Both sites hold the same photo id, ready
    // on B and refused on A, and both sites' posts name it: B's is published and A's is missed, whichever comes first.
    [Fact]
    public async Task A_photo_is_judged_on_the_site_the_delivery_entered()
    {
        var world = await SeedAsync("psw-photo");
        _confirmed.Add(world.B.Owner);
        await ConfirmAsync(world.B.Owner);
        var photo = new MediaAssetId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(MediaAssetRows.NewIn(world.A.Id, MediaStatus.Rejected, photo)));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(MediaAssetRows.NewReady(world.B.Id, photo)));
        var id = new PostId(Guid.NewGuid());
        await ScheduleAsync(world.A, "photo", id);
        await ScheduleAsync(world.B, "photo", id);
        var body = new BlockDocument([new ImageBlock(new BlockImage(photo.Value, "A lemon tart"))]);
        foreach (var site in new[] { world.A, world.B })
        {
            await _harness.ChangeAsync(site.Id, db => db.Set<Post>().Single(p => p.Id == id).SetBody(body));
        }

        Time.Advance(December1 - Start);
        var worker = AddWorker();
        var registration = worker.GetServices<OutboxHandlerRegistration>().Single(r => r.Type == PostScheduleDueMessage.OutboxType);
        foreach (var site in new[] { world.A, world.B })
        {
            await using var scope = worker.CreateAsyncScope();
            await registration.InvokeAsync(
                scope.ServiceProvider,
                JsonSerializer.Serialize(new PostScheduleDueMessage(id.Value, December1, site.Owner.Value), OutboxRules.Json),
                new OutboxDelivery(Guid.NewGuid(), site.Id, 1),
                CancellationToken.None);
        }

        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, id)).Status);
        Assert.Empty(await PublishedRevisionsAsync(world.A, id));
        Assert.Equal(PostStatus.Publishing, (await RowAsync(world.B, id)).Status);
        Assert.Single(await PublishedRevisionsAsync(world.B, id));
    }

    // Missed and stale schedules complete at their first attempt with no error: nothing a retry would see differs.
    [Fact]
    public async Task A_missed_or_stale_schedule_completes_once_and_is_never_retried()
    {
        var world = await SeedAsync("psw-no-retry");
        var blocked = await ScheduleAsync(world.A, "blocked");
        var cancelled = await ScheduleAsync(world.A, "cancelled");
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Post>().Single(p => p.Id == blocked).Title = "Lemon tart [[name]]");
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            var row = db.Set<Post>().Single(p => p.Id == cancelled);
            row.Status = PostStatus.Draft;
            row.ScheduledAt = null;
        });
        Time.Advance(December1 - Start);

        await DrainAsync([Processor(AddWorker())]);

        foreach (var post in new[] { blocked, cancelled })
        {
            var message = Assert.Single(await DueMessagesAsync(post));
            Assert.Equal((OutboxState.Succeeded, 1, (string?)null), (message.State, message.Attempts, message.LastError));
            Assert.Empty(await PublishedRevisionsAsync(world.A, post));
        }

        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, blocked)).Status);
    }

    // A schedule's message always carries its site; one without is a permanent failure, never a retry, and reads nothing.
    [Fact]
    public async Task A_schedule_delivered_with_no_site_fails_permanently_and_publishes_nothing()
    {
        var world = await SeedAsync("psw-no-site");
        var post = await ScheduleAsync(world.A);
        var worker = AddWorker();
        var registration = worker.GetServices<OutboxHandlerRegistration>().Single(r => r.Type == PostScheduleDueMessage.OutboxType);

        await using (var scope = worker.CreateAsyncScope())
        {
            await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => registration.InvokeAsync(
                scope.ServiceProvider,
                JsonSerializer.Serialize(new PostScheduleDueMessage(post.Value, December1, world.A.Owner.Value), OutboxRules.Json),
                new OutboxDelivery(Guid.NewGuid(), null, 1),
                CancellationToken.None));
        }

        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post)).Status);
    }

    // The Worker stopping mid-publish - at the recipes' freeze, the post not yet committed - hands the message back with its
    // attempt charged and the post still set; the next Worker publishes it once.
    [Fact]
    public async Task A_Worker_stopped_mid_publish_hands_the_schedule_back_and_the_next_publishes_once()
    {
        var world = await SeedAsync("psw-stop");
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db => rows = PantryPress.Tests.Recipes.RecipeRows.Add(db));
        var post = await ScheduleAsync(world.A, "with-a-card", body: new BlockDocument(
        [
            new ParagraphBlock([new TextRun("Here it is.", null, false, false)]),
            new RecipeCardBlock(rows.Recipe.Id.Value),
        ]));
        Time.Advance(December1 - Start);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = AddWorker(services => services.AddScoped<IRecipeRevisionsFacade>(provider => new StoppingRecipeRevisions(
            ActivatorUtilities.CreateInstance<Domain.Modules.Recipes.Facades.RecipeRevisionsFacade>(provider),
            entered)));
        using var stop = new CancellationTokenSource();

        var run = Processor(stopping).RunOnceAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        Assert.Equal(1, await run.WaitAsync(TimeSpan.FromSeconds(30)));

        var handedBack = Assert.Single(await DueMessagesAsync(post));
        Assert.Equal((OutboxState.Pending, 1, (Guid?)null), (handedBack.State, handedBack.Attempts, handedBack.LeaseToken));
        var row = await RowAsync(world.A, post);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1), (row.Status, row.ScheduledAt));
        Assert.Empty(await PublishedRevisionsAsync(world.A, post));

        await DrainAsync([Processor(AddWorker())]);

        Assert.Single(await PublishedRevisionsAsync(world.A, post));
        Assert.Single(await BuildMessagesAsync(post));
        Assert.Equal(OutboxState.Succeeded, Assert.Single(await DueMessagesAsync(post)).State);
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        await ConfirmAsync(world.A.Owner);
        return world;
    }

    // Set for 1 December 07:00 in Chicago through the route's facade, as a blogger sets it.
    private async Task<PostId> ScheduleAsync(SeededSite site, string slug = "lemon-tart", PostId? id = null, BlockDocument? body = null)
    {
        var post = PostRows.NewPost(id, slug);
        if (body is not null)
        {
            post.SetBody(body);
        }

        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        var version = (await RowAsync(site, post.Id)).Version;
        await using var scope = _harness.In(site.Id);
        var set = await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>().ScheduleAsync(
            site.Owner,
            site.Slug,
            new SchedulePostRequest(post.Id, PostVersion.Write(version), "2026-12-01", "07:00"),
            default);
        Assert.True(set.IsSuccess, set.Error?.Code);
        Assert.Equal(December1, set.Value.ScheduledAt);
        _messages[post.Id] = Assert.Single(
            await MessagesAsync(post.Id, PostScheduleDueMessage.OutboxType),
            m => m.SiteId == site.Id.Value).Id;
        return post.Id;
    }

    // A Worker of its own over the shared database, composed as Program composes it: the narrow registrations, the fake
    // clock, and every registration checked when it is built.
    private ServiceProvider AddWorker(Action<IServiceCollection>? extra = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Lease"] = Lease.ToString(),
            ["MaxAttempts"] = MaxAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["RetryBase"] = "00:00:05",
            ["RetryCap"] = "00:01:00",
            ["BatchSize"] = "16",
            ["MaxParallelism"] = "4",
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddAccountsIdentitySchema();
        services.AddPantryPressDbContext((_, options) => options
            .UseSqlServer(_connectionString, sql =>
            {
                MigrationServiceExtensions.UseMigrationsAssembly(sql);
                sql.EnableRetryOnFailure();
            })
            .AddInterceptors(_failing));
        services.AddSingleton<TimeProvider>(Time);
        services.AddApplicationClock();
        services.AddIdempotency(new ConfigurationBuilder().Build());
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());

        // As Program registers the Worker's share of Posts.
        services.AddRecipePublishing();
        services.AddMediaReferences();
        services.AddAccountPublishingEligibility();
        services.AddSiteMembership();
        services.AddPostsWorker();
        services.AddOutboxDispatcher(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        extra?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _workers.Add(provider);
        return provider;
    }

    private static OutboxProcessor Processor(ServiceProvider worker) => worker.GetRequiredService<OutboxProcessor>();

    private static Task DrainAsync(IEnumerable<OutboxProcessor> workers) =>
        Task.WhenAll(workers.Select(worker => Task.Run(async () =>
        {
            while (await worker.RunOnceAsync(CancellationToken.None) > 0)
            {
            }
        })));

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<List<PostRevision>> PublishedRevisionsAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == post && r.Kind == PostRevisionKind.Published).ToListAsync();
    }

    private async Task<List<OutboxMessage>> DueMessagesAsync(PostId post)
    {
        var id = _messages[post];
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Id == id)
            .ToListAsync();
    }

    private Task<List<OutboxMessage>> BuildMessagesAsync(PostId post) => MessagesAsync(post, PostPublishedMessage.OutboxType);

    private async Task<List<OutboxMessage>> MessagesAsync(PostId post, string type)
    {
        await using var scope = _harness.Scope();
        var id = post.Value.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type == type)
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))];
    }

    // An account row for a seeded account, its address confirmed, for the Worker's real check (ACCT-001).
    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"schedule-{account.Value:N}@example.com";
        await _harness.ChangeAsync(db => db.Add(new ApplicationUser
        {
            Id = account.Value,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString(),
        }));
    }

    // The recipe freeze, held until the Worker stops: a delivery cut short after the publish's first look and before its commit.
    private sealed class StoppingRecipeRevisions(IRecipeRevisionsFacade inner, TaskCompletionSource entered) : IRecipeRevisionsFacade
    {
        public Task<Result<RecipeRevisionCreated>> CreateRevisionAsync(CreateRecipeRevisionRequest request, CancellationToken cancellationToken) =>
            inner.CreateRevisionAsync(request, cancellationToken);

        public async Task<IReadOnlyList<RecipePublishedForPost>> PublishForPostAsync(
            IReadOnlyList<RecipeId> recipes,
            CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return await inner.PublishForPostAsync(recipes, cancellationToken);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    // Fails the post's own commit - the one that writes a published revision - while Remaining is above zero.
    private sealed class FailingPostSave : SaveChangesInterceptor
    {
        private int _remaining;

        public int Remaining
        {
            get => Volatile.Read(ref _remaining);
            set => Volatile.Write(ref _remaining, value);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<PostRevision>().Any(e => e.State == EntityState.Added)
                && Interlocked.Decrement(ref _remaining) >= 0)
            {
                throw new DbUpdateException("The save failed (test).");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
