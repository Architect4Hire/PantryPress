using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.4 (POST-003, PNFR-007, Template D): a post's draft history through the facade, against the migrated database. A
// revision holds the post exactly as it was when saved, and editing afterwards changes only the working copy; saves close
// together coalesce into one; a save that changes nothing adds nothing; a stale read is refused rather than frozen over; a
// failed commit leaves nothing; a restore brings the words back without moving the post's address, and keeps the words it
// overwrites so it can be undone from history alone. The two-site cases are PostRevisionsTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRevisionsFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly MovableClock _clock = new(Start);
    private readonly Dictionary<SiteId, SeededSite> _sites = [];
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: s => s.AddSingleton<IClock>(_clock));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_first_save_freezes_the_post_as_its_first_revision()
    {
        var (site, post) = await SeedPostAsync("prf-first");
        var version = await VersionAsync(site, post.Id);

        var saved = Succeeded(await SaveAsync(site, post.Id, version));

        Assert.Equal((1, Start, PostRevisionSaveOutcome.Created), (saved.Number, saved.At, saved.Outcome));
        var revision = await RevisionAsync(site, saved.Id);
        Assert.Equal(
            (post.Id, 1, PostRevisionKind.Draft, PostSnapshotJson.CurrentVersion),
            (revision.PostId, revision.Number, revision.Kind, revision.SnapshotVersion));

        // The snapshot is exactly the post's, as the snapshot tests write it, and its hash is of those bytes.
        var expected = PostSnapshotJson.Write(PostSnapshot.Of(post));
        Assert.Equal(expected.Json, revision.Snapshot);
        Assert.Equal(expected.Hash, revision.ContentHash);

        // Saving a revision is not an edit: the post's own version does not move.
        Assert.Equal(version, await VersionAsync(site, post.Id));
    }

    // POST-003's coalescing: the editor autosaves within two seconds of a pause, so a burst of typing has to leave one
    // revision, not one per save. The words are in the working copy either way.
    [Fact]
    public async Task A_save_inside_the_window_adds_nothing_and_names_the_revision_it_belongs_with()
    {
        var (site, post) = await SeedPostAsync("prf-coalesce");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        _clock.Now = Start.AddMinutes(4).AddSeconds(59);
        await EditAsync(site, post.Id, p => p.Title = "Typed a little more");
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((first.Id, 1, Start, PostRevisionSaveOutcome.Coalesced), (second.Id, second.Number, second.At, second.Outcome));
        Assert.Equal(1, await CountAsync(site, post.Id));
        Assert.Equal("Typed a little more", (await PostAsync(site, post.Id)).Title);
    }

    [Fact]
    public async Task A_save_once_the_window_has_passed_is_a_revision_of_its_own()
    {
        var (site, post) = await SeedPostAsync("prf-window");
        await SaveAsync(site, post.Id, await VersionAsync(site, post.Id));

        _clock.Now = Start.Add(PostRevisionRules.CoalescingWindow);
        await EditAsync(site, post.Id, p => p.Title = "An hour later");
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((2, _clock.Now, PostRevisionSaveOutcome.Created), (second.Number, second.At, second.Outcome));
        Assert.Equal([1, 2], (await RevisionsAsync(site, post.Id)).Select(r => r.Number));
        Assert.Equal(
            "An hour later",
            PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, (await RevisionAsync(site, second.Id)).Snapshot).Title);
    }

    // A save that changes nothing adds nothing, however long ago the last revision was: the words are the thing being
    // saved, so a post opened and closed again never grows its history.
    [Fact]
    public async Task A_save_of_words_the_latest_revision_already_holds_adds_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-repeat");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        _clock.Now = Start.AddDays(3);
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((first.Id, 1, Start, PostRevisionSaveOutcome.Unchanged), (second.Id, second.Number, second.At, second.Outcome));
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // An edit that changes nothing a revision holds - the status, the schedule, the author - is a repeat: a revision
    // freezes the post's words, not where it stands.
    [Fact]
    public async Task An_edit_outside_the_snapshot_is_a_repeat()
    {
        var (site, post) = await SeedPostAsync("prf-outside");
        await SaveAsync(site, post.Id, await VersionAsync(site, post.Id));

        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.AuthorAccountId = TwoSiteHarness.NewAccount());
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal(PostRevisionSaveOutcome.Unchanged, second.Outcome);
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // Numbers count both kinds, so the published revisions PP5.14 writes take their place in the same order.
    [Fact]
    public async Task Numbers_count_both_kinds()
    {
        var (site, post) = await SeedPostAsync("prf-kinds");
        await _harness.ChangeAsync(site, db => db.Add(Planted(post.Id, 1, "{}")));

        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((2, PostRevisionSaveOutcome.Created), (saved.Number, saved.Outcome));
    }

    // A draft save compares itself only with the latest draft: a published revision holding the same words is not what a
    // draft save is a repeat of.
    [Fact]
    public async Task A_draft_save_is_never_a_repeat_of_a_published_revision()
    {
        var (site, post) = await SeedPostAsync("prf-kinds-repeat");
        var snapshot = PostSnapshotJson.Write(PostSnapshot.Of(post));
        await _harness.ChangeAsync(site, db => db.Add(Planted(post.Id, 1, snapshot.Json)));

        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((2, PostRevisionKind.Draft, PostRevisionSaveOutcome.Created), (saved.Number, PostRevisionKind.Draft, saved.Outcome));
    }

    // Editing the post after a save changes only the working copy: the revision keeps the words it froze, byte for byte.
    [Fact]
    public async Task Editing_the_post_leaves_its_revisions_as_they_were()
    {
        var (site, post) = await SeedPostAsync("prf-frozen");
        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var frozen = await RevisionAsync(site, saved.Id);

        await EditAsync(site, post.Id, p =>
        {
            p.Title = "Rewritten";
            p.SetBody(PostRows.EveryBlock());
        });

        var read = await RevisionAsync(site, saved.Id);
        Assert.Equal(frozen.Snapshot, read.Snapshot);
        Assert.Equal(frozen.ContentHash, read.ContentHash);
        Assert.Equal("Rewritten", (await PostAsync(site, post.Id)).Title);
    }

    // The wording corpus (PP4.3) through the facade and the database: every field and the body come back exactly.
    [Fact]
    public async Task The_bloggers_wording_is_frozen_exactly()
    {
        var (site, post) = await SeedPostAsync("prf-wording");
        var words = RecipeSchemaTests.Wording;
        await EditAsync(site, post.Id, p =>
        {
            p.Title = words[0];
            p.Excerpt = words[2];
            p.SeoTitle = words[3];
            p.MetaDescription = words[4];
            p.SetBody(PostRows.EveryBlock());
        });

        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        var snapshot = PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, (await RevisionAsync(site, saved.Id)).Snapshot);
        Assert.Equal((words[0], words[2], words[3], words[4]), (snapshot.Title, snapshot.Excerpt, snapshot.SeoTitle, snapshot.MetaDescription));
        Assert.Equal(BlockDocumentJson.Write(PostRows.EveryBlock()), BlockDocumentJson.Write(snapshot.Body));
    }

    [Fact]
    public async Task A_post_changed_since_the_caller_read_it_is_refused_and_nothing_is_saved()
    {
        var (site, post) = await SeedPostAsync("prf-stale");
        var stale = await VersionAsync(site, post.Id);
        await EditAsync(site, post.Id, p => p.Title = "Changed in another tab");

        var result = await SaveAsync(site, post.Id, stale);

        Assert.Equal(PostErrors.PostChanged, result.Error);
        Assert.Equal(0, await CountAsync(site, post.Id));
    }

    [Fact]
    public async Task A_post_this_site_does_not_have_is_not_found()
    {
        var world = await _harness.SeedAsync("prf-missing");

        var result = await SaveAsync(world.A.Id, new PostId(Guid.NewGuid()), [1, 2, 3, 4, 5, 6, 7, 8]);

        Assert.Equal(PostErrors.PostNotFound, result.Error);
    }

    [Fact]
    public async Task A_request_with_no_version_is_a_validation_error()
    {
        var (site, post) = await SeedPostAsync("prf-novers");

        var result = await SaveAsync(site, post.Id, null);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(["expectedVersion"], result.Error.Fields.Keys);
        Assert.Equal(0, await CountAsync(site, post.Id));
    }

    // A commit that reached the server and lost its answer: the retry meets its own revision rather than adding another.
    [Fact]
    public async Task A_retry_of_a_save_that_landed_finds_its_own_revision()
    {
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: fault.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync("prf-landed");
        var version = await VersionAsync(site, post.Id);

        await using var scope = retrying.In(site);
        var saved = Succeeded(await Facade(scope).SaveDraftRevisionAsync(
            new SaveDraftRevisionRequest(post.Id, version),
            CancellationToken.None));

        Assert.Equal(2, fault.Attempts);
        Assert.Equal((1, PostRevisionSaveOutcome.Created), (saved.Number, saved.Outcome));
        Assert.Equal(1, await CountAsync(site, post.Id));
        Assert.DoesNotContain(
            scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries<PostRevision>(),
            e => e.State == EntityState.Added);
    }

    [Fact]
    public async Task A_cancelled_save_leaves_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-cancel");
        var request = new SaveDraftRevisionRequest(post.Id, await VersionAsync(site, post.Id));
        await using var scope = _harness.In(site);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>().SaveDraftRevisionAsync(request, cancelled.Token));

        Assert.Empty(scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries());
        Assert.Equal(0, await CountAsync(site, post.Id));
    }

    // Saves at the same moment take the post's lock one after another, so the second finds the first's revision and
    // coalesces with it: never two rows, and never a collision on the number.
    [Fact]
    public async Task Saves_at_once_leave_one_revision()
    {
        var (site, post) = await SeedPostAsync("prf-race");
        var version = await VersionAsync(site, post.Id);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SaveAsync(site, post.Id, version)));

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.Code));
        Assert.Equal(1, await CountAsync(site, post.Id));
        Assert.Equal(1, results.Count(r => r.Value.Outcome == PostRevisionSaveOutcome.Created));
    }

    [Fact]
    public async Task History_is_newest_first_and_pages_by_cursor()
    {
        var (site, post) = await SeedPostAsync("prf-list");
        for (var i = 0; i < 5; i++)
        {
            _clock.Now = Start.AddHours(i);
            await EditAsync(site, post.Id, p => p.Title = $"Title {i}");
            Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        }

        var first = Succeeded(await ListAsync(site, post.Id, limit: 2));
        Assert.Equal([5, 4], first.Items.Select(r => r.Number));
        Assert.All(first.Items, item => Assert.Equal(PostRevisionKind.Draft, item.Kind));
        Assert.NotNull(first.NextCursor);

        var second = Succeeded(await ListAsync(site, post.Id, limit: 2, cursor: first.NextCursor));
        Assert.Equal([3, 2], second.Items.Select(r => r.Number));

        var last = Succeeded(await ListAsync(site, post.Id, limit: 2, cursor: second.NextCursor));
        Assert.Equal([1], last.Items.Select(r => r.Number));
        Assert.Null(last.NextCursor);
        Assert.Equal(Start, last.Items[0].At);
    }

    [Fact]
    public async Task A_post_with_no_history_is_an_empty_page()
    {
        var (site, post) = await SeedPostAsync("prf-empty");

        var page = Succeeded(await ListAsync(site, post.Id));

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task History_of_a_post_this_site_does_not_have_is_not_found()
    {
        var world = await _harness.SeedAsync("prf-list-missing");
        _sites[world.A.Id] = world.A;

        Assert.Equal(PostErrors.PostNotFound, (await ListAsync(world.A.Id, new PostId(Guid.NewGuid()))).Error);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(101, null)]
    [InlineData(null, "not-a-cursor")]
    public async Task A_page_past_the_ceiling_or_from_a_cursor_we_never_made_is_a_validation_error(int? limit, string? cursor)
    {
        var (site, post) = await SeedPostAsync($"prf-list-bad{limit}{cursor?.Length}");

        var result = await ListAsync(site, post.Id, limit, cursor);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task Two_revisions_are_compared_field_by_field_and_block_by_block()
    {
        var (site, post) = await SeedPostAsync("prf-compare");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p =>
        {
            p.Title = "Lime tart";
            p.SetBody(new BlockDocument([new ParagraphBlock([new TextRun("Juice first.", null, false, false)])]));
        });
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        var comparison = Succeeded(await CompareAsync(site, post.Id, first.Id, second.Id));

        Assert.Equal((first.Id, 1, Start), (comparison.From.Revision, comparison.From.Number, comparison.From.At));
        Assert.Equal((second.Id, 2, _clock.Now), (comparison.To.Revision, comparison.To.Number, comparison.To.At));
        var title = comparison.Fields.Single(f => f.Field == PostField.Title);
        Assert.Equal(("Lemon tart", "Lime tart", true), (title.From, title.To, title.Changed));
        Assert.False(comparison.Fields.Single(f => f.Field == PostField.Slug).Changed);
        Assert.Equal(
            [PostBlockChangeKind.Removed, PostBlockChangeKind.Added],
            comparison.Blocks.Select(b => b.Kind));
    }

    // Either side may be the working copy as it stands, which is how history compares a saved version with the post being
    // edited: no revision id, and the time the post was last saved.
    [Fact]
    public async Task A_revision_is_compared_with_the_working_copy()
    {
        var (site, post) = await SeedPostAsync("prf-compare-now");
        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        await EditAsync(site, post.Id, p => p.Excerpt = "Edited since");

        var comparison = Succeeded(await CompareAsync(site, post.Id, saved.Id, null));

        Assert.Equal((null, null), (comparison.To.Revision, comparison.To.Number));
        Assert.Equal((await PostAsync(site, post.Id)).UpdatedAt, comparison.To.At);
        var excerpt = comparison.Fields.Single(f => f.Field == PostField.Excerpt);
        Assert.Equal((post.Excerpt, "Edited since", true), (excerpt.From, excerpt.To, excerpt.Changed));
    }

    [Fact]
    public async Task The_working_copy_compared_with_itself_changes_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-compare-self");

        var comparison = Succeeded(await CompareAsync(site, post.Id, null, null));

        Assert.All(comparison.Fields, field => Assert.False(field.Changed));
        Assert.All(comparison.Blocks, block => Assert.Equal(PostBlockChangeKind.Unchanged, block.Kind));
    }

    // A revision id that is not this post's - another post's on the same site, or none at all - is one answer.
    [Fact]
    public async Task Comparing_a_revision_that_is_not_this_posts_is_not_found()
    {
        var (site, post) = await SeedPostAsync("prf-compare-other");
        var other = PostRows.NewPost(slug: "another-post");
        await _harness.ChangeAsync(site, db => db.Add(other));
        var elsewhere = Succeeded(await SaveAsync(site, other.Id, await VersionAsync(site, other.Id)));

        Assert.Equal(PostErrors.RevisionNotFound, (await CompareAsync(site, post.Id, elsewhere.Id, null)).Error);
        Assert.Equal(PostErrors.RevisionNotFound, (await CompareAsync(site, post.Id, null, Guid.NewGuid())).Error);
    }

    // A restore brings the words back, writes a new draft revision of them, and keeps the words it overwrote first, so
    // history alone is enough to undo it. The address and the status stay where they were.
    [Fact]
    public async Task A_restore_brings_the_words_back_and_keeps_the_ones_it_overwrites()
    {
        var (site, post) = await SeedPostAsync("prf-restore");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p =>
        {
            p.Title = "Lime tart";
            p.Slug = "lime-tart";
            p.Excerpt = "Rewritten";
        });

        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, await VersionAsync(site, post.Id)));

        Assert.True(restored.Changed);
        Assert.Equal((3, _clock.Now), (restored.Number, restored.At));
        var read = await PostAsync(site, post.Id);
        Assert.Equal(("Lemon tart", post.Excerpt), (read.Title, read.Excerpt));
        Assert.Equal(("lime-tart", post.Status, post.FirstPublishedAt), (read.Slug, read.Status, read.FirstPublishedAt));
        Assert.Equal(_clock.Now, read.UpdatedAt);

        // Three revisions: the first save, the words as they stood, and the restored words.
        var history = await RevisionsAsync(site, post.Id);
        Assert.Equal([1, 2, 3], history.Select(r => r.Number));
        Assert.Equal("Lime tart", Title(history[1]));
        Assert.Equal("Lemon tart", Title(history[2]));

        // The answer names the kept revision and carries the post as it now stands, with the version its next save sends.
        Assert.Equal(history[1].Id.Value, restored.Kept);
        Assert.Equal(history[2].Id.Value, restored.Revision);
        Assert.Equal(
            ("Lemon tart", "lime-tart", PostVersion.Write(read.Version)),
            (restored.Current.Title, restored.Current.Slug, restored.Current.Version));
        Assert.Equal(
            (history[2].Id.Value, 3, PostRevisionSaveOutcome.Created),
            (restored.Current.Revision!.Id, restored.Current.Revision.Number, restored.Current.Revision.Outcome));

        // And the kept revision puts the overwriting words back, so the restore can be undone from history alone.
        var undone = Succeeded(await RestoreAsync(site, post.Id, restored.Kept!.Value, await VersionAsync(site, post.Id)));
        Assert.True(undone.Changed);
        Assert.Equal("Lime tart", (await PostAsync(site, post.Id)).Title);
    }

    // When history already holds the words as they stand, there is nothing to keep: the restore writes one revision.
    [Fact]
    public async Task A_restore_keeps_nothing_when_history_already_holds_the_words()
    {
        var (site, post) = await SeedPostAsync("prf-restore-kept");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.Add(PostRevisionRules.CoalescingWindow);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        await SaveAsync(site, post.Id, await VersionAsync(site, post.Id));

        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((true, 3), (restored.Changed, restored.Number));
        var history = await RevisionsAsync(site, post.Id);
        Assert.Equal([1, 2, 3], history.Select(r => r.Number));

        // What it would have kept is already revision 2, so that is the one to go back to.
        Assert.Equal(history[1].Id.Value, restored.Kept);
    }

    // Restoring words the post already holds changes nothing, and adds nothing: the answer names the version asked for.
    [Fact]
    public async Task A_restore_of_words_the_post_already_holds_changes_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-restore-same");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var version = await VersionAsync(site, post.Id);

        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, version));

        Assert.Equal((false, first.Id, 1, Start), (restored.Changed, restored.Revision, restored.Number, restored.At));
        Assert.Null(restored.Kept);
        Assert.Null(restored.Current.Revision);
        Assert.Equal(PostVersion.Write(version), restored.Current.Version);
        Assert.Equal(1, await CountAsync(site, post.Id));
        Assert.Equal(version, await VersionAsync(site, post.Id));
    }

    // A revision whose slug differs restores the words only, so the post's address is never moved by a restore: the
    // address a reader knows changes on purpose, in the editor (POST-007, PP5.15).
    [Fact]
    public async Task A_restore_never_moves_the_posts_address()
    {
        var (site, post) = await SeedPostAsync("prf-restore-slug");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p =>
        {
            p.Slug = "moved-on-purpose";
            p.Title = "Lime tart";
        });

        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, await VersionAsync(site, post.Id)));

        Assert.True(restored.Changed);
        var read = await PostAsync(site, post.Id);
        Assert.Equal(("Lemon tart", "moved-on-purpose"), (read.Title, read.Slug));

        // And the restored revision holds the address as it stands, not the one it came from.
        var history = await RevisionsAsync(site, post.Id);
        Assert.Equal(
            "moved-on-purpose",
            PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, history[^1].Snapshot).Slug);
    }

    // Because a restore moves no address, a revision that differs from the post in nothing but its address has nothing to
    // put back: the post is left alone and history is not grown.
    [Fact]
    public async Task A_restore_of_a_revision_differing_only_in_its_address_changes_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-slug-only");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Slug = "moved-on-purpose");
        var version = await VersionAsync(site, post.Id);

        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, version));

        Assert.Equal((false, first.Id, 1), (restored.Changed, restored.Revision, restored.Number));
        Assert.Equal(1, await CountAsync(site, post.Id));
        Assert.Equal("moved-on-purpose", (await PostAsync(site, post.Id)).Slug);
        Assert.Equal(version, await VersionAsync(site, post.Id));
    }

    [Fact]
    public async Task A_restore_of_a_post_changed_since_the_caller_read_it_is_refused()
    {
        var (site, post) = await SeedPostAsync("prf-restore-stale");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var stale = await VersionAsync(site, post.Id);
        await EditAsync(site, post.Id, p => p.Title = "Changed in another tab");

        var result = await RestoreAsync(site, post.Id, first.Id, stale);

        Assert.Equal(PostErrors.PostChanged, result.Error);
        Assert.Equal("Changed in another tab", (await PostAsync(site, post.Id)).Title);
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    [Fact]
    public async Task A_restore_of_a_revision_that_is_not_this_posts_is_not_found()
    {
        var (site, post) = await SeedPostAsync("prf-restore-missing");

        var result = await RestoreAsync(site, post.Id, Guid.NewGuid(), await VersionAsync(site, post.Id));

        Assert.Equal(PostErrors.RevisionNotFound, result.Error);
        Assert.Equal(0, await CountAsync(site, post.Id));
    }

    // A commit that failed before it reached the server leaves nothing staged and nothing saved.
    [Fact]
    public async Task A_save_whose_commit_failed_leaves_nothing()
    {
        await using var failing = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(new FailingCommit()),
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync("prf-failed");
        var version = await VersionAsync(site, post.Id);

        await using (var scope = failing.In(site))
        {
            await Assert.ThrowsAsync<FailingCommit.Fault>(
                () => Facade(scope).SaveDraftRevisionAsync(new SaveDraftRevisionRequest(post.Id, version), CancellationToken.None));

            Assert.Empty(scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries());
        }

        Assert.Equal(0, await CountAsync(site, post.Id));

        // And a later save freezes revision 1 as if the first had never been tried.
        Assert.Equal(1, Succeeded(await SaveAsync(site, post.Id, version)).Number);
    }

    // A stale version is refused before anything else is decided, so a caller that has not seen the latest words can never
    // be answered "nothing to do" instead: the words being a repeat does not excuse the stale read.
    [Fact]
    public async Task A_stale_version_is_refused_even_when_the_words_are_a_repeat()
    {
        var (site, post) = await SeedPostAsync("prf-stale-repeat");
        Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var stale = await VersionAsync(site, post.Id);
        _clock.Now = Start.AddDays(1);

        // An edit outside the snapshot, so the words are still exactly what the latest revision holds while the version has
        // moved: the stale read is refused all the same, never answered "nothing to do".
        await EditAsync(site, post.Id, p => p.AuthorAccountId = TwoSiteHarness.NewAccount());

        Assert.Equal(PostErrors.PostChanged, (await SaveAsync(site, post.Id, stale)).Error);
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    [Fact]
    public async Task A_stale_version_is_refused_even_inside_the_coalescing_window()
    {
        var (site, post) = await SeedPostAsync("prf-stale-window");
        Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var stale = await VersionAsync(site, post.Id);
        _clock.Now = Start.AddMinutes(1);
        await EditAsync(site, post.Id, p => p.Title = "Typed a little more");

        Assert.Equal(PostErrors.PostChanged, (await SaveAsync(site, post.Id, stale)).Error);
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // Inside the window with the very same words, the words decide: the answer is "unchanged", not "coalesced", because the
    // editor reads the two differently (one means a version is there, the other that this one belongs with it).
    [Fact]
    public async Task A_save_inside_the_window_with_the_very_same_words_is_unchanged_not_coalesced()
    {
        var (site, post) = await SeedPostAsync("prf-same-window");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddMinutes(1);

        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((first.Id, PostRevisionSaveOutcome.Unchanged), (second.Id, second.Outcome));
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // A save that adds nothing leaves nothing tracked either, so no later save in the same scope can flush it.
    [Fact]
    public async Task A_coalesced_save_leaves_nothing_tracked()
    {
        var (site, post) = await SeedPostAsync("prf-tracked");
        Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddMinutes(1);
        await EditAsync(site, post.Id, p => p.Title = "Typed a little more");
        var version = await VersionAsync(site, post.Id);

        await using var scope = _harness.In(site);
        var saved = Succeeded(await Facade(scope).SaveDraftRevisionAsync(
            new SaveDraftRevisionRequest(post.Id, version),
            CancellationToken.None));

        Assert.Equal(PostRevisionSaveOutcome.Coalesced, saved.Outcome);
        Assert.Empty(scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries());
    }

    // A morning of autosaving leaves one revision per window, not one per save: the only brake on history's growth, so the
    // rate is pinned (PP5.6 owes the save route its own rate limit).
    [Fact]
    public async Task A_mornings_autosaves_leave_one_revision_per_window()
    {
        var (site, post) = await SeedPostAsync("prf-morning");
        var typed = 0;

        for (var window = 0; window < 4; window++)
        {
            for (var save = 0; save < 3; save++)
            {
                _clock.Now = Start.Add(PostRevisionRules.CoalescingWindow * window).AddSeconds(save * 10);
                await EditAsync(site, post.Id, p => p.Title = $"Typed {++typed}");
                Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
            }
        }

        Assert.Equal(4, await CountAsync(site, post.Id));
        Assert.Equal([1, 2, 3, 4], (await RevisionsAsync(site, post.Id)).Select(r => r.Number));
        Assert.Equal($"Typed {typed}", (await PostAsync(site, post.Id)).Title);
    }

    // A page that is exactly full is the last page, and says so: a cursor to an empty page is a page the screen would ask
    // for and get nothing from.
    [Fact]
    public async Task A_last_page_that_is_exactly_full_has_no_cursor()
    {
        var (site, post) = await SeedPostAsync("prf-full-page");
        await SaveManyAsync(site, post.Id, 4);

        var first = Succeeded(await ListAsync(site, post.Id, limit: 2));
        var last = Succeeded(await ListAsync(site, post.Id, limit: 2, cursor: first.NextCursor));

        Assert.Equal([4, 3], first.Items.Select(r => r.Number));
        Assert.Equal([2, 1], last.Items.Select(r => r.Number));
        Assert.Null(last.NextCursor);
    }

    [Fact]
    public async Task A_page_with_no_limit_holds_the_default()
    {
        var (site, post) = await SeedPostAsync("prf-default-page");
        await SaveManyAsync(site, post.Id, PostLimits.DefaultRevisionPageSize + 1);

        var first = Succeeded(await ListAsync(site, post.Id));
        var second = Succeeded(await ListAsync(site, post.Id, cursor: first.NextCursor));

        Assert.Equal(PostLimits.DefaultRevisionPageSize, first.Items.Count);
        Assert.NotNull(first.NextCursor);
        Assert.Single(second.Items);
        Assert.Null(second.NextCursor);
    }

    // A cursor names a place in a history, not a post: used on another post it positions that post's own history.
    [Fact]
    public async Task A_cursor_from_another_posts_history_only_positions_this_one()
    {
        var (site, post) = await SeedPostAsync("prf-cursor");
        await SaveManyAsync(site, post.Id, 3);
        var other = PostRows.NewPost(slug: "another-post");
        await _harness.ChangeAsync(site, db => db.Add(other));
        await SaveManyAsync(site, other.Id, 2);
        var page = Succeeded(await ListAsync(site, post.Id, limit: 1));

        var elsewhere = Succeeded(await ListAsync(site, other.Id, cursor: page.NextCursor));

        // The page ended at this post's third version; continued against the other post it positions that post's own
        // history by number, and reaches nothing of this one's.
        Assert.Equal([3], page.Items.Select(r => r.Number));
        Assert.Equal([2, 1], elsewhere.Items.Select(r => r.Number));
    }

    // Both kinds are listed: a blogger sees what was published beside the drafts saved since (PP5.14 writes the published
    // ones).
    [Fact]
    public async Task History_lists_both_kinds()
    {
        var (site, post) = await SeedPostAsync("prf-kinds-list");
        await _harness.ChangeAsync(site, db => db.Add(Planted(post.Id, 1, "{}")));
        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        var page = Succeeded(await ListAsync(site, post.Id));

        Assert.Equal([(saved.Number, PostRevisionKind.Draft), (1, PostRevisionKind.Published)], page.Items.Select(r => (r.Number, r.Kind)));
    }

    // A published revision can be put back, and what it writes is a draft: restoring is editing, never publishing.
    [Fact]
    public async Task A_restore_of_a_published_revision_writes_a_draft()
    {
        var (site, post) = await SeedPostAsync("prf-pub-restore");
        var published = PostSnapshotJson.Write(PostSnapshot.Of(post) with { Title = "As readers saw it" });
        var planted = Planted(post.Id, 1, published.Json);
        await _harness.ChangeAsync(site, db => db.Add(planted));
        _clock.Now = Start.AddDays(1);

        var restored = Succeeded(await RestoreAsync(site, post.Id, planted.Id.Value, await VersionAsync(site, post.Id)));

        Assert.True(restored.Changed);
        Assert.Equal("As readers saw it", (await PostAsync(site, post.Id)).Title);
        Assert.All(
            (await RevisionsAsync(site, post.Id)).Where(r => r.Number > 1),
            revision => Assert.Equal(PostRevisionKind.Draft, revision.Kind));
    }

    // A restore is a save point like any other, so the next few minutes of edits belong with it rather than leaving a row
    // of their own.
    [Fact]
    public async Task A_save_just_after_a_restore_belongs_with_it()
    {
        var (site, post) = await SeedPostAsync("prf-after-restore");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        var restored = Succeeded(await RestoreAsync(site, post.Id, first.Id, await VersionAsync(site, post.Id)));

        _clock.Now = _clock.Now.AddMinutes(1);
        await EditAsync(site, post.Id, p => p.Excerpt = "Typed after restoring");
        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        Assert.Equal((restored.Number, PostRevisionSaveOutcome.Coalesced), (saved.Number, saved.Outcome));
    }

    // When history already holds the words a restore replaces, the restore keeps nothing and names the latest draft as
    // the one to go back to - and a retry of an attempt whose commit landed names the very same draft, even with a
    // published revision numbered after it (PP5.14 writes those), so Undo never puts back what readers were shown.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_restore_names_the_draft_that_already_held_the_words_on_a_retry_too(bool landed)
    {
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: landed ? fault.Configure : _ => { },
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync(landed ? "prf-kept-landed" : "prf-kept-first");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.Add(PostRevisionRules.CoalescingWindow);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        var draft = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var published = PostSnapshotJson.Write(PostSnapshot.Of(post) with { Title = "As readers saw it" });
        await _harness.ChangeAsync(site, db => db.Add(Planted(post.Id, 3, published.Json)));
        _clock.Now = _clock.Now.AddDays(1);

        await using var scope = retrying.In(site);
        var (account, slug) = Caller(site);
        var restored = Succeeded(await Facade(scope).RestoreAsync(
            account,
            slug,
            Restore(post.Id, first.Id, await VersionAsync(site, post.Id)),
            CancellationToken.None));

        Assert.Equal(landed ? 2 : 0, fault.Attempts);
        Assert.Equal((true, 4, draft.Id), (restored.Changed, restored.Number, restored.Kept));
        Assert.Equal([1, 2, 3, 4], (await RevisionsAsync(site, post.Id)).Select(r => r.Number));
    }

    // A restore whose commit landed and lost its answer is retried into its own rows: never a second restore, and never a
    // second pair of revisions.
    [Fact]
    public async Task A_retry_of_a_restore_that_landed_finds_its_own_revisions()
    {
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: fault.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync("prf-restore-landed");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        var version = await VersionAsync(site, post.Id);

        await using var scope = retrying.In(site);
        var (account, slug) = Caller(site);
        var restored = Succeeded(await Facade(scope).RestoreAsync(
            account,
            slug,
            Restore(post.Id, first.Id, version),
            CancellationToken.None));

        Assert.Equal(2, fault.Attempts);
        Assert.True(restored.Changed);
        Assert.Equal(3, restored.Number);
        var history = await RevisionsAsync(site, post.Id);
        Assert.Equal([1, 2, 3], history.Select(r => r.Number));
        Assert.Equal(history[1].Id.Value, restored.Kept);
        Assert.Equal(PostVersion.Write((await PostAsync(site, post.Id)).Version), restored.Current.Version);
        Assert.Equal("Lemon tart", (await PostAsync(site, post.Id)).Title);
        Assert.DoesNotContain(
            scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries<PostRevision>(),
            e => e.State == EntityState.Added);
    }

    // A commit that fails transiently and succeeds on the retry leaves one revision, not two.
    [Fact]
    public async Task A_failed_commit_is_retried_into_one_revision()
    {
        var fault = new PlantedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: fault.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync("prf-transient");
        var version = await VersionAsync(site, post.Id);

        await using var scope = retrying.In(site);
        var saved = Succeeded(await Facade(scope).SaveDraftRevisionAsync(
            new SaveDraftRevisionRequest(post.Id, version),
            CancellationToken.None));

        Assert.Equal(2, fault.Attempts);
        Assert.Equal((1, PostRevisionSaveOutcome.Created), (saved.Number, saved.Outcome));
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // A restore whose commit fails leaves the post's words and its history exactly as they were: it is the one call that
    // writes the post, so a half-applied restore would be the worst of them.
    [Fact]
    public async Task A_restore_whose_commit_failed_leaves_the_post_and_its_history_as_they_were()
    {
        await using var failing = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(new FailingCommit()),
            domainServices: s => s.AddSingleton<IClock>(_clock));
        var (site, post) = await SeedPostAsync("prf-restore-fail");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        var version = await VersionAsync(site, post.Id);

        await using (var scope = failing.In(site))
        {
            var (account, slug) = Caller(site);
            await Assert.ThrowsAsync<FailingCommit.Fault>(
                () => Facade(scope).RestoreAsync(
                    account,
                    slug,
                    Restore(post.Id, first.Id, version),
                    CancellationToken.None));

            Assert.Empty(scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries());
        }

        var read = await PostAsync(site, post.Id);
        Assert.Equal("Lime tart", read.Title);
        Assert.Equal(version, read.Version);
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    [Fact]
    public async Task A_cancelled_restore_leaves_nothing()
    {
        var (site, post) = await SeedPostAsync("prf-restore-cancel");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        var request = Restore(post.Id, first.Id, await VersionAsync(site, post.Id));
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Facade(scope).RestoreAsync(account, slug, request, cancelled.Token));

        Assert.Empty(scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries());
        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    // Restores of one post take the post's lock one after another: the first wins, the rest find a version that has moved
    // and are refused, so two restores never write two pairs of rows or take one number twice.
    [Fact]
    public async Task Restores_at_once_leave_one_restore()
    {
        var (site, post) = await SeedPostAsync("prf-restore-race");
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        var version = await VersionAsync(site, post.Id);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RestoreAsync(site, post.Id, first.Id, version)));

        Assert.Single(results, r => r.IsSuccess && r.Value.Changed);
        Assert.All(results.Where(r => !r.IsSuccess), result => Assert.Equal(PostErrors.PostChanged, result.Error));
        Assert.Equal([1, 2, 3], (await RevisionsAsync(site, post.Id)).Select(r => r.Number));
        Assert.Equal("Lemon tart", (await PostAsync(site, post.Id)).Title);
    }

    // The post's lock is held by a writer, not just by another save: a save started while an edit holds the row waits for
    // it, then reads the moved version and is refused rather than freezing words the caller never saw.
    [Fact]
    public async Task A_save_waits_for_an_edit_holding_the_post_and_then_refuses_the_stale_read()
    {
        var (site, post) = await SeedPostAsync("prf-wait");
        var version = await VersionAsync(site, post.Id);

        await using var holding = _harness.In(site);
        var db = holding.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE [Posts] SET [Title] = N'Edited elsewhere' WHERE [SiteId] = @site AND [Id] = @id",
            new Microsoft.Data.SqlClient.SqlParameter("@site", site.Value),
            new Microsoft.Data.SqlClient.SqlParameter("@id", post.Id.Value));

        var saving = Task.Run(() => SaveAsync(site, post.Id, version));
        await transaction.CommitAsync();

        Assert.Equal(PostErrors.PostChanged, (await saving).Error);
        Assert.Equal(0, await CountAsync(site, post.Id));
    }

    // A post whose stored body is not one this build wrote cannot be frozen, compared, or restored - it is a bug, so it
    // fails loudly rather than being guessed at - but history still lists, so a blogger can still see their versions.
    [Fact]
    public async Task A_post_whose_stored_body_is_not_one_this_build_wrote_fails_loudly()
    {
        var (site, post) = await SeedPostAsync("prf-bad-body");
        var saved = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        await using (var scope = _harness.In(site))
        {
            await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
                "UPDATE [Posts] SET [Body] = @body WHERE [SiteId] = @site AND [Id] = @id",
                new Microsoft.Data.SqlClient.SqlParameter("@body", "[]"),
                new Microsoft.Data.SqlClient.SqlParameter("@site", site.Value),
                new Microsoft.Data.SqlClient.SqlParameter("@id", post.Id.Value));
        }

        var version = await VersionAsync(site, post.Id);

        await Assert.ThrowsAsync<FormatException>(() => SaveAsync(site, post.Id, version));
        await Assert.ThrowsAsync<FormatException>(() => CompareAsync(site, post.Id, saved.Id, null));
        await Assert.ThrowsAsync<FormatException>(() => RestoreAsync(site, post.Id, saved.Id, version));
        Assert.Single(Succeeded(await ListAsync(site, post.Id)).Items);
    }

    // A revision in a format this build never wrote is refused where it has to be read, and listed where it does not: a
    // format bump keeps history openable only if its reader keeps every older arm (PostSnapshotJson).
    [Fact]
    public async Task A_revision_from_a_format_this_build_never_wrote_is_refused_by_compare_and_restore()
    {
        var (site, post) = await SeedPostAsync("prf-format");
        var planted = Planted(post.Id, 1, "{}", PostRevisionKind.Draft, PostSnapshotJson.PublishedVersion + 1);
        await _harness.ChangeAsync(site, db => db.Add(planted));
        var version = await VersionAsync(site, post.Id);

        await Assert.ThrowsAsync<NotSupportedException>(() => CompareAsync(site, post.Id, planted.Id.Value, null));
        await Assert.ThrowsAsync<NotSupportedException>(() => RestoreAsync(site, post.Id, planted.Id.Value, version));

        var page = Succeeded(await ListAsync(site, post.Id));
        Assert.Equal([1], page.Items.Select(r => r.Number));
    }

    // A post holding every block and mark is compared block by block: one block edited is one block gone and one arrived,
    // and every other block is reported unchanged.
    [Fact]
    public async Task Two_revisions_of_a_post_with_every_block_are_compared()
    {
        var (site, post) = await SeedPostAsync("prf-every-block");
        var blocks = PostRows.EveryBlock().Blocks;
        await EditAsync(site, post.Id, p => p.SetBody(new BlockDocument(blocks)));
        var first = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));
        _clock.Now = Start.AddDays(1);
        await EditAsync(
            site,
            post.Id,
            p => p.SetBody(new BlockDocument([new HeadingBlock(3, "A new heading"), .. blocks.Skip(1)])));
        var second = Succeeded(await SaveAsync(site, post.Id, await VersionAsync(site, post.Id)));

        var comparison = Succeeded(await CompareAsync(site, post.Id, first.Id, second.Id));

        Assert.Equal(blocks.Count + 1, comparison.Blocks.Count);
        Assert.Equal(
            [PostBlockChangeKind.Removed, PostBlockChangeKind.Added],
            comparison.Blocks.Where(b => b.Kind != PostBlockChangeKind.Unchanged).Select(b => b.Kind));
        Assert.All(comparison.Fields, field => Assert.False(field.Changed));
    }

    // One revision per window, as a blogger typing would leave them.
    private async Task SaveManyAsync(SiteId site, PostId post, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _clock.Now = Start.Add(PostRevisionRules.CoalescingWindow * i);
            await EditAsync(site, post, p => p.Title = $"Title {i}");
            Succeeded(await SaveAsync(site, post, await VersionAsync(site, post)));
        }
    }

    // History a save did not write: a published revision as PP5.14 will write one, or a snapshot in a format this build
    // never wrote, as a later format bump would leave behind.
    private static PostRevision Planted(
        PostId post,
        int number,
        string snapshot,
        PostRevisionKind kind = PostRevisionKind.Published,
        int snapshotVersion = PostSnapshotJson.CurrentVersion) => new()
        {
            Id = new PostRevisionId(Guid.NewGuid()),
            PostId = post,
            Number = number,
            Kind = kind,
            SnapshotVersion = snapshotVersion,
            Snapshot = snapshot,
            ContentHash = SHA256.HashData(Encoding.UTF8.GetBytes(snapshot)),
            CreatedAt = Start,
        };

    // tenancy.md rule 2: with no site entered, a site-owned query throws rather than answer. Every one of the four calls
    // reads the post first, so none of them can answer on no site - and a call that one day read something before the post
    // would fail here.
    [Fact]
    public async Task Every_call_throws_when_no_site_has_been_entered()
    {
        var (site, post) = await SeedPostAsync("prf-nosite");
        var version = await VersionAsync(site, post.Id);
        var saved = Succeeded(await SaveAsync(site, post.Id, version));

        await using var scope = _harness.Scope();
        var facade = Facade(scope);
        var (account, slug) = Caller(site);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => facade.SaveDraftRevisionAsync(new SaveDraftRevisionRequest(post.Id, version), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => facade.ListAsync(account, slug, new ListPostRevisionsRequest(post.Id), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => facade.CompareAsync(
                account,
                slug,
                new ComparePostRevisionsRequest(post.Id, Revision(saved.Id), null),
                CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => facade.RestoreAsync(account, slug, Restore(post.Id, saved.Id, version), CancellationToken.None));

        Assert.Equal(1, await CountAsync(site, post.Id));
    }

    private static string Title(PostRevision revision) =>
        PostSnapshotJson.Read(revision.SnapshotVersion, revision.Snapshot).Title;

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<Result<PostRevisionSaved>> SaveAsync(SiteId site, PostId post, byte[]? version)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).SaveDraftRevisionAsync(new SaveDraftRevisionRequest(post, version), CancellationToken.None);
    }

    private async Task<Result<PostRevisionPage>> ListAsync(SiteId site, PostId post, int? limit = null, string? cursor = null)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return await Facade(scope).ListAsync(account, slug, new ListPostRevisionsRequest(post, limit, cursor), CancellationToken.None);
    }

    private async Task<Result<PostRevisionComparison>> CompareAsync(SiteId site, PostId post, Guid? from, Guid? to)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return await Facade(scope).CompareAsync(
            account,
            slug,
            new ComparePostRevisionsRequest(post, Revision(from), Revision(to)),
            CancellationToken.None);
    }

    private async Task<Result<PostRevisionRestored>> RestoreAsync(SiteId site, PostId post, Guid revision, byte[]? version)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return await Facade(scope).RestoreAsync(account, slug, Restore(post, revision, version), CancellationToken.None);
    }

    // The site's owner, who reaches every post; who else may is PostRevisionsAccessTests'.
    private (AccountId Account, string Slug) Caller(SiteId site) => (_sites[site].Owner, _sites[site].Slug);

    private static PostRevisionId? Revision(Guid? id) => id is { } value ? new PostRevisionId(value) : null;

    private static RestorePostRevisionRequest Restore(PostId post, Guid revision, byte[]? version) =>
        new(post, new PostRevisionId(revision), version is null ? null : PostVersion.Write(version));

    private static IPostRevisionsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>();

    private async Task<(SiteId Site, Post Post)> SeedPostAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        _sites[world.A.Id] = world.A;
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        return (world.A.Id, post);
    }

    // An edit as PP5.6 owes it: the post's row moves, so its version moves with every change.
    private async Task EditAsync(SiteId site, PostId post, Action<Post> edit) =>
        await _harness.ChangeAsync(site, db =>
        {
            var row = db.Set<Post>().Single(p => p.Id == post);
            edit(row);
            row.UpdatedAt = _clock.Now;
        });

    private async Task<byte[]> VersionAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .Where(p => p.Id == post).Select(p => p.Version).SingleAsync();
    }

    private async Task<Post> PostAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<PostRevision> RevisionAsync(SiteId site, Guid id)
    {
        await using var scope = _harness.In(site);
        var revision = new PostRevisionId(id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().SingleAsync(r => r.Id == revision);
    }

    private async Task<IReadOnlyList<PostRevision>> RevisionsAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == post).OrderBy(r => r.Number).ToListAsync();
    }

    private async Task<int> CountAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .CountAsync(r => r.PostId == post);
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }

    // A commit that always fails, before it reaches the server, with no retry strategy to try again.
    private sealed class FailingCommit : Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult> TransactionCommittingAsync(
            System.Data.Common.DbTransaction transaction,
            Microsoft.EntityFrameworkCore.Diagnostics.TransactionEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            throw new Fault();

        public sealed class Fault() : Exception("A commit that failed before it reached the server.");
    }
}
