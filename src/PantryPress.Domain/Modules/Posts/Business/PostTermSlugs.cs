using System.Globalization;
using System.Text;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The address a category or a tag takes (POST-004; PP5.5): the one shape, and the one way a name becomes one. Pure, and
/// the only place either is decided, so what a save checks is what a derived slug is.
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

    private const char Separator = '-';

    /// <summary>
    /// Whether <paramref name="slug"/> is an address a word may hold: 1 to <see cref="PostTermLimits.MaxSlugLength"/>
    /// lower-case ASCII letters, digits, and single hyphens, with none at either end. The database checks the same shape.
    /// </summary>
    public static bool IsWellFormed(string? slug) =>
        slug is { Length: > 0 } and { Length: <= PostTermLimits.MaxSlugLength }
        && slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == Separator)
        && slug[0] != Separator
        && slug[^1] != Separator
        && !slug.Contains("--", StringComparison.Ordinal);

    /// <summary>
    /// The address <paramref name="name"/> becomes: its letters and digits in lower case, accents folded, everything else
    /// a single hyphen, cut to <see cref="PostTermLimits.MaxSlugLength"/> at a hyphen where one is near the end. False when
    /// nothing a web address can hold is left - a name written entirely in a script that has no ASCII letters, or only
    /// punctuation - and then the blogger is asked for an address instead of being given one nobody meant.
    /// </summary>
    public static bool TryDerive(string? name, out string slug)
    {
        slug = string.Empty;
        if (name is null || !BlockText.IsWellFormed(name))
        {
            return false;
        }

        var builder = new StringBuilder(PostTermLimits.MaxSlugLength);
        foreach (var rune in name.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (rune.IsAscii && char.IsAsciiLetterOrDigit((char)rune.Value))
            {
                Append(builder, char.ToLowerInvariant((char)rune.Value));
            }
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                     or UnicodeCategory.EnclosingMark))
            {
                // A letter outside ASCII that no accent-folding reduces, punctuation, a symbol, a space: a hyphen stands
                // in for all of them, and the collapsing below leaves one.
                Append(builder, Separator);
            }
        }

        var derived = builder.ToString().Trim(Separator);
        slug = derived.Length <= PostTermLimits.MaxSlugLength ? derived : Cut(derived);
        if (!IsWellFormed(slug))
        {
            slug = string.Empty;
            return false;
        }

        return true;
    }

    // Nothing is cut mid-word where a hyphen is within a few characters of the ceiling; otherwise the ceiling decides and
    // a trailing hyphen comes off.
    private static string Cut(string derived)
    {
        var cut = derived[..PostTermLimits.MaxSlugLength];
        var lastSeparator = cut.LastIndexOf(Separator);
        return (lastSeparator >= PostTermLimits.MaxSlugLength - 12 ? cut[..lastSeparator] : cut).TrimEnd(Separator);
    }

    // One hyphen between words, never two, and never one at the start.
    private static void Append(StringBuilder builder, char c)
    {
        if (c != Separator || (builder.Length > 0 && builder[^1] != Separator))
        {
            builder.Append(c);
        }
    }
}
