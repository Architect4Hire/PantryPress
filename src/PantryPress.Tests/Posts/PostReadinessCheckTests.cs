using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.13 (POST-006, ACCT-001, MED-003, RCP-008): the readiness check is pure and deterministic. A post with everything in
// place says nothing; each item is found alone, where it is, with its severity; and items come blocking first, then in the
// codes' fixed order, then in the order a reader meets them.
public sealed class PostReadinessCheckTests
{
    private static readonly AccountId Writer = new(Guid.NewGuid());

    [Fact]
    public void A_post_with_everything_in_place_says_nothing()
    {
        var recipe = Recipe(Guid.NewGuid());
        var body = Body(Paragraph("Zest first."), Image("Lemon tart, sliced"), new RecipeCardBlock(recipe.Id.Value));
        var input = Ready(body) with { Recipes = [recipe] };

        Assert.Empty(PostReadinessCheck.Check(input));
    }

    [Fact]
    public void An_unconfirmed_email_address_blocks_and_points_at_nothing_in_the_post()
    {
        var item = Assert.Single(PostReadinessCheck.Check(Ready() with { EmailConfirmed = false }));

        Assert.Equal(PostReadinessCode.EmailNotVerified, item.Code);
        Assert.Equal(PostReadinessSeverity.Blocking, item.Severity);
        Assert.Null(item.Path);
        Assert.Equal(PostReadinessMessages.EmailNotVerified, item.Message);
    }

    // PP8 grows the list of words the blog's own pages keep, so a post saved before can hold one.
    [Fact]
    public void A_web_address_the_blogs_own_pages_keep_blocks_at_the_slug()
    {
        var reserved = ReservedPostSlugs.All.First();

        var item = Assert.Single(PostReadinessCheck.Check(Ready() with { Slug = reserved }));

        Assert.Equal(PostReadinessCode.SlugReserved, item.Code);
        Assert.Equal(PostReadinessSeverity.Blocking, item.Severity);
        Assert.Equal("slug", item.Path);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("excerpt")]
    [InlineData("seoTitle")]
    [InlineData("metaDescription")]
    public void A_placeholder_left_in_a_field_blocks_at_that_field(string field)
    {
        const string Left = "Hello from [[your name]]";
        var input = field switch
        {
            "title" => Ready() with { Title = Left },
            "excerpt" => Ready() with { Excerpt = Left },
            "seoTitle" => Ready() with { SeoTitle = Left },
            _ => Ready() with { MetaDescription = Left },
        };

        var item = Assert.Single(PostReadinessCheck.Check(input));

        Assert.Equal(PostReadinessCode.PlaceholderLeft, item.Code);
        Assert.Equal(PostReadinessSeverity.Blocking, item.Severity);
        Assert.Equal(field, item.Path);
    }

    // Every place in a body a reader reads words, each named by the JSON path a save's field error would use, so the
    // editor can take the blogger to the block.
    [Fact]
    public void A_placeholder_left_in_the_body_blocks_at_each_block_that_holds_one()
    {
        var body = Body(
            new ParagraphBlock([Run("Made by [["), Run("your name", bold: true), Run("]].")]),
            new HeadingBlock(2, "About [[the blog]]"),
            new BulletListBlock([
                new ListItem(Paragraph("Fine"), new BulletListBlock([new ListItem(Paragraph("[[a tip]]"), null)])),
            ]),
            new QuoteBlock([Paragraph("Fine"), Paragraph("[[a saying]]")]),
            new CalloutBlock(CalloutKind.Tip, [Paragraph("[[your tip]]")]),
            Image("[[describe this photo]]"),
            new GalleryBlock([new BlockImage(Guid.NewGuid(), "Fine"), new BlockImage(Guid.NewGuid(), "[[and this one]]")]));

        var paths = PostReadinessCheck.Check(Ready(body))
            .Where(i => i.Code == PostReadinessCode.PlaceholderLeft)
            .Select(i => i.Path);

        Assert.Equal(
            [
                "body.doc.content[0]",
                "body.doc.content[1]",
                "body.doc.content[2].content[0].content[1].content[0].content[0]",
                "body.doc.content[3].content[1]",
                "body.doc.content[4].content[0]",
                "body.doc.content[5].attrs.alt",
                "body.doc.content[6].attrs.images[1].alt",
            ],
            paths);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_search_description_is_a_warning_at_its_field(string? description)
    {
        var item = Assert.Single(PostReadinessCheck.Check(Ready() with { MetaDescription = description }));

        Assert.Equal(PostReadinessCode.MetaDescriptionMissing, item.Code);
        Assert.Equal(PostReadinessSeverity.Warning, item.Severity);
        Assert.Equal("metaDescription", item.Path);
    }

    [Fact]
    public void No_byline_is_a_warning_at_the_author()
    {
        var item = Assert.Single(PostReadinessCheck.Check(Ready() with { Author = null }));

        Assert.Equal(PostReadinessCode.AuthorMissing, item.Code);
        Assert.Equal(PostReadinessSeverity.Warning, item.Severity);
        Assert.Equal("authorId", item.Path);
    }

    // MED-003: empty is right for a photo that is only decoration, so a photo with no words warns and never blocks - in an
    // image, in a gallery, and inside a callout alike.
    [Fact]
    public void A_photo_with_no_description_is_a_warning_at_its_words()
    {
        var body = Body(
            Image(string.Empty),
            new GalleryBlock([new BlockImage(Guid.NewGuid(), "Fine"), new BlockImage(Guid.NewGuid(), " ")]),
            new CalloutBlock(CalloutKind.Note, [Paragraph("Fine"), Image(string.Empty)]));

        var items = PostReadinessCheck.Check(Ready(body));

        Assert.All(items, i => Assert.Equal(PostReadinessCode.ImageAltMissing, i.Code));
        Assert.All(items, i => Assert.Equal(PostReadinessSeverity.Warning, i.Severity));
        Assert.Equal(
            ["body.doc.content[0].attrs.alt", "body.doc.content[1].attrs.images[1].alt", "body.doc.content[2].content[1].attrs.alt"],
            items.Select(i => i.Path));
    }

    [Theory]
    [InlineData(1, "\"Lemon tart\" has a group with nothing in it. Fill it in or take it out.")]
    [InlineData(3, "\"Lemon tart\" has 3 groups with nothing in them. Fill them in or take them out.")]
    public void A_recipe_with_an_empty_group_is_a_warning_at_its_card(int empty, string message)
    {
        var recipe = Recipe(Guid.NewGuid()) with { EmptyGroups = empty };
        var input = Ready(Body(Paragraph("Here."), new RecipeCardBlock(recipe.Id.Value))) with { Recipes = [recipe] };

        var item = Assert.Single(PostReadinessCheck.Check(input));

        Assert.Equal(PostReadinessCode.RecipeGroupEmpty, item.Code);
        Assert.Equal(PostReadinessSeverity.Warning, item.Severity);
        Assert.Equal("body.doc.content[1]", item.Path);
        Assert.Equal(recipe.Id.Value, item.RecipeId);
        Assert.Null(item.RecipeIssue);
        Assert.Equal(message, item.Message);
    }

    // RCP-008, as the recipe preview ranks it: only what the recipe itself supplies, in the recipe's own order, so the
    // required issue comes first. What the post gives a recipe - its image, author, and date - is never a recipe item.
    [Fact]
    public void A_recipes_search_gaps_are_warnings_at_its_card_with_what_is_missing()
    {
        var recipe = Recipe(
            Guid.NewGuid(),
            Issue(RecipeJsonLdIssue.ImageMissing),
            Issue(RecipeJsonLdIssue.YieldMissingForNutrition),
            Issue(RecipeJsonLdIssue.AuthorMissing),
            Issue(RecipeJsonLdIssue.DatePublishedMissing),
            Issue(RecipeJsonLdIssue.CuisineMissing),
            Issue(RecipeJsonLdIssue.CaloriesMissing));
        var input = Ready(Body(new RecipeCardBlock(recipe.Id.Value))) with { Recipes = [recipe] };

        var items = PostReadinessCheck.Check(input);

        Assert.All(items, i => Assert.Equal(PostReadinessCode.RecipeSearchGap, i.Code));
        Assert.All(items, i => Assert.Equal(PostReadinessSeverity.Warning, i.Severity));
        Assert.All(items, i => Assert.Equal("body.doc.content[0]", i.Path));
        Assert.All(items, i => Assert.Equal(recipe.Id.Value, i.RecipeId));
        Assert.Equal(
            [RecipeJsonLdIssue.YieldMissingForNutrition, RecipeJsonLdIssue.CuisineMissing, RecipeJsonLdIssue.CaloriesMissing],
            items.Select(i => i.RecipeIssue));
        Assert.StartsWith("\"Lemon tart\"", items[0].Message, StringComparison.Ordinal);
    }

    // A save never stores a card naming a recipe the blog does not have (PP5.6), so a card Recipes did not answer for says
    // nothing rather than guessing.
    [Fact]
    public void A_card_whose_recipe_was_not_answered_for_says_nothing()
    {
        var input = Ready(Body(new RecipeCardBlock(Guid.NewGuid()))) with { Recipes = [Recipe(Guid.NewGuid(), Issue(RecipeJsonLdIssue.YieldMissing))] };

        Assert.Empty(PostReadinessCheck.Check(input));
    }

    [Fact]
    public void Items_come_blocking_first_then_in_the_codes_order_then_as_a_reader_meets_them()
    {
        var first = Recipe(Guid.NewGuid(), Issue(RecipeJsonLdIssue.YieldMissing)) with { EmptyGroups = 1 };
        var second = Recipe(Guid.NewGuid(), Issue(RecipeJsonLdIssue.CuisineMissing));
        var input = Ready(Body(
            new RecipeCardBlock(first.Id.Value),
            Image(string.Empty),
            Paragraph("[[later]]"),
            new RecipeCardBlock(second.Id.Value),
            Image(string.Empty))) with
        {
            Title = "[[title]]",
            Slug = ReservedPostSlugs.All.First(),
            Author = null,
            MetaDescription = null,
            EmailConfirmed = false,
            Recipes = [second, first],
        };

        var items = PostReadinessCheck.Check(input);

        Assert.Equal(
            [
                (PostReadinessCode.EmailNotVerified, (string?)null),
                (PostReadinessCode.SlugReserved, "slug"),
                (PostReadinessCode.PlaceholderLeft, "title"),
                (PostReadinessCode.PlaceholderLeft, "body.doc.content[2]"),
                (PostReadinessCode.MetaDescriptionMissing, "metaDescription"),
                (PostReadinessCode.AuthorMissing, "authorId"),
                (PostReadinessCode.ImageAltMissing, "body.doc.content[1].attrs.alt"),
                (PostReadinessCode.ImageAltMissing, "body.doc.content[4].attrs.alt"),
                (PostReadinessCode.RecipeGroupEmpty, "body.doc.content[0]"),
                (PostReadinessCode.RecipeSearchGap, "body.doc.content[0]"),
                (PostReadinessCode.RecipeSearchGap, "body.doc.content[3]"),
            ],
            items.Select(i => (i.Code, i.Path)));
        Assert.Equal(PostReadinessCheck.Check(input), items);
    }

    [Fact]
    public void Every_code_has_one_severity_and_only_the_ones_that_must_be_put_right_block()
    {
        var blocking = Enum.GetValues<PostReadinessCode>()
            .Where(c => PostReadinessCheck.SeverityOf(c) == PostReadinessSeverity.Blocking);

        Assert.Equal(
            [PostReadinessCode.EmailNotVerified, PostReadinessCode.SlugReserved, PostReadinessCode.PlaceholderLeft, PostReadinessCode.RecipeArchived],
            blocking);
    }

    // Every issue a recipe supplies is worded; the three the post supplies never reach the wording, and say so if they do.
    [Fact]
    public void Every_issue_a_recipe_supplies_is_worded_with_its_title()
    {
        foreach (var issue in Enum.GetValues<RecipeJsonLdIssue>())
        {
            if (RecipeJsonLdIssues.SourceOf(issue) == RecipeJsonLdIssueSource.ThisRecipe)
            {
                Assert.Contains("\"Plum cake\"", PostReadinessMessages.RecipeSearchGap("Plum cake", issue), StringComparison.Ordinal);
            }
            else
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => PostReadinessMessages.RecipeSearchGap("Plum cake", issue));
            }
        }
    }

    public static TheoryData<string> Reserved => [.. ReservedPostSlugs.All];

    // Every word the blog's own pages keep is refused here exactly as a save refuses it.
    [Theory]
    [MemberData(nameof(Reserved))]
    public void Every_kept_word_blocks_as_a_save_would_refuse_it(string slug)
    {
        Assert.True(PostSlugs.IsReserved(slug));
        Assert.Equal(
            [PostReadinessCode.SlugReserved],
            PostReadinessCheck.Check(Ready() with { Slug = slug }).Select(i => i.Code));
    }

    [Fact]
    public void Only_a_blocking_item_keeps_a_post_from_being_ready()
    {
        Assert.True(PostReadinessCheck.IsReady([]));
        Assert.True(PostReadinessCheck.IsReady(PostReadinessCheck.Check(Ready() with { MetaDescription = null, Author = null })));
        Assert.False(PostReadinessCheck.IsReady(PostReadinessCheck.Check(Ready() with { EmailConfirmed = false })));
    }

    // The fields in the editor's order, then the body block by block - an ordered list inside a callout included.
    [Fact]
    public void Placeholders_come_field_by_field_then_block_by_block()
    {
        var body = Body(
            new CalloutBlock(CalloutKind.Note, [
                Paragraph("Fine"),
                new OrderedListBlock(1, [new ListItem(Paragraph("Fine"), null), new ListItem(Paragraph("[[step two]]"), null)]),
            ]),
            Paragraph("[[sign off]]"));
        var input = Ready(body) with
        {
            Title = "[[a]]",
            Excerpt = "[[b]]",
            SeoTitle = "[[c]]",
            MetaDescription = "[[d]]",
        };

        Assert.Equal(
            ["title", "excerpt", "seoTitle", "metaDescription", "body.doc.content[0].content[1].content[1].content[0]", "body.doc.content[1]"],
            PostReadinessCheck.Check(input).Select(i => i.Path));
    }

    // The schema keeps recipe cards at the top level (POST-002), so a card found anywhere else is not one the editor can
    // take a blogger to, and says nothing.
    [Fact]
    public void A_card_inside_a_callout_says_nothing()
    {
        var recipe = Recipe(Guid.NewGuid(), Issue(RecipeJsonLdIssue.YieldMissing)) with { EmptyGroups = 1 };
        var input = Ready(Body(new CalloutBlock(CalloutKind.Tip, [new RecipeCardBlock(recipe.Id.Value)]))) with { Recipes = [recipe] };

        Assert.Empty(PostReadinessCheck.Check(input));
    }

    // A link's address is an address, checked as one when saved; only the words a reader reads are looked through.
    [Fact]
    public void A_placeholder_in_a_links_address_is_not_one_in_the_words()
    {
        var body = Body(new ParagraphBlock([new TextRun("my shop", "https://example.com/[[your-shop]]", false, false)]));

        Assert.Empty(PostReadinessCheck.Check(Ready(body)));
    }

    // Deterministic whatever the server's culture: every message and path is the same text.
    [Fact]
    public void The_same_input_answers_the_same_words_under_any_culture()
    {
        var recipe = Recipe(Guid.NewGuid(), Issue(RecipeJsonLdIssue.CuisineMissing)) with { EmptyGroups = 12 };
        var input = Ready(Body(new RecipeCardBlock(recipe.Id.Value), Image(string.Empty))) with
        {
            Title = "[[İ]]",
            Recipes = [recipe],
        };
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var answers = new List<string>();
            foreach (var culture in new[] { "tr-TR", "ar-SA", string.Empty })
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture);
                answers.Add(string.Join("\n", PostReadinessCheck.Check(input).Select(i => $"{i.Code}|{i.Path}|{i.Message}")));
            }

            Assert.Single(answers.Distinct(StringComparer.Ordinal));
            Assert.Contains("has 12 groups", answers[0], StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    private static PostReadinessInput Ready(BlockDocument? body = null) => new(
        "Lemon tart",
        "lemon-tart",
        "Sharp and silky.",
        body ?? Body(Paragraph("Zest first, then juice.")),
        Writer,
        "Lemon tart with a crisp shell",
        "How to make a sharp, silky lemon tart.",
        EmailConfirmed: true,
        Recipes: []);

    private static BlockDocument Body(params Block[] blocks) => new(blocks);

    private static ParagraphBlock Paragraph(string text) => new([Run(text)]);

    private static TextRun Run(string text, bool bold = false) => new(text, null, bold, false);

    private static ImageBlock Image(string alt) => new(new BlockImage(Guid.NewGuid(), alt));

    private static RecipeReadiness Recipe(Guid id, params RecipePreviewIssue[] issues) =>
        new(new RecipeId(id), "Lemon tart", issues, 0, Archived: false);

    private static RecipePreviewIssue Issue(RecipeJsonLdIssue code) =>
        new(code, RecipeJsonLdIssues.SeverityOf(code), RecipeJsonLdIssues.SourceOf(code));
}
