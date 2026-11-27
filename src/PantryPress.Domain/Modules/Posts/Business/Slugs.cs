using System.Globalization;
using System.Text;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// How a web address is shaped and how a name becomes one, for every address the Posts module owns: a post's
/// (<see cref="PostSlugs"/>, PP5.6) and a category's or tag's (<see cref="PostTermSlugs"/>, PP5.5). Pure, and the one
/// place either is decided, so what a save checks is what a derived address is, whichever kind of word it belongs to.
/// <para>
/// An address is only ever checked, never repaired: it is checked for ASCII by the shape itself - lower-case ASCII letters,
/// digits, and hyphens and nothing else - so no look-alike letter is ever lower-cased into a real one (as
/// <c>SlugPolicy</c> does for a site's address, PP2.8). Deriving one from a name folds accents on purpose, which never
/// changes the name itself: the blogger's wording is stored exactly as written (RCP-002's rule, kept for posts).
/// </para>
/// </summary>
internal static class Slugs
{
    private const char Separator = '-';

    /// <summary>
    /// Whether <paramref name="slug"/> is an address a word may hold: 1 to <paramref name="maxLength"/> lower-case ASCII
    /// letters, digits, and single hyphens, with none at either end. The database checks the same shape.
    /// </summary>
    public static bool IsWellFormed(string? slug, int maxLength) =>
        slug is { Length: > 0 }
        && slug.Length <= maxLength
        && slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == Separator)
        && slug[0] != Separator
        && slug[^1] != Separator
        && !slug.Contains("--", StringComparison.Ordinal);

    /// <summary>
    /// The address <paramref name="name"/> becomes: its letters and digits in lower case, accents folded, everything else
    /// a single hyphen, cut to <paramref name="maxLength"/> at a hyphen where one is near the end. False when nothing a web
    /// address can hold is left - a name written entirely in a script that has no ASCII letters, or only punctuation - and
    /// then the blogger is asked for an address instead of being given one nobody meant.
    /// </summary>
    public static bool TryDerive(string? name, int maxLength, out string slug)
    {
        slug = string.Empty;
        if (name is null || !BlockText.IsWellFormed(name))
        {
            return false;
        }

        var builder = new StringBuilder(maxLength);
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
        slug = derived.Length <= maxLength ? derived : Cut(derived, maxLength);
        if (!IsWellFormed(slug, maxLength))
        {
            slug = string.Empty;
            return false;
        }

        return true;
    }

    /// <summary>
    /// <paramref name="slug"/> with <paramref name="suffix"/> on the end, cut from the front part where the two together
    /// would be longer than <paramref name="maxLength"/>, and never left with a hyphen where the two meet. Null when even
    /// the suffix alone would not fit, which no caller's ceiling allows.
    /// </summary>
    public static string? WithSuffix(string slug, int suffix, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(slug);
        var tail = string.Create(CultureInfo.InvariantCulture, $"{Separator}{suffix}");
        if (tail.Length >= maxLength)
        {
            return null;
        }

        var head = slug.Length + tail.Length <= maxLength
            ? slug
            : slug[..(maxLength - tail.Length)].TrimEnd(Separator);
        var suffixed = head + tail;
        return IsWellFormed(suffixed, maxLength) ? suffixed : null;
    }

    // Nothing is cut mid-word where a hyphen is within a few characters of the ceiling; otherwise the ceiling decides and
    // a trailing hyphen comes off.
    private static string Cut(string derived, int maxLength)
    {
        var cut = derived[..maxLength];
        var lastSeparator = cut.LastIndexOf(Separator);
        return (lastSeparator >= maxLength - 12 ? cut[..lastSeparator] : cut).TrimEnd(Separator);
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
