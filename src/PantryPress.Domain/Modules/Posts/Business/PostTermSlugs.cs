using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The address a category or a tag takes (POST-004; PP5.5): the one shape, and the one way a name becomes one. Pure, and
/// the only place either is decided for a word, so what a save checks is what a derived slug is. The shaping itself is
/// <see cref="Slugs"/>, shared with a post's address (PP5.6), at this kind of word's own ceiling.
/// <para>
/// A slug sent by a caller is only ever checked, never repaired: it is checked for ASCII before anything else, so no
/// look-alike letter becomes a real one (as <c>SlugPolicy</c> does for a site's address). A slug derived from a name is a
/// new address nobody holds yet, so there accents are folded on purpose - "Crème brûlée" becomes <c>creme-brulee</c> -
/// which is the familiar, readable address a blogger expects, and never changes the name itself (RCP-002's rule, kept for
/// posts: the blogger's wording is stored exactly as written).
/// </para>
/// </summary>
public static class PostTermSlugs
{
    /// <summary>The request field a refused shape is reported against.</summary>
    public const string Field = "slug";

    public static readonly string InvalidMessage =
        $"Use a web address of 1 to {PostTermLimits.MaxSlugLength} lowercase letters, numbers, and single hyphens, "
        + "starting and ending with a letter or number.";

    public const string UnreadableNameMessage = "Add a web address for this: the name has no letters or numbers we can use in one.";

    /// <inheritdoc cref="Slugs.IsWellFormed"/>
    public static bool IsWellFormed(string? slug) => Slugs.IsWellFormed(slug, PostTermLimits.MaxSlugLength);

    /// <inheritdoc cref="Slugs.TryDerive"/>
    public static bool TryDerive(string? name, out string slug) =>
        Slugs.TryDerive(name, PostTermLimits.MaxSlugLength, out slug);
}
