using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.6 (POST-004, SITE-010): the pure rules of editing a post. Who reaches a post, who may move a byline, what a save
// writes and what it never writes, and the order a post's words are filed in.
public sealed class PostEditorTests
{
    private static readonly AccountId Caller = new(Guid.NewGuid());
    private static readonly AccountId Someone = new(Guid.NewGuid());
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(SiteRole.Owner)]
    [InlineData(SiteRole.Editor)]
    public void An_owner_or_editor_reaches_every_post(SiteRole role)
    {
        Assert.True(PostEditor.Reaches(role, Caller, Caller));
        Assert.True(PostEditor.Reaches(role, Caller, Someone));
        Assert.True(PostEditor.Reaches(role, Caller, null));
        Assert.True(PostEditor.MayNameAuthor(role));
    }

    // An Author reaches the posts they are the author of and nothing else - a post with no author included, which is the
    // publishing API's or an import's until someone is chosen.
    [Fact]
    public void An_author_reaches_only_their_own()
    {
        Assert.True(PostEditor.Reaches(SiteRole.Author, Caller, Caller));
        Assert.False(PostEditor.Reaches(SiteRole.Author, Caller, Someone));
        Assert.False(PostEditor.Reaches(SiteRole.Author, Caller, null));
        Assert.False(PostEditor.MayNameAuthor(SiteRole.Author));
    }

    [Theory]
    [InlineData(SiteRole.Owner)]
    [InlineData(SiteRole.Editor)]
    public void An_owner_or_editor_settles_the_byline_on_whoever_was_sent(SiteRole role)
    {
        Assert.True(PostEditor.TrySettleAuthor(role, Caller, current: Caller, wanted: Someone, creating: false, out var named));
        Assert.Equal(Someone, named);

        // And on nobody, which is a post with no byline.
        Assert.True(PostEditor.TrySettleAuthor(role, Caller, current: Caller, wanted: null, creating: false, out var cleared));
        Assert.Null(cleared);
    }

    // An Author's save leaves the byline where it is: sending their own id and sending nothing are the same save, and a
    // post they are creating becomes theirs.
    [Fact]
    public void An_authors_save_leaves_the_byline_as_it_stands()
    {
        Assert.True(PostEditor.TrySettleAuthor(SiteRole.Author, Caller, current: Caller, wanted: Caller, creating: false, out var kept));
        Assert.Equal(Caller, kept);

        Assert.True(PostEditor.TrySettleAuthor(SiteRole.Author, Caller, current: Caller, wanted: null, creating: false, out var unsent));
        Assert.Equal(Caller, unsent);
    }

    [Fact]
    public void An_author_may_not_move_a_byline_to_anyone_else()
    {
        Assert.False(PostEditor.TrySettleAuthor(SiteRole.Author, Caller, current: Caller, wanted: Someone, creating: false, out var refused));
        Assert.Null(refused);

        Assert.False(PostEditor.TrySettleAuthor(SiteRole.Author, Caller, current: null, wanted: Someone, creating: true, out _));
    }

    // A post somebody writes is theirs, whatever their role: nobody makes one meaning it to carry no byline. Naming
    // somebody else is still only an owner's or an editor's.
    [Theory]
    [InlineData(SiteRole.Owner)]
    [InlineData(SiteRole.Editor)]
    [InlineData(SiteRole.Author)]
    public void A_new_post_is_the_callers_unless_a_byline_was_sent(SiteRole role)
    {
        Assert.True(PostEditor.TrySettleAuthor(role, Caller, current: null, wanted: null, creating: true, out var made));
        Assert.Equal(Caller, made);

        Assert.Equal(
            role is SiteRole.Author ? null : Someone,
            PostEditor.TrySettleAuthor(role, Caller, current: null, wanted: Someone, creating: true, out var given)
                ? given
                : null);
    }

    // Everything a save writes, and nothing it does not: where a post stands with its readers is publishing's alone
    // (PP5.14, PP5.16), and so is the day it was deleted (PP5.6's own routes).
    [Fact]
    public void A_save_writes_the_words_and_never_where_the_post_stands()
    {
        var post = PostRows.NewPost();
        var scheduled = post.ScheduledAt;
        var firstPublished = post.FirstPublishedAt;
        post.DeletedAt = Now;
        var edit = Edit(author: Someone);

        PostEditor.Apply(post, edit, "rhubarb-crumble", Now);

        Assert.Equal(
            ("Rhubarb crumble", "rhubarb-crumble", "A crumble.", (AccountId?)Someone, "Rhubarb", "Crumble.", "https://example.com/r/"),
            (post.Title, post.Slug, post.Excerpt, post.AuthorAccountId, post.SeoTitle, post.MetaDescription, post.CanonicalUrl));
        Assert.Equal(Now, post.UpdatedAt);
        Assert.Equal(PostRows.Created, post.CreatedAt);
        Assert.Equal(PostStatus.Published, post.Status);
        Assert.Equal(scheduled, post.ScheduledAt);
        Assert.Equal(firstPublished, post.FirstPublishedAt);
        Assert.Equal(Now, post.DeletedAt);
    }

    // The body is written through the post's own setter, so what is stored is the canonical form and nothing else.
    [Fact]
    public void A_save_stores_the_canonical_body()
    {
        var post = PostRows.NewDraft();
        var body = PostRows.EveryBlock();

        PostEditor.Apply(post, Edit() with { Body = body }, "every-block", Now);

        Assert.Equal(BlockDocumentJson.Write(body), post.Body);
    }

    // Positions are counted apart for the two kinds, because the kind is the word's and not the row's (PP5.5).
    [Fact]
    public void A_posts_words_are_filed_in_the_order_they_were_chosen_per_kind()
    {
        var post = new PostId(Guid.NewGuid());
        var categories = NewTerms(2);
        var tags = NewTerms(3);

        var rows = PostEditor.Filing(post, Edit() with { Categories = categories, Tags = tags });

        Assert.All(rows, row => Assert.Equal(post, row.PostId));
        Assert.Equal(
            [(categories[0], 0), (categories[1], 1), (tags[0], 0), (tags[1], 1), (tags[2], 2)],
            rows.Select(r => (r.PostTermId, r.Position)));
    }

    [Fact]
    public void A_post_filed_under_nothing_has_no_rows() => Assert.Empty(PostEditor.Filing(new PostId(Guid.NewGuid()), Edit()));

    // An id that is not one of the site's words of that kind is refused at its own place in the list, with one message,
    // so the id says nothing about whose word it is or whether it exists at all.
    [Fact]
    public void A_word_that_is_not_the_sites_is_refused_at_its_place_in_the_list()
    {
        var categories = NewTerms(3);
        var tags = NewTerms(2);
        var edit = Edit() with { Categories = categories, Tags = tags };

        var errors = PostEditor.UnknownTerms(
            edit,
            new HashSet<PostTermId> { categories[0], categories[2] },
            new HashSet<PostTermId> { tags[1] },
            "content.");

        Assert.Equal(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["content.categoryIds[1]"] = [PostMessages.UnknownCategory],
                ["content.tagIds[0]"] = [PostMessages.UnknownTag],
            },
            errors);
    }

    [Fact]
    public void Every_word_the_site_holds_is_no_error()
    {
        var categories = NewTerms(2);
        var edit = Edit() with { Categories = categories };

        Assert.Empty(PostEditor.UnknownTerms(edit, categories.ToHashSet(), new HashSet<PostTermId>(), "content."));
    }

    // PP5.21: a put-back writes the address it settled on and takes the post out of the trash, and says whether the post
    // moved - which is what decides the revision it owes. Nothing else of the post is touched, its place in the list
    // (UpdatedAt) included, because putting back is not an edit.
    [Theory]
    [InlineData("lemon-tart", false)]
    [InlineData("lemon-tart-2", true)]
    public void A_put_back_writes_its_address_and_says_whether_the_post_moved(string slug, bool moved)
    {
        var post = PostRows.NewPost(slug: "lemon-tart");
        post.DeletedAt = PostRows.Published;
        var before = (post.Title, post.AuthorAccountId, post.Status, post.UpdatedAt, post.ReviewState);

        Assert.Equal(moved, PostEditor.PutBack(post, slug));

        Assert.Equal((slug, (DateTimeOffset?)null), (post.Slug, post.DeletedAt));
        Assert.Equal(before, (post.Title, post.AuthorAccountId, post.Status, post.UpdatedAt, post.ReviewState));
    }

    private static List<PostTermId> NewTerms(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => new PostTermId(Guid.NewGuid()))];

    private static PostEdit Edit(AccountId? author = null) => new(
        "Rhubarb crumble",
        null,
        "A crumble.",
        new BlockDocument([new ParagraphBlock([new TextRun("Rhubarb, sugar, butter.", null, false, false)])]),
        author,
        "Rhubarb",
        "Crumble.",
        "https://example.com/r/",
        PostImages.None,
        [],
        []);
}
