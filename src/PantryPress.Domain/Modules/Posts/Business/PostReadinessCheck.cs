using System.Globalization;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Everything the readiness check reads (POST-006; PP5.13), gathered by the facade: the post as last saved, whether the
/// caller's email address is confirmed (ACCT-001), what Recipes says of the recipes its cards name, and which of its photos
/// Media says the site may use - its featured and pinnable images' (PP6.1b) as well as its body's.
/// </summary>
/// <param name="Title">The post's title.</param>
/// <param name="Slug">Its web address.</param>
/// <param name="Excerpt">Its summary.</param>
/// <param name="Body">Its body, as the canonical writer stored it.</param>
/// <param name="Images">Its featured and pinnable images.</param>
/// <param name="Author">Who it is by; none for no byline.</param>
/// <param name="SeoTitle">Its search title.</param>
/// <param name="MetaDescription">Its search description.</param>
/// <param name="EmailConfirmed">Whether the caller may publish as far as their email address goes.</param>
/// <param name="Recipes">
/// The readiness of the recipes the cards name that are the site's own; a card whose recipe is not here is passed over,
/// because a save never stores one (PP5.6).
/// </param>
/// <param name="UsablePhotos">
/// The photos the post names - its two images and its body's - that the site may use (PP6.1a). A photo that is not here
/// blocks, so an answer that was never asked for fails closed.
/// </param>
internal sealed record PostReadinessInput(
    string Title,
    string Slug,
    string? Excerpt,
    BlockDocument Body,
    PostImages Images,
    AccountId? Author,
    string? SeoTitle,
    string? MetaDescription,
    bool EmailConfirmed,
    IReadOnlyList<RecipeReadiness> Recipes,
    IReadOnlySet<Guid> UsablePhotos)
{
    /// <summary>The check's input for <paramref name="post"/> as it stands, its body already read.</summary>
    public static PostReadinessInput Of(
        Post post,
        BlockDocument body,
        bool emailConfirmed,
        IReadOnlyList<RecipeReadiness> recipes,
        IReadOnlySet<Guid> usablePhotos)
    {
        ArgumentNullException.ThrowIfNull(post);
        return new(
            post.Title,
            post.Slug,
            post.Excerpt,
            body,
            post.Images(),
            post.AuthorAccountId,
            post.SeoTitle,
            post.MetaDescription,
            emailConfirmed,
            recipes,
            usablePhotos);
    }
}

/// <summary>
/// The publish readiness check itself (POST-006; PP5.13): pure and deterministic, so the same input always answers the same
/// items in the same order. Items come blocking first, then each code in <see cref="PostReadinessCode"/>'s order, and each
/// code's items in the order a reader meets them: the fields first, as the editor lays them out, then the body block by
/// block, a callout's blocks in their place.
/// <para>
/// What a recipe's search result lacks is reported only where the recipe supplies it
/// (<see cref="RecipeJsonLdIssueSource.ThisRecipe"/>). What the post gives a recipe is the post's own: its author is
/// <see cref="PostReadinessCode.AuthorMissing"/>, its publish date is given by publishing, and its image is the post's
/// featured image (PP6.1b), so a post with a card and none hears it in <see cref="PostReadinessCode.FeaturedImageMissing"/>,
/// once, rather than once a card.
/// </para>
/// </summary>
internal static class PostReadinessCheck
{
    private const string BodyPath = PostMessages.BodyField + ".doc";

    public static IReadOnlyList<PostReadinessItem> Check(PostReadinessInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var items = new List<PostReadinessItem>();

        if (!input.EmailConfirmed)
        {
            items.Add(Item(PostReadinessCode.EmailNotVerified, PostReadinessMessages.EmailNotVerified, null));
        }

        if (PostSlugs.IsReserved(input.Slug))
        {
            items.Add(Item(PostReadinessCode.SlugReserved, PostReadinessMessages.SlugReserved, PostMessages.SlugField));
        }

        Placeholder(items, input.Title, PostMessages.TitleField);
        Placeholder(items, input.Excerpt, PostMessages.ExcerptField);

        // The two images sit under the summary in the editor, so their words are met there.
        Placeholder(items, input.Images.Featured?.Alt, PostImages.FeaturedField + ".alt");
        Placeholder(items, input.Images.Pinnable?.Alt, PostImages.PinnableField + ".alt");
        Placeholder(items, input.SeoTitle, PostMessages.SeoTitleField);
        Placeholder(items, input.MetaDescription, PostMessages.MetaDescriptionField);

        if (string.IsNullOrWhiteSpace(input.MetaDescription))
        {
            items.Add(Item(
                PostReadinessCode.MetaDescriptionMissing,
                PostReadinessMessages.MetaDescriptionMissing,
                PostMessages.MetaDescriptionField));
        }

        if (input.Author is null)
        {
            items.Add(Item(PostReadinessCode.AuthorMissing, PostReadinessMessages.AuthorMissing, PostMessages.AuthorField));
        }

        // The featured image's words are for readers who can't see it, as a body photo's are. The pinnable image's are what
        // Pinterest shows with it, and the page has the post's title to fall back on, so none are no warning.
        if (input.Images.Featured is { } featured)
        {
            if (string.IsNullOrWhiteSpace(featured.Alt))
            {
                items.Add(Item(
                    PostReadinessCode.ImageAltMissing,
                    PostReadinessMessages.ImageAltMissing,
                    PostImages.FeaturedField + ".alt"));
            }
        }
        else
        {
            items.Add(Item(
                PostReadinessCode.FeaturedImageMissing,
                BlockReferences.Recipes(input.Body).Count > 0
                    ? PostReadinessMessages.FeaturedImageMissingWithRecipe
                    : PostReadinessMessages.FeaturedImageMissing,
                PostImages.FeaturedField));
        }

        var recipes = input.Recipes.ToDictionary(r => r.Id.Value);
        Blocks(items, input.Body.Blocks, $"{BodyPath}.content", recipes, topLevel: true);
        foreach (var path in input.Images.UnknownPlaces(input.Body, input.UsablePhotos, string.Empty))
        {
            items.Add(Item(PostReadinessCode.PhotoUnavailable, PostMessages.UnknownPhoto, path));
        }

        // A stable sort: the fixed order of kinds, and within a kind the reader's order the items were found in.
        return [.. items.OrderBy(i => i.Severity).ThenBy(i => i.Code)];
    }

    /// <summary>
    /// Whether a post with <paramref name="items"/> may be published: nothing blocks it. Warnings never do. The one rule the
    /// readiness answer and a publish's refusal (PP5.14) both follow.
    /// </summary>
    public static bool IsReady(IReadOnlyList<PostReadinessItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.All(i => i.Severity != PostReadinessSeverity.Blocking);
    }

    /// <summary>The severity each code always has.</summary>
    public static PostReadinessSeverity SeverityOf(PostReadinessCode code) => code switch
    {
        PostReadinessCode.EmailNotVerified or PostReadinessCode.SlugReserved or PostReadinessCode.PlaceholderLeft
            or PostReadinessCode.RecipeArchived or PostReadinessCode.PhotoUnavailable => PostReadinessSeverity.Blocking,
        PostReadinessCode.MetaDescriptionMissing or PostReadinessCode.AuthorMissing or PostReadinessCode.ImageAltMissing
            or PostReadinessCode.RecipeGroupEmpty or PostReadinessCode.RecipeSearchGap
            or PostReadinessCode.FeaturedImageMissing => PostReadinessSeverity.Warning,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a readiness code."),
    };

    private static void Blocks(
        List<PostReadinessItem> items,
        IReadOnlyList<Block> blocks,
        string path,
        IReadOnlyDictionary<Guid, RecipeReadiness> recipes,
        bool topLevel)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var at = $"{path}[{i}]";
            switch (blocks[i])
            {
                case ParagraphBlock paragraph:
                    Placeholder(items, Text(paragraph), at);
                    break;
                case HeadingBlock heading:
                    Placeholder(items, heading.Text, at);
                    break;
                case ListBlock list:
                    List(items, list, at);
                    break;
                case QuoteBlock quote:
                    for (var p = 0; p < quote.Paragraphs.Count; p++)
                    {
                        Placeholder(items, Text(quote.Paragraphs[p]), $"{at}.content[{p}]");
                    }

                    break;
                case CalloutBlock callout:
                    Blocks(items, callout.Content, $"{at}.content", recipes, topLevel: false);
                    break;
                case ImageBlock image:
                    Photo(items, image.Image, $"{at}.attrs.alt");
                    break;
                case GalleryBlock gallery:
                    for (var g = 0; g < gallery.Images.Count; g++)
                    {
                        Photo(items, gallery.Images[g], $"{at}.attrs.images[{g}].alt");
                    }

                    break;
                case RecipeCardBlock card when topLevel && recipes.TryGetValue(card.RecipeId, out var recipe):
                    Card(items, recipe, at);
                    break;
            }
        }
    }

    private static void List(List<PostReadinessItem> items, ListBlock list, string path)
    {
        for (var k = 0; k < list.Items.Count; k++)
        {
            var item = list.Items[k];
            Placeholder(items, Text(item.Paragraph), $"{path}.content[{k}].content[0]");
            if (item.Nested is { } nested)
            {
                List(items, nested, $"{path}.content[{k}].content[1]");
            }
        }
    }

    private static void Photo(List<PostReadinessItem> items, BlockImage image, string path)
    {
        Placeholder(items, image.Alt, path);
        if (string.IsNullOrWhiteSpace(image.Alt))
        {
            items.Add(Item(PostReadinessCode.ImageAltMissing, PostReadinessMessages.ImageAltMissing, path));
        }
    }

    private static void Card(List<PostReadinessItem> items, RecipeReadiness recipe, string path)
    {
        if (recipe.Archived)
        {
            items.Add(Item(
                PostReadinessCode.RecipeArchived,
                PostReadinessMessages.RecipeArchived(recipe.Title),
                path,
                recipe.Id.Value));
        }

        if (recipe.EmptyGroups > 0)
        {
            items.Add(Item(
                PostReadinessCode.RecipeGroupEmpty,
                PostReadinessMessages.RecipeGroupEmpty(recipe.Title, recipe.EmptyGroups),
                path,
                recipe.Id.Value));
        }

        foreach (var issue in recipe.Issues.Where(i => i.From == RecipeJsonLdIssueSource.ThisRecipe))
        {
            items.Add(Item(
                PostReadinessCode.RecipeSearchGap,
                PostReadinessMessages.RecipeSearchGap(recipe.Title, issue.Code),
                path,
                recipe.Id.Value,
                issue.Code));
        }
    }

    private static void Placeholder(List<PostReadinessItem> items, string? text, string path)
    {
        if (BlockPlaceholders.Contains(text))
        {
            items.Add(Item(PostReadinessCode.PlaceholderLeft, PostReadinessMessages.PlaceholderLeft, path));
        }
    }

    // A paragraph's words as a reader reads them, its runs joined, so a placeholder split by formatting is still found. A
    // link's address is not read: it is an address, checked as one when it is saved, never words a template left.
    private static string Text(ParagraphBlock paragraph) => string.Concat(paragraph.Text.Select(run => run.Text));

    private static PostReadinessItem Item(
        PostReadinessCode code,
        string message,
        string? path,
        Guid? recipe = null,
        RecipeJsonLdIssue? issue = null) =>
        new(code, SeverityOf(code), message, path, recipe, issue);
}

/// <summary>
/// What the readiness check says (POST-006), in plain language and never infrastructure words: what is missing and what to
/// do, the same sentence for the editor and for a publishing-API client. A recipe is named by its title as written.
/// </summary>
internal static class PostReadinessMessages
{
    public const string EmailNotVerified = "Confirm your email address before you publish. Check your inbox for our email.";

    public const string SlugReserved =
        "This web address is kept for the blog's own pages. Choose a different one before you publish.";

    public const string PlaceholderLeft = "Replace the words in [[double brackets]] with your own before you publish.";

    public const string MetaDescriptionMissing =
        "Add a search description: a sentence or two that search results show under the title.";

    public const string AuthorMissing = "Choose who this post is by, so readers and search results can see it.";

    public const string ImageAltMissing =
        "Describe this photo for readers who can't see it. Leave the description empty only if the photo is decoration.";

    public const string FeaturedImageMissing =
        "Choose a featured image: the photo readers see first, and the one shown when the post is shared.";

    /// <summary>A post with a recipe card gives the recipe its image (RCP-008), so it says what the recipe loses without one.</summary>
    public const string FeaturedImageMissingWithRecipe =
        "Choose a featured image. Your recipe uses it too: without one, search results won't show it as a recipe.";

    public static string RecipeArchived(string title) =>
        $"\"{title}\" is archived. Put the recipe back, or take its card out of this post.";

    public static string RecipeGroupEmpty(string title, int count) => count == 1
        ? $"\"{title}\" has a group with nothing in it. Fill it in or take it out."
        : string.Create(
            CultureInfo.InvariantCulture,
            $"\"{title}\" has {count} groups with nothing in them. Fill them in or take them out.");

    /// <summary>
    /// What a recipe lacks, for each issue the recipe supplies. The two a recipe needs for a recipe search result at all say
    /// so; the rest say what a search result would be without.
    /// </summary>
    public static string RecipeSearchGap(string title, RecipeJsonLdIssue issue) => issue switch
    {
        RecipeJsonLdIssue.YieldMissingForNutrition =>
            $"\"{title}\" has nutrition but doesn't say how much it makes. Search results won't show it as a recipe until it does.",
        RecipeJsonLdIssue.DescriptionMissing => $"\"{title}\" has no summary for search results to show.",
        RecipeJsonLdIssue.TimesMissing => $"\"{title}\" has no prep or cook time.",
        RecipeJsonLdIssue.PrepTimeMissing => $"\"{title}\" has a cook time but no prep time.",
        RecipeJsonLdIssue.CookTimeMissing => $"\"{title}\" has a prep time but no cook time.",
        RecipeJsonLdIssue.YieldMissing => $"\"{title}\" doesn't say how much it makes.",
        RecipeJsonLdIssue.IngredientsMissing => $"\"{title}\" has no ingredients.",
        RecipeJsonLdIssue.InstructionsMissing => $"\"{title}\" has no steps.",
        RecipeJsonLdIssue.CategoryMissing => $"\"{title}\" has no course, such as dinner or dessert.",
        RecipeJsonLdIssue.CuisineMissing => $"\"{title}\" has no cuisine, such as Italian or Mexican.",
        RecipeJsonLdIssue.KeywordsMissing => $"\"{title}\" has no keywords for search results.",
        RecipeJsonLdIssue.CaloriesMissing => $"\"{title}\" has no calories. Add them if you know them; we never guess.",
        RecipeJsonLdIssue.VideoNotDescribed => $"Search results won't show the video in \"{title}\" yet.",
        RecipeJsonLdIssue.ImageMissing or RecipeJsonLdIssue.AuthorMissing or RecipeJsonLdIssue.DatePublishedMissing =>
            throw new ArgumentOutOfRangeException(nameof(issue), issue, "The post supplies this, not the recipe."),
        _ => throw new ArgumentOutOfRangeException(nameof(issue), issue, "Not a JSON-LD issue."),
    };
}
