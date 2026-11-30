namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// The sizes of a post's fields (POST-004; PP5.3). The columns are sized by these, so text past one is refused, never cut
/// short; the validators (PP5.6) answer first, in plain language. The body's limits are <see cref="BlockDocumentLimits"/>.
/// </summary>
public static class PostLimits
{
    public const int MaxTitleLength = 200;

    /// <summary>The post's address on its site, <c>/{slug}/</c> (POST-007): lower-case ASCII letters, digits, and hyphens.</summary>
    public const int MaxSlugLength = 100;

    public const int MaxExcerptLength = 500;

    /// <summary>A hard ceiling; search engines show about 60 characters, which the editor advises (PP5.11).</summary>
    public const int MaxSeoTitleLength = 100;

    /// <summary>A hard ceiling; search engines show about 155 characters, which the editor advises (PP5.11).</summary>
    public const int MaxMetaDescriptionLength = 320;

    /// <summary>The same ceiling as a link in the body (<see cref="BlockDocumentLimits.MaxLinkLength"/>).</summary>
    public const int MaxCanonicalUrlLength = BlockDocumentLimits.MaxLinkLength;

    /// <summary>
    /// How many categories one post may be filed under (POST-004; PP5.6). A shelf a reader browses, so a post on twenty
    /// of them is already past being useful; tags are the loose words, and have their own, larger ceiling.
    /// </summary>
    public const int MaxCategoriesPerPost = 20;

    /// <summary>How many tags one post may carry (POST-004; PP5.6).</summary>
    public const int MaxTagsPerPost = 50;

    /// <summary>A screen's worth of a site's posts (PP5.6), with room to scroll.</summary>
    public const int DefaultPostPageSize = 50;

    /// <summary>The most posts one page of the list answers with (api-contract.md: a page is at most a hundred).</summary>
    public const int MaxPostPageSize = 100;

    /// <summary>The longest text the list will look for in a title (PP5.6); the same ceiling a recipe's list uses.</summary>
    public const int MaxSearchLength = 100;

    /// <summary>
    /// The longest note a reviewer may send back with a post (POST-010; PP5.17): a few paragraphs saying what to change, not
    /// a second draft.
    /// </summary>
    public const int MaxReviewNoteLength = 1_000;

    /// <summary>How many of the people a post may be by one page names (PP5.19).</summary>
    public const int DefaultAuthorPageSize = 50;

    /// <summary>The most people one page names (api-contract.md: a page is at most a hundred).</summary>
    public const int MaxAuthorPageSize = 100;

    /// <summary>A screen's worth of a post's history, with room to scroll (POST-003; PP5.4, PP5.12).</summary>
    public const int DefaultRevisionPageSize = 20;

    /// <summary>The most versions one page of history answers with (api-contract.md: a page is at most a hundred).</summary>
    public const int MaxRevisionPageSize = 100;
}
