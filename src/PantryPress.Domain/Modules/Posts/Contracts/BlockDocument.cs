namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// A post's body as the server holds it (POST-001, POST-002; PP5.2): read and checked from a
/// <see cref="BlockDocumentInput"/> by <c>BlockDocumentReader</c>, and written back in one canonical form by
/// <c>BlockDocumentJson</c>. Page data, the sanitizer, and readiness checks read these records, never the caller's JSON.
/// The reader is meant to be their only maker; one built in code instead (an import, a mapper) is held to the same schema
/// when it is written, where <c>BlockDocumentJson</c> refuses it rather than store it. No HTML is held anywhere in it
/// (content.md).
/// </summary>
public sealed record BlockDocument(IReadOnlyList<Block> Blocks)
{
    /// <summary>The format this server reads and writes. A new format is a new number; old numbers stay readable.</summary>
    public const int CurrentVersion = 1;
}

/// <summary>One block of a document. The set is closed: the records below are every block POST-002 names.</summary>
public abstract record Block;

/// <summary>A paragraph of text runs; empty when it holds no text (the editor's empty line).</summary>
public sealed record ParagraphBlock(IReadOnlyList<TextRun> Text) : Block;

/// <summary>
/// A heading, level 2 or 3: the post's title is the page's only level 1. Headings take no marks, so their text is one
/// plain string, empty when the heading is.
/// </summary>
public sealed record HeadingBlock(int Level, string Text) : Block;

/// <summary>A bulleted or numbered list. Lists nest through <see cref="ListItem.Nested"/>.</summary>
public abstract record ListBlock(IReadOnlyList<ListItem> Items) : Block;

public sealed record BulletListBlock(IReadOnlyList<ListItem> Items) : ListBlock(Items);

/// <summary>A numbered list, counting from <see cref="Start"/> (1 unless the blogger pasted a list that began later).</summary>
public sealed record OrderedListBlock(int Start, IReadOnlyList<ListItem> Items) : ListBlock(Items);

/// <summary>One list item: a paragraph, and at most one list nested under it.</summary>
public sealed record ListItem(ParagraphBlock Paragraph, ListBlock? Nested);

/// <summary>A quotation: paragraphs only.</summary>
public sealed record QuoteBlock(IReadOnlyList<ParagraphBlock> Paragraphs) : Block;

/// <summary>A tip or note callout. Its content is only <see cref="ParagraphBlock"/>s and <see cref="ListBlock"/>s.</summary>
public sealed record CalloutBlock(CalloutKind Kind, IReadOnlyList<Block> Content) : Block;

/// <summary>
/// A photo from the site's media library, and the words that describe it in this post. Empty <see cref="Alt"/> is allowed
/// here and is a readiness warning at publishing (MED-003). The id is a plain <see cref="Guid"/> until the Media module
/// brings its own (PP6); that the photo is the site's own to use is checked where a save, a
/// restore, and a publish are made (PP6.1a), never here.
/// </summary>
public sealed record BlockImage(Guid MediaId, string Alt);

public sealed record ImageBlock(BlockImage Image) : Block;

/// <summary>A gallery of 2 to 24 photos, none twice.</summary>
public sealed record GalleryBlock(IReadOnlyList<BlockImage> Images) : Block;

/// <summary>
/// A video on an allow-listed host, held as the host and the video's id, never as an address: the embed's address is
/// built from these by the renderer (PP7.3), so no address the blogger pasted reaches an iframe.
/// </summary>
public sealed record VideoBlock(VideoProvider Provider, string VideoId) : Block;

/// <summary>
/// A reference to one of the site's recipes, never a copy (RCP-009). Posts only, at the top level, at most
/// <see cref="BlockDocumentLimits.MaxRecipeCards"/>, each recipe once. That the recipe is the site's own is checked where
/// a save is made (PP5.6, PP5.10).
/// </summary>
public sealed record RecipeCardBlock(Guid RecipeId) : Block;

/// <summary>A divider between sections of a post.</summary>
public sealed record DividerBlock : Block;

/// <summary>
/// A run of text with its marks. Two neighbouring runs never carry the same marks: the editor joins them, and the reader
/// refuses a document that does not. <see cref="Link"/> is an allowed address, or null.
/// </summary>
public sealed record TextRun(string Text, string? Link, bool Bold, bool Italic);

/// <summary>The kinds of callout. Wire names <c>tip</c> and <c>note</c>: a wire contract, never renamed.</summary>
public enum CalloutKind
{
    Tip,
    Note,
}

/// <summary>
/// The video hosts a post may embed: YouTube and Vimeo, the hosts the owner approved for recipe videos (PP4.11). Wire
/// names <c>youtube</c> and <c>vimeo</c>: a wire contract, never renamed.
/// </summary>
public enum VideoProvider
{
    Youtube,
    Vimeo,
}
