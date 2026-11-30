using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.16 (POST-005; Template G): setting a post for later and cancelling it, through the facade against the migrated
// database, and its time come, through the facade the Worker's handler calls. A schedule is read in the site's own zone,
// sets the post Scheduled, and stages one message the outbox holds until that instant; the same time again changes nothing;
// a move stages another and leaves the first to find nothing; a cancel is idempotent. When the time comes the post is
// published as a publish now would publish it, from its working copy as it then stands, and a schedule cancelled, moved,
// overtaken, or delivered twice does nothing; one whose scheduler is gone, unconfirmed, or whose post something blocks is
// missed, and the post stays set for its passed time. The Worker's own delivery is PostScheduleWorkerTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostScheduleFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    // 07:00 in Chicago on 1 December 2026 (CST, UTC-6).
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;

    // The Worker's share of Posts too, as AddPostsWorker gives it, for the publish a schedule's time come makes.
    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(_clock);
            services.AddPostsWorker();
        });

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Scheduling_a_draft_sets_it_for_later_in_the_sites_zone_and_holds_one_message_until_then()
    {
        var world = await SeedAsync("psf-first");
        var post = await DraftAsync(world.A);

        var set = Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        Assert.True(set.Changed);
        Assert.Equal(
            (December1, "America/Chicago", "2026-12-01", "07:00"),
            (set.ScheduledAt, set.TimeZone, set.LocalDate, set.LocalTime));
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1), (set.Current.Status, set.Current.ScheduledAt));
        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1, (DateTimeOffset?)null), (row.Status, row.ScheduledAt, row.FirstPublishedAt));
        Assert.Equal(PostVersion.Write(row.Version), set.Current.Version);

        var message = Assert.Single(await DueMessagesAsync(post.Id));
        Assert.Equal((world.A.Id.Value, December1), (message.SiteId, message.AvailableAt));
        var payload = JsonSerializer.Deserialize<PostScheduleDueMessage>(message.Payload!, OutboxRules.Json)!;
        Assert.Equal(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), payload);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
    }

    // The daylight saving defaults through the route's facade (PP0.5): a skipped time moves forward by the gap and is
    // answered as the time it moved to; a repeated one is its first occurrence.
    [Theory]
    [InlineData("2027-03-14", "02:30", "2027-03-14T08:30:00Z", "03:30")]
    [InlineData("2027-11-07", "01:30", "2027-11-07T06:30:00Z", "01:30")]
    public async Task A_daylight_saving_change_resolves_the_recorded_way(string date, string time, string utc, string local)
    {
        var world = await SeedAsync("psf-dst-" + date[5..7]);
        var post = await DraftAsync(world.A);

        var set = Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, date, time));

        var at = DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((at, date, local), (set.ScheduledAt, set.LocalDate, set.LocalTime));
        Assert.Equal(at, Assert.Single(await DueMessagesAsync(post.Id)).AvailableAt);
    }

    // The zone is the site's, whatever it is: never a fixed one, never the caller's.
    [Fact]
    public async Task The_zone_is_the_one_the_site_holds()
    {
        var world = await SeedAsync("psf-zone");
        await SetZoneAsync(world.A, "Asia/Kolkata");
        var post = await DraftAsync(world.A);

        var set = Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        Assert.Equal((new DateTimeOffset(2026, 12, 1, 1, 30, 0, TimeSpan.Zero), "Asia/Kolkata"), (set.ScheduledAt, set.TimeZone));
    }

    // The same time again changes nothing, whatever version it sent: no second message, the version where it was.
    [Fact]
    public async Task Setting_the_same_time_again_changes_nothing()
    {
        var world = await SeedAsync("psf-again");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        var before = await RowAsync(world.A, post.Id);

        var again = Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00", post.Version));

        Assert.False(again.Changed);
        Assert.Equal(before.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Single(await DueMessagesAsync(post.Id));
    }

    // A move stages a message for the new time; the first is left in the outbox, to find the post set for another time.
    [Fact]
    public async Task Moving_a_schedule_holds_a_message_for_the_new_time_and_leaves_the_first()
    {
        var world = await SeedAsync("psf-move");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        var moved = Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-02", "07:00"));

        Assert.True(moved.Changed);
        Assert.Equal(December1.AddDays(1), (await RowAsync(world.A, post.Id)).ScheduledAt);
        Assert.Equal([December1, December1.AddDays(1)], (await DueMessagesAsync(post.Id)).Select(m => m.AvailableAt));
    }

    // Every refusal leaves the post as it was and holds no message.
    [Fact]
    public async Task Every_refusal_sets_nothing()
    {
        var world = await SeedAsync("psf-refused");
        var post = await DraftAsync(world.A);
        var other = await DraftAsync(world.A, slug: "someone-elses");
        var deleted = await DraftAsync(world.A, p => p.DeletedAt = Start, "in-the-trash");
        var blocked = await DraftAsync(world.A, p => p.Title = "Lemon tart [[name]]", "blocked");
        var live = await DraftAsync(world.A, p =>
        {
            p.Status = PostStatus.Published;
            p.FirstPublishedAt = Start;
        }, "live");
        var stale = post.Version;
        await EditAsync(world.A, post.Id, p => p.Title = "Saved since");
        _confirmed.Add(world.A.Author);

        Assert.Equal(PostErrors.PostNotFound, (await ScheduleAsync(world.A, world.A.Author, other.Id, "2026-12-01", "07:00")).Error);
        Assert.Equal(PostErrors.PostDeleted, (await ScheduleAsync(world.A, world.A.Owner, deleted.Id, "2026-12-01", "07:00")).Error);
        Assert.Equal(PostErrors.PostAlreadyLive, (await ScheduleAsync(world.A, world.A.Owner, live.Id, "2026-12-01", "07:00")).Error);
        Assert.Equal(PostErrors.PostNotReady, (await ScheduleAsync(world.A, world.A.Owner, blocked.Id, "2026-12-01", "07:00")).Error);
        Assert.Equal(PostErrors.PostChanged, (await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00", stale)).Error);

        _confirmed.Answer(world.A.Editor, AccountErrors.EmailNotVerified);
        Assert.Equal(AccountErrors.EmailNotVerified, (await ScheduleAsync(world.A, world.A.Editor, post.Id, "2026-12-01", "07:00")).Error);

        foreach (var id in new[] { post.Id, other.Id, deleted.Id, blocked.Id, live.Id })
        {
            Assert.Empty(await DueMessagesAsync(id));
            Assert.Null((await RowAsync(world.A, id)).ScheduledAt);
        }
    }

    // The time must be after now (at time) and within two years (at date); the shapes are the validator's.
    [Theory]
    [InlineData(1, "2026-11-28", "02:59", "time")]
    [InlineData(2, "2026-11-28", "03:00", "time")]
    [InlineData(3, "2028-11-29", "07:00", "date")]
    [InlineData(4, "2026-12-1", "07:00", "date")]
    [InlineData(5, "2026-12-01", "7:00", "time")]
    [InlineData(6, "2026-12-01", "07:00:00", "time")]
    public async Task A_time_that_has_come_too_far_ahead_or_misshapen_is_refused_at_its_field(int n, string date, string time, string field)
    {
        var world = await SeedAsync("psf-when-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var post = await DraftAsync(world.A);

        var refused = await ScheduleAsync(world.A, world.A.Owner, post.Id, date, time);

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Equal([field], refused.Error.Fields.Keys);
        Assert.Empty(await DueMessagesAsync(post.Id));
    }

    // An Author schedules their own post, and the scheduler is who the message names.
    [Fact]
    public async Task An_author_schedules_their_own_post()
    {
        var world = await SeedAsync("psf-author");
        _confirmed.Add(world.A.Author);
        var post = await DraftAsync(world.A, p => p.AuthorAccountId = world.A.Author, "by-the-author");

        Succeeded(await ScheduleAsync(world.A, world.A.Author, post.Id, "2026-12-01", "07:00"));

        var payload = JsonSerializer.Deserialize<PostScheduleDueMessage>(Assert.Single(await DueMessagesAsync(post.Id)).Payload!, OutboxRules.Json)!;
        Assert.Equal(world.A.Author.Value, payload.AccountId);
    }

    [Fact]
    public async Task Cancelling_puts_a_draft_back_and_cancelling_again_changes_nothing()
    {
        var world = await SeedAsync("psf-cancel");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        var cancelled = Succeeded(await UnscheduleAsync(world.A, post.Id));
        var again = Succeeded(await UnscheduleAsync(world.A, post.Id, post.Version));

        Assert.True(cancelled.Changed);
        Assert.Equal((PostStatus.Draft, (DateTimeOffset?)null), (cancelled.Current.Status, cancelled.Current.ScheduledAt));
        Assert.False(again.Changed);
        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, post.Id)).Status);
    }

    // Published once and taken down, set to come back, and cancelled: taken down again, its first published date kept.
    [Fact]
    public async Task Cancelling_a_post_set_to_come_back_leaves_it_taken_down()
    {
        var world = await SeedAsync("psf-cancel-down");
        var post = await DraftAsync(world.A, p =>
        {
            p.Status = PostStatus.Unpublished;
            p.FirstPublishedAt = Start.AddDays(-30);
        });
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        var cancelled = Succeeded(await UnscheduleAsync(world.A, post.Id));

        Assert.Equal((PostStatus.Unpublished, (DateTimeOffset?)Start.AddDays(-30)), (cancelled.Current.Status, cancelled.Current.FirstPublishedAt));
    }

    [Fact]
    public async Task Cancelling_refuses_a_live_post_and_a_stale_version()
    {
        var world = await SeedAsync("psf-cancel-refused");
        var live = await DraftAsync(world.A, p =>
        {
            p.Status = PostStatus.Publishing;
            p.FirstPublishedAt = Start;
        }, "on-its-way");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        Assert.Equal(PostErrors.PostAlreadyLive, (await UnscheduleAsync(world.A, live.Id)).Error);
        Assert.Equal(PostErrors.PostChanged, (await UnscheduleAsync(world.A, post.Id, post.Version)).Error);
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // A commit that landed and lost its answer: the retry meets the post set for its time and says it set it.
    [Fact]
    public async Task A_retry_of_a_schedule_that_landed_says_it_set_the_post_and_holds_one_message()
    {
        var world = await SeedAsync("psf-landed");
        var post = await DraftAsync(world.A);
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(_clock);
        });

        await using var scope = retrying.In(world.A.Id);
        var set = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>().ScheduleAsync(
            world.A.Owner,
            world.A.Slug,
            new SchedulePostRequest(post.Id, PostVersion.Write(post.Version), "2026-12-01", "07:00"),
            default));

        Assert.True(fault.Attempts >= 2);
        Assert.True(set.Changed);
        Assert.Single(await DueMessagesAsync(post.Id));
    }

    // Its time come: published from the working copy as it then stands - an edit made after scheduling is what goes out -
    // with the build's message, and the post is no longer set for any time.
    [Fact]
    public async Task When_its_time_comes_the_post_is_published_as_it_then_stands()
    {
        var world = await SeedAsync("psf-due");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, edited since");
        _clock.Now = December1;

        var outcome = await DueAsync(world.A, Message(post, world.A.Owner));

        Assert.Equal(ScheduledPublishOutcome.Published, outcome);
        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Publishing, (DateTimeOffset?)null, (DateTimeOffset?)December1), (row.Status, row.ScheduledAt, row.FirstPublishedAt));
        var revision = Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Equal(PostRevisionKind.Published, revision.Kind);
        Assert.Equal("Lemon tart, edited since", PostSnapshotJson.ReadPublished(revision.SnapshotVersion, revision.Snapshot).Words.Title);
        Assert.Single(await MessagesAsync(post.Id, PostPublishedMessage.OutboxType));
    }

    // A second delivery of the same message does nothing: the publish moved the post off its time in the same commit.
    [Fact]
    public async Task A_second_delivery_does_nothing()
    {
        var world = await SeedAsync("psf-twice");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, Message(post, world.A.Owner)));
        Assert.Equal(ScheduledPublishOutcome.Stale, await DueAsync(world.A, Message(post, world.A.Owner)));

        Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Single(await MessagesAsync(post.Id, PostPublishedMessage.OutboxType));
    }

    // Cancelled, moved, or published now before its time: the message finds nothing to do when it comes due.
    [Theory]
    [InlineData("cancelled")]
    [InlineData("moved")]
    [InlineData("published-now")]
    public async Task A_schedule_cancelled_moved_or_overtaken_does_nothing(string what)
    {
        var world = await SeedAsync("psf-stale-" + what[..3]);
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        switch (what)
        {
            case "cancelled":
                Succeeded(await UnscheduleAsync(world.A, post.Id));
                break;
            case "moved":
                Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-02", "07:00"));
                break;
            default:
                await using (var scope = _harness.In(world.A.Id))
                {
                    Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
                        world.A.Owner,
                        world.A.Slug,
                        new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
                        default));
                }

                break;
        }

        var before = await RowAsync(world.A, post.Id);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.Stale, await DueAsync(world.A, Message(post, world.A.Owner)));
        Assert.Equal(before.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(what == "published-now" ? 1 : 0, (await RevisionsAsync(world.A, post.Id)).Count);
    }

    // Missed: nothing is published, nothing is retried, and the post stays set for its passed time.
    [Fact]
    public async Task A_schedule_whose_scheduler_is_gone_unconfirmed_or_whose_post_is_blocked_is_missed()
    {
        var world = await SeedAsync("psf-missed");
        _confirmed.Add(world.SuspendedOnA);
        _confirmed.Add(world.Stranger);
        _confirmed.Answer(world.A.Editor, AccountErrors.EmailNotVerified);
        var bySuspended = await ScheduledAsync(world.A, "by-suspended");
        var byStranger = await ScheduledAsync(world.A, "by-stranger");
        var byUnconfirmed = await ScheduledAsync(world.A, "by-unconfirmed");
        var blocked = await ScheduledAsync(world.A, "blocked-since");
        await EditAsync(world.A, blocked.Id, p => p.Title = "Lemon tart [[name]]");
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedSchedulerGone, await DueAsync(world.A, Message(bySuspended, world.SuspendedOnA)));
        Assert.Equal(ScheduledPublishOutcome.MissedSchedulerGone, await DueAsync(world.A, Message(byStranger, world.Stranger)));
        Assert.Equal(ScheduledPublishOutcome.MissedEmailNotVerified, await DueAsync(world.A, Message(byUnconfirmed, world.A.Editor)));
        Assert.Equal(ScheduledPublishOutcome.MissedNotReady, await DueAsync(world.A, Message(blocked, world.A.Owner)));

        foreach (var post in new[] { bySuspended, byStranger, byUnconfirmed, blocked })
        {
            var row = await RowAsync(world.A, post.Id);
            Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1), (row.Status, row.ScheduledAt));
            Assert.Empty(await RevisionsAsync(world.A, post.Id));
        }
    }

    // A message may wait months for its time, and the site may be deleted since (tenancy.md rule 10): a deleted site has no
    // members, so the schedule is missed, nothing is published, and no build is owed.
    [Fact]
    public async Task A_schedule_on_a_site_deleted_since_publishes_nothing()
    {
        var world = await SeedAsync("psf-site-gone");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        await SetStatusAsync(world.A, Domain.Modules.Sites.Contracts.SiteStatus.Deleted);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedSchedulerGone, await DueAsync(world.A, Message(post, world.A.Owner)));

        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id, PostPublishedMessage.OutboxType));
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // Asked in the wrong site, a message naming this site's post finds no post: stale, and the post is untouched.
    [Fact]
    public async Task A_message_delivered_in_the_other_site_finds_no_post()
    {
        var world = await SeedAsync("psf-wrong-site");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        var before = await RowAsync(world.A, post.Id);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.Stale, await DueAsync(world.B, Message(post, world.B.Owner)));

        Assert.Equal(before.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Empty(await MessagesAsync(post.Id, PostPublishedMessage.OutboxType));
    }

    // A cancel or a move that lands while the due publish is freezing the cards' recipes - after its first look, before its
    // lock - is caught under the lock: nothing is published.
    [Theory]
    [InlineData("cancelled")]
    [InlineData("moved")]
    public async Task A_cancel_or_move_landing_mid_publish_does_nothing(string what)
    {
        var world = await SeedAsync("psf-late-" + what[..3]);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        _clock.Now = December1;
        await using var hooked = await HookedAsync(() => EditAsync(world.A, post.Id, p =>
        {
            if (what == "cancelled")
            {
                p.Status = PostStatus.Draft;
                p.ScheduledAt = null;
            }
            else
            {
                p.ScheduledAt = December1.AddDays(1);
            }
        }));

        await using var scope = hooked.In(world.A.Id);
        var outcome = await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
            .PublishDueAsync(Message(post, world.A.Owner), default);

        Assert.Equal(ScheduledPublishOutcome.Stale, outcome);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id, PostPublishedMessage.OutboxType));
        Assert.Equal(what == "cancelled" ? PostStatus.Draft : PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // The cards' recipes are frozen when the time comes, as they then stand; one archived since is missed (RCP-009).
    [Fact]
    public async Task When_its_time_comes_the_cards_recipes_are_frozen_as_they_then_stand()
    {
        var world = await SeedAsync("psf-cards");
        var recipe = await RecipeAsync(world.A);
        var archived = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)), "with-a-card");
        var blocked = await DraftAsync(world.A, p => p.SetBody(CardBody(archived)), "with-an-archived-card");
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, blocked.Id, "2026-12-01", "07:00"));
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Domain.Modules.Recipes.Recipe>().Single(r => r.Id == recipe).Title = "Edited since");
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Domain.Modules.Recipes.Recipe>().Single(r => r.Id == archived).ArchivedAt = Start);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, Message(post, world.A.Owner)));
        Assert.Equal(ScheduledPublishOutcome.MissedNotReady, await DueAsync(world.A, Message(blocked, world.A.Owner)));

        var pinned = Assert.Single(PostSnapshotJson.ReadPublished(
            PostSnapshotJson.PublishedVersion,
            Assert.Single(await RevisionsAsync(world.A, post.Id)).Snapshot).Recipes);
        await using (var scope = _harness.In(world.A.Id))
        {
            var frozen = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>()
                .Set<Domain.Modules.Recipes.RecipeRevision>().AsNoTracking()
                .SingleAsync(r => r.Id == new Domain.Modules.Recipes.Contracts.RecipeRevisionId(pinned.RevisionId));
            Assert.Contains("Edited since", frozen.Snapshot, StringComparison.Ordinal);
        }

        Assert.Empty(await RevisionsAsync(world.A, blocked.Id));
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, blocked.Id)).Status);
    }

    // The contract's order: when a post has two things wrong, the earlier one is what the caller hears.
    [Theory]
    [InlineData("unconfirmed-and-live", "email-not-verified")]
    [InlineData("live-and-blocked", "post-already-live")]
    [InlineData("blocked-and-past", "post-not-ready")]
    [InlineData("past-and-stale", "validation-failed")]
    public async Task Refusals_come_in_the_contracts_order(string defects, string code)
    {
        var world = await SeedAsync("psf-order-" + defects[..4]);
        var caller = defects.StartsWith("unconfirmed", StringComparison.Ordinal) ? world.A.Editor : world.A.Owner;
        _confirmed.Answer(world.A.Editor, AccountErrors.EmailNotVerified);
        var post = await DraftAsync(world.A, p =>
        {
            if (defects.Contains("live", StringComparison.Ordinal))
            {
                p.Status = PostStatus.Published;
                p.FirstPublishedAt = Start;
            }

            if (defects.Contains("blocked", StringComparison.Ordinal))
            {
                p.Title = "Lemon tart [[name]]";
            }
        });
        var version = post.Version;
        if (defects.Contains("stale", StringComparison.Ordinal))
        {
            await EditAsync(world.A, post.Id, p => p.Excerpt = "Saved since.");
        }

        var date = defects.Contains("past", StringComparison.Ordinal) ? "2026-11-27" : "2026-12-01";
        var refused = await ScheduleAsync(world.A, caller, post.Id, date, "07:00", version);

        Assert.Equal(code, refused.Error!.Code);
        Assert.Empty(await DueMessagesAsync(post.Id));
    }

    // Who may cancel is decided as who may schedule (SITE-010): an Author their own, and anyone else's is not here.
    [Fact]
    public async Task An_author_cancels_their_own_schedule_and_no_one_elses()
    {
        var world = await SeedAsync("psf-cancel-who");
        _confirmed.Add(world.A.Author);
        var own = await DraftAsync(world.A, p => p.AuthorAccountId = world.A.Author, "own");
        var owners = await DraftAsync(world.A, slug: "owners");
        Succeeded(await ScheduleAsync(world.A, world.A.Author, own.Id, "2026-12-01", "07:00"));
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, owners.Id, "2026-12-01", "07:00"));

        Assert.Equal(PostErrors.PostNotFound, (await UnscheduleAsync(world.A, owners.Id, caller: world.A.Author)).Error);
        Assert.True(Succeeded(await UnscheduleAsync(world.A, own.Id, caller: world.A.Author)).Changed);
        Assert.Equal(PostErrors.PostNotFound, (await UnscheduleAsync(world.A, new PostId(Guid.NewGuid()), version: own.Version)).Error);
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, owners.Id)).Status);
    }

    // A post set for later is neither deleted nor taken down: each refusal says what to do, and the schedule stands.
    [Fact]
    public async Task A_scheduled_post_cannot_be_deleted_or_taken_down_and_stays_set()
    {
        var world = await SeedAsync("psf-keep-set");
        var post = await DraftAsync(world.A);
        Succeeded(await ScheduleAsync(world.A, world.A.Owner, post.Id, "2026-12-01", "07:00"));

        await using (var scope = _harness.In(world.A.Id))
        {
            var deleted = await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
                .DeleteAsync(world.A.Owner, world.A.Slug, post.Id, default);
            Assert.Equal(PostErrors.PostNotDraft, deleted.Error);
            Assert.Contains("cancel its scheduled time", deleted.Error!.Title, StringComparison.Ordinal);
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            var down = await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().UnpublishAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
                default);
            Assert.Equal(PostErrors.PostNotPublished, down.Error);
        }

        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1, (DateTimeOffset?)null), (row.Status, row.ScheduledAt, row.DeletedAt));
    }

    // A missed post can still be published now, or set again.
    [Fact]
    public async Task A_missed_post_can_be_published_now_or_set_again()
    {
        var world = await SeedAsync("psf-after-miss");
        var post = await ScheduledAsync(world.A, "missed");
        var again = await ScheduledAsync(world.A, "missed-again");
        _clock.Now = December1.AddHours(1);

        await using (var scope = _harness.In(world.A.Id))
        {
            Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
                default));
        }

        var set = Succeeded(await ScheduleAsync(world.A, world.A.Owner, again.Id, "2026-12-02", "07:00"));

        Assert.Equal((PostStatus.Publishing, (DateTimeOffset?)null), ((await RowAsync(world.A, post.Id)).Status, (await RowAsync(world.A, post.Id)).ScheduledAt));
        Assert.Equal(December1.AddDays(1), set.ScheduledAt);
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        _confirmed.Add(world.B.Owner);
        return world;
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private static PostScheduleDueMessage Message(Post post, AccountId scheduler) => new(post.Id.Value, December1, scheduler.Value);

    private async Task<Post> DraftAsync(SeededSite site, Action<Post>? shape = null, string slug = "lemon-tart")
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    // A post set for 1 December 07:00, as a schedule leaves it, without a message: the test delivers its own.
    private async Task<Post> ScheduledAsync(SeededSite site, string slug) =>
        await DraftAsync(site, p =>
        {
            p.Status = PostStatus.Scheduled;
            p.ScheduledAt = December1;
        }, slug);

    private async Task<Result<PostScheduled>> ScheduleAsync(
        SeededSite site,
        AccountId caller,
        PostId post,
        string date,
        string time,
        byte[]? version = null)
    {
        var sent = version ?? await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>()
            .ScheduleAsync(caller, site.Slug, new SchedulePostRequest(post, PostVersion.Write(sent), date, time), default);
    }

    private async Task<Result<PostUnscheduled>> UnscheduleAsync(
        SeededSite site,
        PostId post,
        byte[]? version = null,
        AccountId? caller = null)
    {
        var sent = version ?? await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>()
            .UnscheduleAsync(caller ?? site.Owner, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private static BlockDocument CardBody(RecipeId recipe) =>
        new([new ParagraphBlock([new TextRun("Here it is.", null, false, false)]), new RecipeCardBlock(recipe.Value)]);

    private async Task<RecipeId> RecipeAsync(SeededSite site)
    {
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(site.Id, db => rows = RecipeRows.Add(db));
        return rows.Recipe.Id;
    }

    // A harness whose recipe freeze does something just before it runs: a change landing after the publish's first look
    // and before its lock.
    private async Task<TwoSiteHarness> HookedAsync(Func<Task> before) =>
        await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(_clock);
            services.AddPostsWorker();
            services.AddScoped<IRecipeRevisionsFacade>(provider => new HookedRecipeRevisions(
                ActivatorUtilities.CreateInstance<Domain.Modules.Recipes.Facades.RecipeRevisionsFacade>(provider),
                before));
        });

    private async Task<ScheduledPublishOutcome> DueAsync(SeededSite site, PostScheduleDueMessage message)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>().PublishDueAsync(message, default);
    }

    private async Task SetZoneAsync(SeededSite site, string zone)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [Sites] SET [TimeZone] = @zone WHERE [Id] = @id",
            new SqlParameter("@zone", zone),
            new SqlParameter("@id", site.Id.Value));
    }

    private async Task SetStatusAsync(SeededSite site, Domain.Modules.Sites.Contracts.SiteStatus status)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [Sites] SET [Status] = @status WHERE [Id] = @id",
            new SqlParameter("@status", (int)status),
            new SqlParameter("@id", site.Id.Value));
    }

    private async Task EditAsync(SeededSite site, PostId post, Action<Post> edit) =>
        await _harness.ChangeAsync(site.Id, db => edit(db.Set<Post>().Single(p => p.Id == post)));

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<byte[]> VersionAsync(SeededSite site, PostId post) => (await RowAsync(site, post)).Version;

    private async Task<List<PostRevision>> RevisionsAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == post).OrderBy(r => r.Number).ToListAsync();
    }

    private Task<List<OutboxMessage>> DueMessagesAsync(PostId post) => MessagesAsync(post, PostScheduleDueMessage.OutboxType);

    // The outbox is an operator table with no site filter, so each row's site is its own column.
    private async Task<List<OutboxMessage>> MessagesAsync(PostId post, string type)
    {
        await using var scope = _harness.Scope();
        var id = post.Value.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type == type)
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.AvailableAt)];
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }

    private sealed class HookedRecipeRevisions(IRecipeRevisionsFacade inner, Func<Task> before) : IRecipeRevisionsFacade
    {
        public Task<Result<RecipeRevisionCreated>> CreateRevisionAsync(CreateRecipeRevisionRequest request, CancellationToken cancellationToken) =>
            inner.CreateRevisionAsync(request, cancellationToken);

        public async Task<IReadOnlyList<RecipePublishedForPost>> PublishForPostAsync(
            IReadOnlyList<RecipeId> recipes,
            CancellationToken cancellationToken)
        {
            await before();
            return await inner.PublishForPostAsync(recipes, cancellationToken);
        }
    }
}
