using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.4 (POST-003, PNFR-007): the rules a save, a coalesced save, and a restore are decided by, on their own. Pure: each is
// a function of what was read, the snapshot's bytes, and the time it was read at.
public sealed class PostRevisionRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    // The editor autosaves within two seconds of a pause (PNFR-007), so without a window a morning's typing would leave a
    // thousand revisions. Five minutes of continuous writing leaves one.
    [Fact]
    public void The_coalescing_window_is_five_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), PostRevisionRules.CoalescingWindow);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(301, false)]
    [InlineData(3600, false)]
    public void A_save_belongs_with_the_last_revision_until_the_window_has_passed(int seconds, bool belongs)
    {
        Assert.Equal(belongs, PostRevisionRules.BelongsWith(Now, Now.AddSeconds(seconds)));
    }

    // A clock that has gone backwards reads as "belongs with it", so no revision is ever dated before the one it follows.
    [Fact]
    public void A_clock_that_went_backwards_never_writes_a_revision_out_of_order()
    {
        Assert.True(PostRevisionRules.BelongsWith(Now, Now.AddHours(-3)));
    }

    // The same instant read in another offset is the same instant.
    [Fact]
    public void The_window_is_measured_as_instants_not_wall_clocks()
    {
        var elsewhere = Now.ToOffset(TimeSpan.FromHours(-6));

        Assert.True(PostRevisionRules.BelongsWith(elsewhere, Now.AddMinutes(1)));
        Assert.False(PostRevisionRules.BelongsWith(elsewhere, Now.AddMinutes(6)));
    }

    [Fact]
    public void A_post_changed_since_the_caller_read_it_is_not_current()
    {
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];

        Assert.True(PostRevisionRules.IsCurrent(version, [1, 2, 3, 4, 5, 6, 7, 8]));
        Assert.False(PostRevisionRules.IsCurrent(version, [1, 2, 3, 4, 5, 6, 7, 9]));
    }

    // A version of the wrong length is no version: a caller that sends none, or something else, is refused rather than
    // compared.
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(9)]
    public void A_version_is_eight_bytes_or_nothing(int length)
    {
        Assert.Equal(8, PostRevisionRules.VersionLength);
        Assert.False(PostRevisionRules.IsCurrent(new byte[length], [0, 0, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void The_same_bytes_are_a_repeat_and_nothing_else_is()
    {
        byte[] hash = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

        Assert.True(PostRevisionRules.IsRepeat(hash, [.. hash]));
        Assert.False(PostRevisionRules.IsRepeat(hash, [.. hash.Take(31), 99]));
        Assert.False(PostRevisionRules.IsRepeat([], hash));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(1, 2)]
    [InlineData(41, 42)]
    public void Numbers_run_from_one_and_count_both_kinds(int? latest, int next)
    {
        Assert.Equal(next, PostRevisionRules.NextNumber(latest));
    }

    [Fact]
    public void A_number_past_what_an_int_holds_throws_rather_than_wrap()
    {
        Assert.Throws<OverflowException>(() => PostRevisionRules.NextNumber(int.MaxValue));
    }

    [Fact]
    public void A_new_revision_carries_the_snapshot_its_hash_and_the_format_it_is_written_in()
    {
        var post = new PostId(Guid.NewGuid());
        var id = new PostRevisionId(Guid.NewGuid());
        var document = PostSnapshotJson.Write(Snapshot("Lemon tart", "lemon-tart"));

        var revision = PostRevisionRules.NewRevision(id, post, 7, PostRevisionKind.Draft, document, Now);

        Assert.Equal((id, post, 7, PostRevisionKind.Draft), (revision.Id, revision.PostId, revision.Number, revision.Kind));
        Assert.Equal(PostSnapshotJson.CurrentVersion, revision.SnapshotVersion);
        Assert.Equal((document.Json, document.Hash, Now), (revision.Snapshot, revision.ContentHash, revision.CreatedAt));
    }

    // A restore brings back the words under the post's own id and its address as it stands: changing a published post's
    // slug leaves a 301 behind (POST-007, PP5.15), so the address is only ever moved on purpose, in the editor.
    [Fact]
    public void A_restore_keeps_the_posts_own_address_and_id()
    {
        var current = Snapshot("Lime tart", "lime-tart-2") with { Excerpt = "As it stands" };
        var wanted = Snapshot("Lemon tart", "lemon-tart") with { Id = new PostId(Guid.NewGuid()), Excerpt = "As it was" };

        var restored = PostRevisionRules.Restored(current, wanted);

        Assert.Equal((current.Id, current.Slug), (restored.Id, restored.Slug));
        Assert.Equal(("Lemon tart", "As it was"), (restored.Title, restored.Excerpt));
    }

    // What a restore writes into the working copy, and what it leaves alone: the status, the schedule, the author, the
    // publish date, and the slug are where the post stands, not what it said.
    [Fact]
    public void Applying_a_snapshot_writes_the_words_and_leaves_where_the_post_stands()
    {
        var post = PostRows.NewPost(slug: "lime-tart");
        var (status, scheduled, firstPublished, author, created) =
            (post.Status, post.ScheduledAt, post.FirstPublishedAt, post.AuthorAccountId, post.CreatedAt);
        var snapshot = PostRevisionRules.Restored(PostSnapshot.Of(post), Snapshot("Lemon tart", "lemon-tart"));

        PostRevisionRules.Apply(snapshot, post, Now);

        Assert.Equal(("Lemon tart", "lime-tart"), (post.Title, post.Slug));
        Assert.Equal((snapshot.Excerpt, snapshot.SeoTitle, snapshot.MetaDescription, snapshot.CanonicalUrl),
            (post.Excerpt, post.SeoTitle, post.MetaDescription, post.CanonicalUrl));
        Assert.Equal(BlockDocumentJson.Write(snapshot.Body), post.Body);
        Assert.Equal((status, scheduled, firstPublished, author, created),
            (post.Status, post.ScheduledAt, post.FirstPublishedAt, post.AuthorAccountId, post.CreatedAt));
        Assert.Equal(Now, post.UpdatedAt);
    }

    // The body is written through the post's own setter, so what is stored is the canonical form like every other save -
    // and a snapshot of the post afterwards is the snapshot that was applied.
    [Fact]
    public void A_post_a_snapshot_was_applied_to_freezes_to_the_same_bytes()
    {
        var post = PostRows.NewPost();
        var snapshot = PostRevisionRules.Restored(
            PostSnapshot.Of(post),
            Snapshot("Lemon tart", "x") with { Body = PostRows.EveryBlock() });

        PostRevisionRules.Apply(snapshot, post, Now);

        Assert.Equal(PostSnapshotJson.Write(snapshot).Hash, PostSnapshotJson.Write(PostSnapshot.Of(post)).Hash);
    }

    [Fact]
    public void A_cursor_names_the_revision_a_page_ended_at_and_nothing_else_is_a_cursor()
    {
        Assert.True(PostRevisionCursor.TryRead(PostRevisionCursor.After(42), out var number));
        Assert.Equal(42, number);
        Assert.Equal((20, 100), (PostRevisionCursor.DefaultLimit, PostRevisionCursor.MaxLimit));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-cursor")]
    [InlineData("AAAAAA")]
    [InlineData("AAAAAA==")]
    [InlineData("/////w")]
    [InlineData(null)]
    public void Anything_else_is_not_a_cursor(string? cursor)
    {
        Assert.False(PostRevisionCursor.TryRead(cursor, out _));
    }

    // A cursor at a number no revision can have is not a cursor: numbers run from one.
    [Fact]
    public void A_cursor_at_a_number_no_revision_has_is_refused()
    {
        Assert.False(PostRevisionCursor.TryRead(PostRevisionCursor.After(0), out _));
        Assert.False(PostRevisionCursor.TryRead(PostRevisionCursor.After(-1), out _));
    }

    private static PostSnapshot Snapshot(string title, string slug) => new(
        new PostId(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7")),
        title,
        slug,
        "An excerpt",
        "An SEO title",
        "A meta description",
        "https://example.com/elsewhere/",
        new BlockDocument([new ParagraphBlock([new TextRun(title, null, false, false)])]));
}
