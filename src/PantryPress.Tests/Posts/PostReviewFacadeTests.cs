using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.17 (POST-010, SITE-010): the review workflow through its facades against the migrated database, by role. While an
// Owner asks for review an Author's publish and schedule are refused, before anything is frozen, and an Author submits
// instead; an Editor or Owner approves - which publishes the post now and takes it out of review in the same commit - or
// returns it with a note. Whatever takes a post out of review clears it: a publish, a schedule, deleting it. A schedule's
// time come asks its scheduler's standing again: an Author on a blog that now asks for review, or no longer the post's
// author, misses it. The routes and the other site are PostReviewApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReviewFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    // 07:00 in Chicago on 1 December 2026 (CST, UTC-6).
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(_clock);
            services.AddPostsWorker();
        });

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // The policy, as the role table reads (auth.md): only an Author is asked to submit, and only while the Owner asks.
    [Theory]
    [InlineData(SiteRole.Owner, false, false)]
    [InlineData(SiteRole.Editor, false, false)]
    [InlineData(SiteRole.Author, false, false)]
    [InlineData(SiteRole.Owner, true, false)]
    [InlineData(SiteRole.Editor, true, false)]
    [InlineData(SiteRole.Author, true, true)]
    public void Only_an_author_needs_review_and_only_while_it_is_asked_for(SiteRole role, bool required, bool needs) =>
        Assert.Equal(needs, PostReview.NeedsReview(role, required));

    // With the policy on, an Author's own post is refused to publish and to schedule, after the post is found and before
    // anything else; cancelling their own time stays theirs. An Editor and an Owner publish as before.
    [Fact]
    public async Task With_review_asked_for_an_author_neither_publishes_nor_schedules_but_may_cancel()
    {
        var world = await SeedAsync("prf-author");
        await SetPolicyAsync(world.A, true);
        var mine = await DraftAsync(world.A, world.A.Author, "mine");
        var scheduled = await DraftAsync(world.A, world.A.Author, "set-before", p =>
        {
            p.Status = PostStatus.Scheduled;
            p.ScheduledAt = December1;
        });

        Assert.Equal(PostErrors.ReviewRequired, (await PublishAsync(world.A, world.A.Author, mine.Id)).Error);
        Assert.Equal(PostErrors.ReviewRequired, (await ScheduleAsync(world.A, world.A.Author, mine.Id)).Error);
        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, mine.Id)).Status);
        Assert.Empty(await RevisionsAsync(world.A, mine.Id, PostRevisionKind.Published));

        var cancelled = Succeeded(await UnscheduleAsync(world.A, world.A.Author, scheduled.Id));
        Assert.Equal(PostStatus.Draft, cancelled.Current.Status);

        var byEditor = await DraftAsync(world.A, world.A.Editor, "by-editor");
        var byOwner = await DraftAsync(world.A, world.A.Owner, "by-owner");
        Assert.Equal(PostStatus.Publishing, Succeeded(await PublishAsync(world.A, world.A.Editor, byEditor.Id)).Current.Status);
        Assert.Equal(PostStatus.Scheduled, Succeeded(await ScheduleAsync(world.A, world.A.Owner, byOwner.Id)).Current.Status);
    }

    // The policy's refusal comes after the post's reach and the trash, so it says nothing about a post that is not theirs,
    // and before the address, readiness, and version: no Author learns those through it.
    [Fact]
    public async Task The_policys_refusal_comes_after_reach_and_the_trash_and_before_everything_else()
    {
        var world = await SeedAsync("prf-author-order");
        await SetPolicyAsync(world.A, true);
        var someoneElses = await DraftAsync(world.A, world.A.Owner, "someone-elses");
        var deleted = await DraftAsync(world.A, world.A.Author, "in-the-trash", p => p.DeletedAt = Start);
        var blocked = await DraftAsync(world.A, world.A.Author, "blocked", p => p.Title = "Lemon tart [[name]]");
        var stale = await DraftAsync(world.A, world.A.Author, "stale");
        var staleVersion = stale.Version;
        await EditAsync(world.A, stale.Id, p => p.Title = "Saved since");

        Assert.Equal(PostErrors.PostNotFound, (await PublishAsync(world.A, world.A.Author, someoneElses.Id)).Error);
        Assert.Equal(PostErrors.PostDeleted, (await PublishAsync(world.A, world.A.Author, deleted.Id)).Error);
        Assert.Equal(PostErrors.ReviewRequired, (await PublishAsync(world.A, world.A.Author, blocked.Id)).Error);
        Assert.Equal(PostErrors.ReviewRequired, (await PublishAsync(world.A, world.A.Author, stale.Id, staleVersion)).Error);
        Assert.Equal(PostErrors.PostNotFound, (await ScheduleAsync(world.A, world.A.Author, someoneElses.Id)).Error);
        Assert.Equal(PostErrors.PostDeleted, (await ScheduleAsync(world.A, world.A.Author, deleted.Id)).Error);
        Assert.Equal(PostErrors.ReviewRequired, (await ScheduleAsync(world.A, world.A.Author, blocked.Id)).Error);

        // Unconfirmed too: the policy answers first.
        _confirmed.Answer(world.A.Author, AccountErrors.EmailNotVerified);
        Assert.Equal(PostErrors.ReviewRequired, (await PublishAsync(world.A, world.A.Author, blocked.Id)).Error);
    }

    // With the policy off, an Author publishes their own post as PP5.14 let them.
    [Fact]
    public async Task With_review_not_asked_for_an_author_publishes_their_own()
    {
        var world = await SeedAsync("prf-author-free");
        var mine = await DraftAsync(world.A, world.A.Author, "mine");

        Assert.Equal(PostStatus.Publishing, Succeeded(await PublishAsync(world.A, world.A.Author, mine.Id)).Current.Status);
    }

    [Fact]
    public async Task An_author_submits_their_own_post_and_again_changes_nothing()
    {
        var world = await SeedAsync("prf-submit");
        await SetPolicyAsync(world.A, true);
        var post = await DraftAsync(world.A, world.A.Author, "mine");

        var submitted = Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));

        Assert.True(submitted.Changed);
        Assert.Equal(
            (PostStatus.Draft, PostReviewState.Submitted, (string?)null, (DateTimeOffset?)Start),
            (submitted.Current.Status, submitted.Current.Review, submitted.Current.ReviewNote, submitted.Current.ReviewChangedAt));
        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostReviewState.Submitted, (DateTimeOffset?)Start), (row.ReviewState, row.ReviewChangedAt));
        Assert.Equal(PostVersion.Write(row.Version), submitted.Current.Version);
        Assert.Equal(post.UpdatedAt, row.UpdatedAt);
        Assert.Empty(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));

        // Again, with a stale version even: nothing moves, and the time it was first submitted stands.
        _clock.Now = Start.AddHours(1);
        var again = Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id, post.Version));
        Assert.False(again.Changed);
        Assert.Equal(row.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(Start, again.Current.ReviewChangedAt);
    }

    // Anyone who reaches a post may submit it, policy or none.
    [Fact]
    public async Task Submitting_needs_no_policy_and_is_open_to_every_role()
    {
        var world = await SeedAsync("prf-submit-any");
        foreach (var (who, slug) in new[] { (world.A.Author, "by-author"), (world.A.Editor, "by-editor"), (world.A.Owner, "by-owner") })
        {
            _confirmed.Add(who);
            var post = await DraftAsync(world.A, who, slug);
            Assert.Equal(PostReviewState.Submitted, Succeeded(await SubmitAsync(world.A, who, post.Id)).Current.Review);
        }
    }

    // An update to a live post is submitted as it is: readers keep seeing what they see.
    [Fact]
    public async Task An_update_to_a_live_post_is_submitted_and_stays_live()
    {
        var world = await SeedAsync("prf-submit-live");
        var live = await DraftAsync(world.A, world.A.Author, "live", p =>
        {
            p.Status = PostStatus.Published;
            p.FirstPublishedAt = Start.AddDays(-1);
        });

        var submitted = Succeeded(await SubmitAsync(world.A, world.A.Author, live.Id));

        Assert.Equal((PostStatus.Published, PostReviewState.Submitted), (submitted.Current.Status, submitted.Current.Review));
    }

    [Fact]
    public async Task Every_refusal_of_a_submit_submits_nothing_in_the_contracts_order()
    {
        var world = await SeedAsync("prf-submit-refused");
        var someoneElses = await DraftAsync(world.A, world.A.Owner, "someone-elses");
        var deleted = await DraftAsync(world.A, world.A.Author, "in-the-trash", p => p.DeletedAt = Start);
        var scheduled = await DraftAsync(world.A, world.A.Author, "set-for-later", p =>
        {
            p.Status = PostStatus.Scheduled;
            p.ScheduledAt = December1;
        });
        var blocked = await DraftAsync(world.A, world.A.Author, "blocked", p => p.Title = "Lemon tart [[name]]");
        var stale = await DraftAsync(world.A, world.A.Author, "stale");
        var staleVersion = stale.Version;
        await EditAsync(world.A, stale.Id, p => p.Title = "Saved since");

        Assert.Equal(PostErrors.PostNotFound, (await SubmitAsync(world.A, world.A.Author, someoneElses.Id)).Error);
        Assert.Equal(PostErrors.PostNotFound, (await SubmitAsync(world.A, world.A.Author, new PostId(Guid.NewGuid()))).Error);
        Assert.Equal(PostErrors.PostDeleted, (await SubmitAsync(world.A, world.A.Author, deleted.Id)).Error);
        Assert.Equal(PostErrors.PostScheduled, (await SubmitAsync(world.A, world.A.Author, scheduled.Id)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await SubmitAsync(world.A, world.A.Author, blocked.Id)).Error);
        Assert.Equal(PostErrors.PostChanged, (await SubmitAsync(world.A, world.A.Author, stale.Id, staleVersion)).Error);

        // Paired defects: each later refusal is shadowed by the one before it.
        var both = await DraftAsync(world.A, world.A.Author, "scheduled-and-blocked", p =>
        {
            p.Status = PostStatus.Scheduled;
            p.ScheduledAt = December1;
            p.Title = "Lemon tart [[name]]";
        });
        Assert.Equal(PostErrors.PostScheduled, (await SubmitAsync(world.A, world.A.Author, both.Id)).Error);
        _confirmed.Answer(world.A.Author, AccountErrors.EmailNotVerified);
        Assert.Equal(AccountErrors.EmailNotVerified, (await SubmitAsync(world.A, world.A.Author, blocked.Id)).Error);

        foreach (var id in new[] { someoneElses.Id, deleted.Id, scheduled.Id, blocked.Id, stale.Id, both.Id })
        {
            Assert.Equal(PostReviewState.None, (await RowAsync(world.A, id)).ReviewState);
        }
    }

    // The approval publishes the post as a publish now would, on the approver's address, and takes it out of review in the
    // same commit.
    [Fact]
    public async Task An_editor_approves_a_submitted_post_which_publishes_it_and_ends_its_review()
    {
        var world = await SeedAsync("prf-approve");
        await SetPolicyAsync(world.A, true);
        var post = await SubmittedAsync(world.A, "mine");

        var approved = Succeeded(await ApproveAsync(world.A, world.A.Editor, post.Id));

        Assert.True(approved.Changed);
        Assert.Equal(
            (PostStatus.Publishing, PostReviewState.None, (DateTimeOffset?)null),
            (approved.Current.Status, approved.Current.Review, approved.Current.ReviewChangedAt));
        var published = Assert.Single(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));
        Assert.Equal(published.Id.Value, approved.Revision);
        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Publishing, PostReviewState.None), (row.Status, row.ReviewState));
        Assert.Equal(world.A.Author, row.AuthorAccountId);
    }

    // An update approved with nothing new to show readers still answers the review: nothing is written but the review.
    [Fact]
    public async Task Approving_an_update_that_shows_nothing_new_still_ends_its_review()
    {
        var world = await SeedAsync("prf-approve-same");
        var post = await DraftAsync(world.A, world.A.Author, "mine");
        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));

        var approved = Succeeded(await ApproveAsync(world.A, world.A.Owner, post.Id));

        Assert.True(approved.Changed);
        Assert.Equal(first.Revision, approved.Revision);
        Assert.Equal(PostReviewState.None, (await RowAsync(world.A, post.Id)).ReviewState);
        Assert.Single(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));
    }

    [Fact]
    public async Task Every_refusal_of_an_approval_publishes_nothing_in_the_contracts_order()
    {
        var world = await SeedAsync("prf-approve-refused");
        var waiting = await SubmittedAsync(world.A, "waiting");
        var notWaiting = await DraftAsync(world.A, world.A.Author, "not-waiting");
        var deleted = await DraftAsync(world.A, world.A.Author, "in-the-trash", p => p.DeletedAt = Start);
        var blocked = await SubmittedAsync(world.A, "blocked");
        await EditAsync(world.A, blocked.Id, p => p.Title = "Lemon tart [[name]]");
        var stale = await SubmittedAsync(world.A, "stale");
        var staleVersion = (await RowAsync(world.A, stale.Id)).Version;
        await EditAsync(world.A, stale.Id, p => p.Title = "Saved since");

        Assert.Equal(SiteErrors.SiteRoleRequired, (await ApproveAsync(world.A, world.A.Author, waiting.Id)).Error);
        Assert.Equal(PostErrors.PostNotFound, (await ApproveAsync(world.A, world.A.Editor, new PostId(Guid.NewGuid()))).Error);
        Assert.Equal(PostErrors.PostDeleted, (await ApproveAsync(world.A, world.A.Editor, deleted.Id)).Error);
        Assert.Equal(PostErrors.PostNotSubmitted, (await ApproveAsync(world.A, world.A.Editor, notWaiting.Id)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await ApproveAsync(world.A, world.A.Editor, blocked.Id)).Error);
        Assert.Equal(PostErrors.PostChanged, (await ApproveAsync(world.A, world.A.Editor, stale.Id, staleVersion)).Error);

        // The approver's own address, not the author's.
        _confirmed.Answer(world.A.Editor, AccountErrors.EmailNotVerified);
        Assert.Equal(AccountErrors.EmailNotVerified, (await ApproveAsync(world.A, world.A.Editor, waiting.Id)).Error);

        foreach (var id in new[] { waiting.Id, blocked.Id, stale.Id })
        {
            var row = await RowAsync(world.A, id);
            Assert.Equal((PostStatus.Draft, PostReviewState.Submitted), (row.Status, row.ReviewState));
            Assert.Empty(await RevisionsAsync(world.A, id, PostRevisionKind.Published));
        }
    }

    // Approved once: a second approval without its key finds nothing waiting.
    [Fact]
    public async Task A_second_approval_finds_nothing_waiting()
    {
        var world = await SeedAsync("prf-approve-twice");
        var post = await SubmittedAsync(world.A, "mine");
        Succeeded(await ApproveAsync(world.A, world.A.Editor, post.Id));

        Assert.Equal(PostErrors.PostNotSubmitted, (await ApproveAsync(world.A, world.A.Editor, post.Id)).Error);
        Assert.Single(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));
    }

    [Fact]
    public async Task A_reviewer_returns_a_post_with_a_note_kept_exactly_and_the_author_submits_it_again()
    {
        var world = await SeedAsync("prf-return");
        await SetPolicyAsync(world.A, true);
        var post = await SubmittedAsync(world.A, "mine");
        const string note = "  Shorter intro, please.\nAnd a photo of the crumb.  ";
        _clock.Now = Start.AddHours(1);

        var returned = Succeeded(await ReturnAsync(world.A, world.A.Editor, post.Id, note));

        Assert.True(returned.Changed);
        Assert.Equal(
            (PostStatus.Draft, PostReviewState.Returned, note, (DateTimeOffset?)Start.AddHours(1)),
            (returned.Current.Status, returned.Current.Review, returned.Current.ReviewNote, returned.Current.ReviewChangedAt));
        Assert.Equal(note, (await RowAsync(world.A, post.Id)).ReviewNote);
        Assert.Empty(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));

        // The Author reads it, and submits again: the note goes.
        _clock.Now = Start.AddHours(2);
        var again = Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));
        Assert.Equal((PostReviewState.Submitted, (string?)null, (DateTimeOffset?)Start.AddHours(2)), (again.Current.Review, again.Current.ReviewNote, again.Current.ReviewChangedAt));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(2, "")]
    [InlineData(3, "   ")]
    [InlineData(4, "\n\t ")]
    public async Task A_note_of_nothing_is_none(int n, string? note)
    {
        var world = await SeedAsync("prf-blank-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var post = await SubmittedAsync(world.A, "mine");

        var returned = Succeeded(await ReturnAsync(world.A, world.A.Owner, post.Id, note));

        Assert.Equal((PostReviewState.Returned, (string?)null), (returned.Current.Review, returned.Current.ReviewNote));
    }

    [Fact]
    public async Task A_note_too_long_or_unreadable_is_refused_at_note()
    {
        var world = await SeedAsync("prf-return-note");
        var post = await SubmittedAsync(world.A, "mine");

        foreach (var note in new[] { new string('a', PostLimits.MaxReviewNoteLength + 1), "Broken \ud800 here", "Bell \u0007" })
        {
            var refused = await ReturnAsync(world.A, world.A.Editor, post.Id, note);
            Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
            Assert.Equal(["note"], refused.Error.Fields.Keys);
        }

        Succeeded(await ReturnAsync(world.A, world.A.Editor, post.Id, new string('a', PostLimits.MaxReviewNoteLength)));
    }

    [Fact]
    public async Task Every_refusal_of_a_return_returns_nothing_in_the_contracts_order()
    {
        var world = await SeedAsync("prf-return-refused");
        var waiting = await SubmittedAsync(world.A, "waiting");
        var notWaiting = await DraftAsync(world.A, world.A.Author, "not-waiting");
        var deleted = await DraftAsync(world.A, world.A.Author, "in-the-trash", p => p.DeletedAt = Start);
        var stale = await SubmittedAsync(world.A, "stale");
        var staleVersion = (await RowAsync(world.A, stale.Id)).Version;
        await EditAsync(world.A, stale.Id, p => p.Title = "Saved since");

        Assert.Equal(SiteErrors.SiteRoleRequired, (await ReturnAsync(world.A, world.A.Author, waiting.Id, "No")).Error);
        Assert.Equal(PostErrors.PostNotFound, (await ReturnAsync(world.A, world.A.Editor, new PostId(Guid.NewGuid()), "No")).Error);
        Assert.Equal(PostErrors.PostDeleted, (await ReturnAsync(world.A, world.A.Editor, deleted.Id, "No")).Error);
        Assert.Equal(PostErrors.PostNotSubmitted, (await ReturnAsync(world.A, world.A.Editor, notWaiting.Id, "No")).Error);
        Assert.Equal(PostErrors.PostChanged, (await ReturnAsync(world.A, world.A.Editor, stale.Id, "No", staleVersion)).Error);

        // Returned once: a second return finds nothing waiting.
        Succeeded(await ReturnAsync(world.A, world.A.Editor, waiting.Id, "Once"));
        Assert.Equal(PostErrors.PostNotSubmitted, (await ReturnAsync(world.A, world.A.Editor, waiting.Id, "Twice")).Error);
        Assert.Equal("Once", (await RowAsync(world.A, waiting.Id)).ReviewNote);
        Assert.Equal(PostReviewState.Submitted, (await RowAsync(world.A, stale.Id)).ReviewState);
    }

    // What takes a post out of review: an Editor's publish now, an Editor's schedule, and deleting it. Taking a live post
    // down does not: the update waiting for review still waits.
    [Fact]
    public async Task A_publish_a_schedule_or_a_delete_ends_a_review_and_taking_down_does_not()
    {
        var world = await SeedAsync("prf-clears");
        var published = await SubmittedAsync(world.A, "published-now");
        var scheduled = await SubmittedAsync(world.A, "scheduled");
        var deleted = await SubmittedAsync(world.A, "deleted");
        var live = await DraftAsync(world.A, world.A.Author, "live", p =>
        {
            p.Status = PostStatus.Published;
            p.FirstPublishedAt = Start.AddDays(-1);
        });
        Succeeded(await SubmitAsync(world.A, world.A.Author, live.Id));

        Succeeded(await PublishAsync(world.A, world.A.Editor, published.Id));
        Succeeded(await ScheduleAsync(world.A, world.A.Editor, scheduled.Id));
        await using (var scope = _harness.In(world.A.Id))
        {
            var deleting = await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
                .DeleteAsync(world.A.Editor, world.A.Slug, deleted.Id, default);
            Assert.True(deleting.IsSuccess, deleting.Error?.Code);
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().UnpublishAsync(
                world.A.Editor,
                world.A.Slug,
                new PostPublishingRequest(live.Id, PostVersion.Write((await RowAsync(world.A, live.Id)).Version)),
                default));
        }

        foreach (var id in new[] { published.Id, scheduled.Id, deleted.Id })
        {
            var row = await RowAsync(world.A, id);
            Assert.Equal((PostReviewState.None, (string?)null, (DateTimeOffset?)null), (row.ReviewState, row.ReviewNote, row.ReviewChangedAt));
        }

        var down = await RowAsync(world.A, live.Id);
        Assert.Equal((PostStatus.Unpublished, PostReviewState.Submitted), (down.Status, down.ReviewState));
    }

    // A reviewer's queue: the list narrowed to the posts waiting, and to those returned. An Author's list is still their own.
    [Fact]
    public async Task The_list_narrows_to_a_review_state_and_an_authors_list_stays_their_own()
    {
        var world = await SeedAsync("prf-list");
        var waiting = await SubmittedAsync(world.A, "waiting");
        var returned = await SubmittedAsync(world.A, "returned");
        Succeeded(await ReturnAsync(world.A, world.A.Editor, returned.Id, "Again"));
        await DraftAsync(world.A, world.A.Author, "plain");
        _confirmed.Add(world.A.Owner);
        var ownersWaiting = await DraftAsync(world.A, world.A.Owner, "owners-waiting");
        Succeeded(await SubmitAsync(world.A, world.A.Owner, ownersWaiting.Id));

        var queue = Succeeded(await ListAsync(world.A, world.A.Editor, PostReviewState.Submitted));
        var back = Succeeded(await ListAsync(world.A, world.A.Editor, PostReviewState.Returned));
        var authors = Succeeded(await ListAsync(world.A, world.A.Author, PostReviewState.Submitted));

        Assert.Equal(new[] { ownersWaiting.Id.Value, waiting.Id.Value }.Order(), queue.Items.Select(p => p.Id).Order());
        Assert.All(queue.Items, p => Assert.Equal(PostReviewState.Submitted, p.Review));
        Assert.Equal([returned.Id.Value], back.Items.Select(p => p.Id));
        Assert.Equal([waiting.Id.Value], authors.Items.Select(p => p.Id));
    }

    // A cursor made under one review filter is never read under another.
    [Fact]
    public void A_cursor_belongs_to_its_review_filter()
    {
        var waiting = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, null, PostReviewState.Submitted));
        var returned = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, null, PostReviewState.Returned));
        var any = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, null));
        var cursor = PostListCursor.After(new PostListPosition(Start, new PostId(Guid.NewGuid())), waiting);

        Assert.True(PostListCursor.TryRead(cursor, waiting, out _));
        Assert.False(PostListCursor.TryRead(cursor, returned, out _));
        Assert.False(PostListCursor.TryRead(cursor, any, out _));
    }

    // A schedule's time come asks its scheduler's standing again (PP5.16's hand-off).
    [Fact]
    public async Task An_authors_schedule_set_before_review_was_asked_for_is_missed()
    {
        var world = await SeedAsync("prf-due-policy");
        var post = await ScheduledAsync(world.A, world.A.Author, "set-before");
        await SetPolicyAsync(world.A, true);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedReviewRequired, await DueAsync(world.A, post, world.A.Author));

        var row = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)December1, PostReviewState.None), (row.Status, row.ScheduledAt, row.ReviewState));
        Assert.Empty(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));
    }

    // An Editor lowered to Author since, on a blog that asks for review, is an Author when the time comes.
    [Fact]
    public async Task A_scheduler_lowered_to_author_since_misses_under_review()
    {
        var world = await SeedAsync("prf-due-demoted");
        await SetPolicyAsync(world.A, true);
        var post = await ScheduledAsync(world.A, world.A.Editor, "by-editor");
        await SetRoleAsync(world.A, world.A.Editor, SiteRole.Author);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedReviewRequired, await DueAsync(world.A, post, world.A.Editor));
    }

    // An Author's schedule of a post whose byline moved since is not theirs to keep.
    [Fact]
    public async Task An_authors_schedule_of_a_post_no_longer_theirs_is_missed()
    {
        var world = await SeedAsync("prf-due-byline");
        var post = await ScheduledAsync(world.A, world.A.Author, "moved");
        await EditAsync(world.A, post.Id, p => p.AuthorAccountId = world.A.Owner);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedNotTheirs, await DueAsync(world.A, post, world.A.Author));
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // An Editor's and an Author's own schedule, with no policy, still publish; an Editor's does under the policy too.
    [Fact]
    public async Task Schedules_the_scheduler_may_still_keep_publish()
    {
        var world = await SeedAsync("prf-due-kept");
        var byAuthor = await ScheduledAsync(world.A, world.A.Author, "by-author");
        var byEditor = await ScheduledAsync(world.A, world.A.Editor, "by-editor");
        var someoneElses = await ScheduledAsync(world.A, world.A.Editor, "editors-of-authors", p => p.AuthorAccountId = world.A.Author);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, byAuthor, world.A.Author));
        await SetPolicyAsync(world.A, true);
        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, byEditor, world.A.Editor));
        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, someoneElses, world.A.Editor));
    }

    // The Owner's facade: a change is audited once, a repeat changes and records nothing, and nobody else sets it.
    [Fact]
    public async Task The_owner_sets_the_policy_and_each_change_is_audited_once()
    {
        var world = await SeedAsync("prf-policy");

        var on = Succeeded(await SetPolicyThroughFacadeAsync(world.A, world.A.Owner, true));
        var again = Succeeded(await SetPolicyThroughFacadeAsync(world.A, world.A.Owner, true));
        var off = Succeeded(await SetPolicyThroughFacadeAsync(world.A, world.A.Owner, false));

        Assert.Equal((true, true), (on.ReviewRequired, on.Changed));
        Assert.Equal((true, false), (again.ReviewRequired, again.Changed));
        Assert.Equal((false, true), (off.ReviewRequired, off.Changed));
        var entries = await AuditAsync(world.A);
        Assert.Equal(
            [("site.review-policy-changed", "review:off->on"), ("site.review-policy-changed", "review:on->off")],
            entries.Select(e => (e.Action, e.Reason!)));
        Assert.All(entries, e => Assert.Equal(
            ((Guid?)world.A.Owner.Value, SiteAudit.TargetKind, SiteAudit.Target(world.A.Id).Id),
            (e.ActorId, e.TargetKind, e.TargetId)));

        Assert.Equal(SiteErrors.SiteRoleRequired, (await SetPolicyThroughFacadeAsync(world.A, world.A.Editor, true)).Error);
        Assert.Equal(SiteErrors.SiteRoleRequired, (await SetPolicyThroughFacadeAsync(world.A, world.A.Author, true)).Error);
        var missing = await SetPolicyThroughFacadeAsync(world.A, world.A.Owner, null);
        Assert.Equal(["reviewRequired"], missing.Error!.Fields.Keys);
        Assert.False(await PolicyAsync(world.A));
        Assert.False(await PolicyAsync(world.B));
    }

    // The approval's own version decides for a live post's update too, where only the lock asks it (PP5.14).
    [Fact]
    public async Task Approving_a_live_posts_update_with_a_stale_version_is_post_changed()
    {
        var world = await SeedAsync("prf-live-stale");
        var post = await DraftAsync(world.A, world.A.Author, "mine");
        Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, again");
        Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));
        var read = (await RowAsync(world.A, post.Id)).Version;
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, once more");

        Assert.Equal(PostErrors.PostChanged, (await ApproveAsync(world.A, world.A.Editor, post.Id, read)).Error);

        Assert.Equal(PostReviewState.Submitted, (await RowAsync(world.A, post.Id)).ReviewState);
        Assert.Single(await RevisionsAsync(world.A, post.Id, PostRevisionKind.Published));
    }

    // An approval owes the page build exactly one message; an approval with nothing new to show owes none.
    [Fact]
    public async Task An_approval_stages_one_build_and_one_with_nothing_new_stages_none()
    {
        var world = await SeedAsync("prf-approve-build");
        var post = await SubmittedAsync(world.A, "mine");
        Succeeded(await ApproveAsync(world.A, world.A.Editor, post.Id));
        Assert.Single(await BuildMessagesAsync(post.Id));

        Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));
        Succeeded(await ApproveAsync(world.A, world.A.Editor, post.Id));
        Assert.Single(await BuildMessagesAsync(post.Id));
    }

    // An Editor's plain publish of a waiting update that shows readers nothing new still answers the review (any publish
    // takes a post out of review), and moves nothing else.
    [Fact]
    public async Task A_plain_publish_of_a_waiting_update_with_nothing_new_still_ends_its_review()
    {
        var world = await SeedAsync("prf-publish-same");
        var post = await DraftAsync(world.A, world.A.Author, "mine");
        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id));

        var again = Succeeded(await PublishAsync(world.A, world.A.Editor, post.Id));

        Assert.True(again.Changed);
        Assert.Equal(first.Revision, again.Revision);
        Assert.Equal(PostReviewState.None, (await RowAsync(world.A, post.Id)).ReviewState);
        Assert.Single(await BuildMessagesAsync(post.Id));

        // With no review to answer, the same publish again does nothing at all.
        Assert.False(Succeeded(await PublishAsync(world.A, world.A.Editor, post.Id)).Changed);
    }

    // Turning the policy off leaves posts waiting; a reviewer may still approve one, and its author may now publish another.
    [Fact]
    public async Task Turning_review_off_leaves_waiting_posts_waiting_and_their_authors_may_publish()
    {
        var world = await SeedAsync("prf-policy-off");
        await SetPolicyAsync(world.A, true);
        var first = await SubmittedAsync(world.A, "first");
        var second = await SubmittedAsync(world.A, "second");
        Succeeded(await SetPolicyThroughFacadeAsync(world.A, world.A.Owner, false));

        Assert.Equal(PostReviewState.Submitted, (await RowAsync(world.A, first.Id)).ReviewState);
        var published = Succeeded(await PublishAsync(world.A, world.A.Author, first.Id));
        var approved = Succeeded(await ApproveAsync(world.A, world.A.Editor, second.Id));

        Assert.Equal((PostStatus.Publishing, PostReviewState.None), (published.Current.Status, published.Current.Review));
        Assert.Equal((PostStatus.Publishing, PostReviewState.None), (approved.Current.Status, approved.Current.Review));
    }

    // Under the policy an Author's schedule of a live post is review-required, not post-already-live: the policy speaks first.
    [Fact]
    public async Task The_policy_answers_an_authors_schedule_before_the_posts_status()
    {
        var world = await SeedAsync("prf-schedule-live");
        await SetPolicyAsync(world.A, true);
        var live = await DraftAsync(world.A, world.A.Author, "live", p =>
        {
            p.Status = PostStatus.Published;
            p.FirstPublishedAt = Start.AddDays(-1);
        });

        Assert.Equal(PostErrors.ReviewRequired, (await ScheduleAsync(world.A, world.A.Author, live.Id)).Error);
    }

    // The policy speaks before the scheduler's address and the post's readiness when the time comes, too.
    [Fact]
    public async Task A_missed_review_is_named_before_an_unconfirmed_address_or_a_blocked_post()
    {
        var world = await SeedAsync("prf-due-order");
        var post = await ScheduledAsync(world.A, world.A.Author, "both", p => p.Title = "Lemon tart [[name]]");
        await SetPolicyAsync(world.A, true);
        _confirmed.Answer(world.A.Author, AccountErrors.EmailNotVerified);
        _clock.Now = December1;

        Assert.Equal(ScheduledPublishOutcome.MissedReviewRequired, await DueAsync(world.A, post, world.A.Author));
    }

    // A submit of a post already waiting is changed false whatever was edited since: nothing is judged again.
    [Fact]
    public async Task Submitting_again_after_an_edit_that_blocks_it_is_still_changed_false()
    {
        var world = await SeedAsync("prf-resubmit-blocked");
        var post = await SubmittedAsync(world.A, "mine");
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart [[name]]");
        _confirmed.Answer(world.A.Author, AccountErrors.EmailNotVerified);

        var again = Succeeded(await SubmitAsync(world.A, world.A.Author, post.Id, post.Version));

        Assert.False(again.Changed);
        Assert.Equal(PostReviewState.Submitted, again.Current.Review);
    }

    // A note may break into lines, kept exactly.
    [Fact]
    public async Task A_note_with_line_breaks_is_kept_exactly()
    {
        var world = await SeedAsync("prf-note-lines");
        var post = await SubmittedAsync(world.A, "mine");
        var note = "One.\r\nTwo.\n\tThree.";

        Assert.Equal(note, Succeeded(await ReturnAsync(world.A, world.A.Editor, post.Id, note)).Current.ReviewNote);
        Assert.Equal(note, (await RowAsync(world.A, post.Id)).ReviewNote);
    }

    // The policy's save loses a race to another change of the site: holding another value it says so, and the audit entry
    // staged with it is never written; holding the value asked for, it is a save.
    [Fact]
    public async Task A_policy_save_that_loses_a_race_records_nothing_and_says_so_unless_the_value_stands()
    {
        var world = await SeedAsync("prf-policy-race");

        await using (var scope = _harness.In(world.A.Id))
        {
            var data = scope.ServiceProvider.GetRequiredService<Domain.Modules.Sites.DataLayer.SitesDataLayer>();
            var row = (await data.FindForChangeAsync(world.A.Id, default))!;
            scope.ServiceProvider.GetRequiredService<IAuditLog>()
                .Record(SiteAudit.ReviewPolicySet(world.A.Owner, world.A.Id, false, true), SiteScope.Current);
            Domain.Modules.Sites.DataLayer.SitesDataLayer.StageReviewPolicy(row, true);
            await RawAsync("UPDATE [Sites] SET [Tagline] = N'Moved' WHERE [Id] = @id", world.A.Id);

            Assert.False(await data.SaveReviewPolicyAsync(world.A.Id, true, default));
        }

        Assert.False(await PolicyAsync(world.A));
        Assert.Empty(await AuditAsync(world.A));

        await using (var scope = _harness.In(world.A.Id))
        {
            var data = scope.ServiceProvider.GetRequiredService<Domain.Modules.Sites.DataLayer.SitesDataLayer>();
            var row = (await data.FindForChangeAsync(world.A.Id, default))!;
            Domain.Modules.Sites.DataLayer.SitesDataLayer.StageReviewPolicy(row, true);
            await RawAsync("UPDATE [Sites] SET [ReviewRequired] = 1 WHERE [Id] = @id", world.A.Id);

            Assert.True(await data.SaveReviewPolicyAsync(world.A.Id, true, default));
        }

        Assert.True(await PolicyAsync(world.A));
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        foreach (var account in new[] { world.A.Owner, world.A.Editor, world.A.Author, world.B.Owner })
        {
            _confirmed.Add(account);
        }

        return world;
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<Post> DraftAsync(SeededSite site, AccountId author, string slug, Action<Post>? shape = null)
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = author;
        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    // An Author's draft, submitted for review by its author.
    private async Task<Post> SubmittedAsync(SeededSite site, string slug)
    {
        var post = await DraftAsync(site, site.Author, slug);
        Succeeded(await SubmitAsync(site, site.Author, post.Id));
        return await RowAsync(site, post.Id);
    }

    private Task<Post> ScheduledAsync(SeededSite site, AccountId scheduler, string slug, Action<Post>? shape = null) =>
        DraftAsync(site, scheduler, slug, p =>
        {
            p.Status = PostStatus.Scheduled;
            p.ScheduledAt = December1;
            shape?.Invoke(p);
        });

    private async Task<ScheduledPublishOutcome> DueAsync(SeededSite site, Post post, AccountId scheduler)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
            .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, scheduler.Value), default);
    }

    private async Task<Result<PostPublished>> PublishAsync(SeededSite site, AccountId caller, PostId post, byte[]? version = null)
    {
        var sent = version ?? (await RowAsync(site, post)).Version;
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostScheduled>> ScheduleAsync(SeededSite site, AccountId caller, PostId post)
    {
        var sent = (await RowAsync(site, post)).Version;
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>()
            .ScheduleAsync(caller, site.Slug, new SchedulePostRequest(post, PostVersion.Write(sent), "2026-12-01", "07:00"), default);
    }

    private async Task<Result<PostUnscheduled>> UnscheduleAsync(SeededSite site, AccountId caller, PostId post)
    {
        var sent = (await RowAsync(site, post)).Version;
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>()
            .UnscheduleAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostReviewed>> SubmitAsync(SeededSite site, AccountId caller, PostId post, byte[]? version = null)
    {
        var sent = version ?? await VersionOrEmptyAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .SubmitAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostPublished>> ApproveAsync(SeededSite site, AccountId caller, PostId post, byte[]? version = null)
    {
        var sent = version ?? await VersionOrEmptyAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .ApproveAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostReviewed>> ReturnAsync(SeededSite site, AccountId caller, PostId post, string? note, byte[]? version = null)
    {
        var sent = version ?? await VersionOrEmptyAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .ReturnAsync(caller, site.Slug, new ReturnPostRequest(post, PostVersion.Write(sent), note), default);
    }

    private async Task<Result<PostSummaryPage>> ListAsync(SeededSite site, AccountId caller, PostReviewState review)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
            .ListAsync(caller, site.Slug, new ListPostsQuery(null, null, null, null, null, null, review), default);
    }

    private async Task<Result<SiteReviewPolicy>> SetPolicyThroughFacadeAsync(SeededSite site, AccountId caller, bool? required)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<ISiteReviewPolicyFacade>()
            .SetAsync(caller, site.Slug, new SetReviewPolicyRequest(required), default);
    }

    private async Task SetPolicyAsync(SeededSite site, bool required)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [Sites] SET [ReviewRequired] = @required WHERE [Id] = @id",
            new SqlParameter("@required", required),
            new SqlParameter("@id", site.Id.Value));
    }

    private async Task<bool> PolicyAsync(SeededSite site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database
            .SqlQuery<bool>($"SELECT [ReviewRequired] AS [Value] FROM [Sites] WHERE [Id] = {site.Id.Value}")
            .SingleAsync();
    }

    private async Task SetRoleAsync(SeededSite site, AccountId member, SiteRole role)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [SiteMembers] SET [Role] = @role WHERE [SiteId] = @site AND [AccountId] = @account",
            new SqlParameter("@role", (int)role),
            new SqlParameter("@site", site.Id.Value),
            new SqlParameter("@account", member.Value));
    }

    private async Task<List<AuditEntry>> AuditAsync(SeededSite site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<AuditEntry>()
            .AsNoTracking()
            .Where(e => e.SiteId == site.Id.Value && e.Action == SiteAudit.ReviewPolicyChanged)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync();
    }

    private async Task EditAsync(SeededSite site, PostId post, Action<Post> edit) =>
        await _harness.ChangeAsync(site.Id, db => edit(db.Set<Post>().Single(p => p.Id == post)));

    private async Task<byte[]> VersionOrEmptyAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().Where(p => p.Id == post).Select(p => p.Version).SingleOrDefaultAsync() ?? [0, 0, 0, 0, 0, 0, 0, 1];
    }

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<List<PostRevision>> RevisionsAsync(SeededSite site, PostId post, PostRevisionKind kind)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == post && r.Kind == kind).OrderBy(r => r.Number).ToListAsync();
    }

    private async Task RawAsync(string sql, Domain.Managers.Tenancy.SiteId site)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database
            .ExecuteSqlRawAsync(sql, new SqlParameter("@id", site.Value));
    }

    // The outbox is an operator table with no site filter, so each row's site is its own column.
    private async Task<List<Domain.Managers.Outbox.OutboxMessage>> BuildMessagesAsync(PostId post)
    {
        await using var scope = _harness.Scope();
        var id = post.Value.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Domain.Managers.Outbox.OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type == PostPublishedMessage.OutboxType)
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))];
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }
}
