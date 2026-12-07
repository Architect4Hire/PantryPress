using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

/// <summary>
/// Posts for the post table's tests (PP5.3), the site left to the save's stamp. Ids are fresh unless given, so two sites can
/// hold the same ids and still be told apart.
/// </summary>
internal static class PostRows
{
    public static readonly DateTimeOffset Created = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset Published = Created.AddHours(2);

    /// <summary>A published post with every field filled, so one change can break each check alone.</summary>
    public static Post NewPost(PostId? id = null, string slug = "lemon-tart")
    {
        var post = new Post
        {
            Id = id ?? new PostId(Guid.NewGuid()),
            Title = "Lemon tart",
            Slug = slug,
            Excerpt = "A sharp, silky tart with a crisp shell.",
            AuthorAccountId = new AccountId(Guid.NewGuid()),
            SeoTitle = "Lemon tart with a crisp shell",
            MetaDescription = "How to make a sharp, silky lemon tart.",
            CanonicalUrl = "https://example.com/lemon-tart/",
            Status = PostStatus.Published,
            FirstPublishedAt = Published,
            CreatedAt = Created,
            UpdatedAt = Published,
        };
        post.SetBody(Body());
        return post;
    }

    /// <summary>
    /// Stages the uses index rows a save of <paramref name="post"/>'s working copy would have written (PP6.7), for a test that
    /// plants a post rather than saving it. PostPhotoUsesIndexTests holds the facades to the same rows.
    /// </summary>
    public static void IndexPhotos(PantryPressDbContext db, Post post)
    {
        foreach (var use in PostPhotoUsePlaces.WorkingCopy(post.Images(), BlockDocumentJson.Read(post.Body)))
        {
            db.Add(new PostPhotoUse { PostId = post.Id, MediaAssetId = new MediaAssetId(use.MediaId), Place = use.Place });
        }
    }

    /// <summary>The barest post the table takes: a draft with a title, a slug, and the empty body.</summary>
    public static Post NewDraft(string slug = "draft") => new()
    {
        Id = new PostId(Guid.NewGuid()),
        Title = "Draft",
        Slug = slug,
        CreatedAt = Created,
        UpdatedAt = Created,
    };

    /// <summary>
    /// A whole post as a caller sends it (PP5.6), with every field filled, so one argument can break each rule alone.
    /// </summary>
    public static PostContent Content(
        string? title = "Lemon tart",
        string? slug = "lemon-tart",
        string? excerpt = "Sharp and silky.",
        BlockDocumentInput? body = null,
        Guid? authorId = null,
        string? seoTitle = "Lemon tart with a crisp shell",
        string? metaDescription = "How to make a sharp, silky lemon tart.",
        string? canonicalUrl = null,
        IReadOnlyList<Guid?>? categoryIds = null,
        IReadOnlyList<Guid?>? tagIds = null,
        PostImageInput? featuredImage = null,
        PostImageInput? pinnableImage = null) =>
        new(
            title,
            slug,
            excerpt,
            body ?? Input("Zest first, then juice."),
            authorId,
            seoTitle,
            metaDescription,
            canonicalUrl,
            featuredImage,
            pinnableImage,
            categoryIds,
            tagIds);

    /// <summary>A featured or pinnable image as a caller sends it (PP6.1b).</summary>
    public static PostImageInput Image(Guid mediaId, string? alt = "A slice of lemon tart") => new(mediaId, alt);

    /// <summary>A body holding one recipe card, the second block, as a caller sends it (RCP-009).</summary>
    public static BlockDocumentInput WithRecipeCard(Guid recipe) =>
        BlockDocumentReaderTests.Input(
            """{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Here it is."}]},"""
            + "{\"type\":\"recipeCard\",\"attrs\":{\"recipeId\":\""
            + recipe.ToString("D")
            + "\"}}]}}");

    /// <summary>A one-paragraph body as a caller sends it.</summary>
    public static BlockDocumentInput Input(string text) =>
        BlockDocumentReaderTests.Input(
            """{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"""
            + System.Text.Json.JsonSerializer.Serialize(text)
            + """}]}]}}""");

    /// <summary>The admin app's example document, holding every block and mark (PP5.2), as the reader returns it.</summary>
    public static BlockDocument EveryBlock()
    {
        var document = BlockDocumentReader.Read(
            BlockDocumentReaderTests.Input(BlockDocumentExampleTests.Example()),
            string.Empty,
            (path, message) => throw new InvalidOperationException($"{path}: {message}"));
        return document ?? throw new InvalidOperationException("The example was not read.");
    }

    private static BlockDocument Body() =>
        new([new ParagraphBlock([new TextRun("Zest first, then juice.", null, false, false)])]);
}
