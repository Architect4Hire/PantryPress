using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.15 (POST-007): the two pure rules a publish decides by. Where the post's redirects go - one from the address readers
// were last shown when the post moves away from it, none any longer from the address it takes back - and whether a publish
// shows readers a material change, which moves its "Updated on" date: its title, summary, body, or a card's recipe, and
// nothing else.
public sealed class PostRedirectsTests
{
    [Fact]
    public void A_first_publish_has_nowhere_it_was_before()
    {
        Assert.True(PostRedirects.Plan(previousSlug: null, "lemon-tart", []).IsEmpty);
    }

    [Fact]
    public void A_publish_at_the_same_address_leaves_nothing()
    {
        Assert.True(PostRedirects.Plan("lemon-tart", "lemon-tart", []).IsEmpty);
    }

    [Fact]
    public void A_move_leaves_a_redirect_from_where_readers_last_saw_it()
    {
        Assert.Equal(new PostRedirectPlan("lemon-tart", null), PostRedirects.Plan("lemon-tart", "lemon-pie", []));
    }

    // a, then b, then c: the redirect from a stays, and one from b joins it; both lead to the post itself.
    [Fact]
    public void A_second_move_adds_a_redirect_and_keeps_the_first()
    {
        Assert.Equal(new PostRedirectPlan("lemon-pie", null), PostRedirects.Plan("lemon-pie", "lemon-cake", ["lemon-tart"]));
    }

    // a, then b, then a again: the post answers at a itself, so its redirect from there goes, and one from b is made.
    [Fact]
    public void Coming_back_to_an_address_takes_its_redirect_away()
    {
        Assert.Equal(new PostRedirectPlan("lemon-pie", "lemon-tart"), PostRedirects.Plan("lemon-pie", "lemon-tart", ["lemon-tart"]));
    }

    // A redirect the post already has is never made twice: one row per post and address.
    [Fact]
    public void A_redirect_already_there_is_not_made_again()
    {
        Assert.True(PostRedirects.Plan("lemon-tart", "lemon-pie", ["lemon-tart"]).IsEmpty);
    }

    // Addresses compare as the column does, byte for byte (Latin1_General_100_BIN2).
    [Fact]
    public void Addresses_compare_exactly()
    {
        Assert.Equal(new PostRedirectPlan("lemon-tart", null), PostRedirects.Plan("lemon-tart", "lemon-tart-2", ["lemon-tart-2x"]));
    }

    [Fact]
    public void A_first_publish_is_never_a_material_change()
    {
        Assert.False(PostPublishing.IsMaterial(null, Snapshot()));
    }

    [Fact]
    public void The_same_snapshot_is_no_change()
    {
        Assert.False(PostPublishing.IsMaterial(Snapshot(), Snapshot()));
    }

    // What a reader reads on the post's page.
    [Theory]
    [InlineData("title")]
    [InlineData("excerpt")]
    [InlineData("excerpt-removed")]
    [InlineData("body")]
    [InlineData("recipe-revision")]
    [InlineData("recipe-added")]
    public void A_change_readers_read_is_material(string change)
    {
        var before = Snapshot();
        var after = change switch
        {
            "title" => Snapshot(words: w => w with { Title = "Lemon tart, better" }),
            "excerpt" => Snapshot(words: w => w with { Excerpt = "Sharper." }),
            "excerpt-removed" => Snapshot(words: w => w with { Excerpt = null }),
            "body" => Snapshot(words: w => w with { Body = Body("Zest first, then juice, then sugar.") }),
            "recipe-revision" => Snapshot(recipes: [new PublishedRecipe(RecipeA, Guid.Parse("00000000-0000-4000-8000-00000000000b"))]),
            "recipe-added" => Snapshot(recipes: [new PublishedRecipe(RecipeA, RevisionA), new PublishedRecipe(RecipeB, RevisionA)]),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        Assert.True(PostPublishing.IsMaterial(before, after));
    }

    // What a reader does not read on the page: the address, the search result's words, the canonical address, the filing;
    // and (PP6.1b, owner-approved) the featured and pinnable images, set, changed, re-worded, or taken away.
    [Theory]
    [InlineData("featured-image")]
    [InlineData("featured-words")]
    [InlineData("pinnable-image")]
    [InlineData("images-removed")]
    [InlineData("slug")]
    [InlineData("seo-title")]
    [InlineData("meta-description")]
    [InlineData("canonical-url")]
    [InlineData("categories")]
    [InlineData("tags")]
    public void A_change_readers_do_not_read_is_not_material(string change)
    {
        var pictured = new PostImages(new PostImage(RecipeA, "A slice"), new PostImage(RevisionA, "Pin it"));
        var before = change == "images-removed" ? Snapshot() with { Images = pictured } : Snapshot();
        var term = new PostTermRef(Guid.Parse("00000000-0000-4000-8000-0000000000c1"), "Desserts", "desserts");
        var after = change switch
        {
            "featured-image" => Snapshot() with { Images = pictured with { Pinnable = null } },
            "featured-words" => before with { Images = new PostImages(new PostImage(RecipeA, "A whole tart"), null) },
            "pinnable-image" => Snapshot() with { Images = pictured with { Featured = null } },
            "images-removed" => Snapshot(),
            "slug" => Snapshot(words: w => w with { Slug = "lemon-pie" }),
            "seo-title" => Snapshot(words: w => w with { SeoTitle = "The best lemon tart" }),
            "meta-description" => Snapshot(words: w => w with { MetaDescription = "Better." }),
            "canonical-url" => Snapshot(words: w => w with { CanonicalUrl = "https://example.com/elsewhere/" }),
            "categories" => Snapshot(categories: [term]),
            "tags" => Snapshot(tags: [term]),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        Assert.False(PostPublishing.IsMaterial(before, after));
    }

    // A post's "Updated on" date moves only when a publish is material, and its first published date never does.
    [Fact]
    public void Publishing_sets_the_updated_on_date_only_when_material()
    {
        var post = PostRows.NewPost();
        var later = PostRows.Published.AddDays(3);

        PostPublishing.Publish(post, later, material: false);
        Assert.Null(post.UpdatedOn);

        PostPublishing.Publish(post, later, material: true);
        Assert.Equal((later, PostRows.Published), (post.UpdatedOn!.Value, post.FirstPublishedAt!.Value));

        PostPublishing.Publish(post, later.AddDays(1), material: false);
        Assert.Equal(later, post.UpdatedOn);
    }

    private static readonly Guid RecipeA = Guid.Parse("00000000-0000-4000-8000-0000000000a1");
    private static readonly Guid RecipeB = Guid.Parse("00000000-0000-4000-8000-0000000000a2");
    private static readonly Guid RevisionA = Guid.Parse("00000000-0000-4000-8000-00000000000a");

    private static BlockDocument Body(string text) => new([new ParagraphBlock([new TextRun(text, null, false, false)])]);

    private static PublishedPostSnapshot Snapshot(
        Func<PostSnapshot, PostSnapshot>? words = null,
        IReadOnlyList<PostTermRef>? categories = null,
        IReadOnlyList<PostTermRef>? tags = null,
        IReadOnlyList<PublishedRecipe>? recipes = null)
    {
        var post = new PostSnapshot(
            new PostId(Guid.Parse("00000000-0000-4000-8000-000000000001")),
            "Lemon tart",
            "lemon-tart",
            "Sharp and silky.",
            "Lemon tart with a crisp shell",
            "How to make a sharp, silky lemon tart.",
            null,
            Body("Zest first, then juice."));
        return new PublishedPostSnapshot(
            words is null ? post : words(post),
            categories ?? [],
            tags ?? [],
            recipes ?? [new PublishedRecipe(RecipeA, RevisionA)],
            [],
            PostImages.None);
    }
}
