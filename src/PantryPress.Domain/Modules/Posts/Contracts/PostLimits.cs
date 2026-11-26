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

    /// <summary>A screen's worth of a post's history, with room to scroll (POST-003; PP5.4, PP5.12).</summary>
    public const int DefaultRevisionPageSize = 20;

    /// <summary>The most versions one page of history answers with (api-contract.md: a page is at most a hundred).</summary>
    public const int MaxRevisionPageSize = 100;
}
