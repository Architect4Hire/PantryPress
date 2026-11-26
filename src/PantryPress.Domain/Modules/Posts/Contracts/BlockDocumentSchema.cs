namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// The wire names of the block document's nodes and marks (POST-002; PP5.2): the names the admin editor's TipTap
/// extensions carry, so a document goes from the editor to the server and back unchanged. They are a stored format and a
/// wire contract, never renamed. <c>BlockDocumentExampleTests</c> holds the admin app's <c>BLOCK_TYPES</c> and
/// <c>MARK_TYPES</c> to these lists.
/// </summary>
public static class BlockDocumentSchema
{
    public const string Doc = "doc";
    public const string Text = "text";
    public const string Paragraph = "paragraph";
    public const string Heading = "heading";
    public const string BulletList = "bulletList";
    public const string OrderedList = "orderedList";
    public const string ListItem = "listItem";
    public const string Blockquote = "blockquote";
    public const string Callout = "callout";
    public const string Image = "image";
    public const string Gallery = "gallery";
    public const string Video = "video";
    public const string RecipeCard = "recipeCard";
    public const string HorizontalRule = "horizontalRule";

    public const string Link = "link";
    public const string Bold = "bold";
    public const string Italic = "italic";

    /// <summary>Every node type, the document and text included.</summary>
    public static IReadOnlyList<string> NodeTypes { get; } =
    [
        Doc, Text, Paragraph, Heading, BulletList, OrderedList, ListItem, Blockquote, Callout, Image, Gallery, Video,
        RecipeCard, HorizontalRule,
    ];

    /// <summary>
    /// Every mark, in the one order a text node lists them: the editor's schema order (TipTap ranks the link first), so the
    /// server and the editor write the same JSON. (Not the same bytes: the server escapes what is outside ASCII.)
    /// </summary>
    public static IReadOnlyList<string> MarkTypes { get; } = [Link, Bold, Italic];
}

/// <summary>
/// How much one block document may hold (PP5.2; owner-approved defaults). Generous for a long post, and far inside the
/// gateway's 1 MiB body cap.
/// </summary>
public static class BlockDocumentLimits
{
    /// <summary>Blocks at the top level of the document.</summary>
    public const int MaxTopLevelBlocks = 1_000;

    /// <summary>Every part of the document below its root: blocks, list items, text runs, and each photo in a gallery.</summary>
    public const int MaxNodes = 20_000;

    /// <summary>
    /// All the words in the document together - its runs, headings, and photo descriptions - in UTF-16 code units.
    /// </summary>
    public const int MaxTextLength = 200_000;

    /// <summary>How deep lists nest: a list, a list in one of its items, and one more.</summary>
    public const int MaxListDepth = 3;

    public const int MaxOrderedListStart = 9_999;

    public const int MinGalleryImages = 2;

    public const int MaxGalleryImages = 24;

    public const int MaxRecipeCards = 10;

    public const int MaxLinkLength = 2_048;

    public const int MaxAltLength = 500;

    /// <summary>The most failures one read reports; a document with more is plainly not the editor's.</summary>
    public const int MaxReportedFailures = 50;
}
