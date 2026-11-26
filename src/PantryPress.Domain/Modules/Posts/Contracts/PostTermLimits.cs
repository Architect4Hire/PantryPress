namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// The sizes of a category's and a tag's fields (POST-004; PP5.5). The columns are sized by these, so text past one is
/// refused, never cut short; the validators answer first, in plain language.
/// </summary>
public static class PostTermLimits
{
    /// <summary>What the blogger calls it, as written: a shelf's name, not a sentence.</summary>
    public const int MaxNameLength = 60;

    /// <summary>
    /// Its address on the site, under the prefix PP8 gives taxonomy archives: the same ceiling a post's slug has
    /// (<see cref="PostLimits.MaxSlugLength"/>), so no word a blogger may name a post can be too long to name a shelf.
    /// </summary>
    public const int MaxSlugLength = PostLimits.MaxSlugLength;

    /// <summary>The sentence or two an archive page opens with (PP8.3). Plain text, as written.</summary>
    public const int MaxDescriptionLength = 500;

    /// <summary>A screen's worth of a site's categories or tags, with room to scroll.</summary>
    public const int DefaultPageSize = 50;

    /// <summary>The most one page answers with (api-contract.md: a page is at most a hundred).</summary>
    public const int MaxPageSize = 100;

    /// <summary>
    /// How many suggested categories one request may add, so one call's work is bounded. Never below the whole offer, or
    /// a blogger could not tick everything it shows (a test holds the two together).
    /// </summary>
    public const int MaxSuggestionsAtOnce = 100;
}
