using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// The anchors of one post's body (PP7.3): its headings' ids, made from their words, and its recipe cards' anchors,
/// <c>recipe-1</c>, <c>recipe-2</c>, ... in order. One instance serves one body, so no two anchors in it are the same, and the
/// same body always gets the same anchors.
/// <para>
/// A heading's id is its words in lower-case ASCII joined by hyphens - a Latin letter's accent set aside from a table of its
/// own, never the operating system's normalization, so the Worker on Linux writes what the tests on Windows read
/// (<c>Crème brûlée</c> is <c>creme-brulee</c>), apostrophes dropped (<c>Grandma's pie</c> is <c>grandmas-pie</c>), at
/// most <see cref="MaxHeadingIdLength"/> long - or <c>section</c> when nothing of it is left. One that is taken or reserved
/// (<see cref="IsReserved"/>) counts up from <c>-2</c>, from <c>heading-</c> and its words where counting up would still be
/// reserved.
/// </para>
/// </summary>
internal sealed partial class BodyAnchors
{
    public const int MaxHeadingIdLength = 60;

    /// <summary>
    /// The ids the page around a body may use (the layout shell, PP7.5, and the post page, PP7.6), and the globals the
    /// allow-listed scripts (PP-D11) read from <c>window</c>, where an element's id would stand in for them: never a
    /// heading's, so a heading called "Comments" never takes the place a link to the comments goes to.
    /// </summary>
    public static IReadOnlyList<string> ShellIds { get; } =
    [
        "main", "content", "top", "header", "footer", "nav", "navigation", "menu", "search", "sidebar", "skip",
        "comments", "ratings", "rating", "newsletter", "subscribe", "share", "print", "jump", "recipe",
        "adsbygoogle", "googletag", "gtag", "ga", "turnstile",
    ];

    // U+00C0 to U+017F, Latin-1 Supplement and Latin Extended-A: each letter in lower-case ASCII, null for the two signs.
    private static readonly string?[] Latin =
    [
        "a", "a", "a", "a", "a", "a", "ae", "c", "e", "e", "e", "e", "i", "i", "i", "i",
        "d", "n", "o", "o", "o", "o", "o", null, "o", "u", "u", "u", "u", "y", "th", "ss",
        "a", "a", "a", "a", "a", "a", "ae", "c", "e", "e", "e", "e", "i", "i", "i", "i",
        "d", "n", "o", "o", "o", "o", "o", null, "o", "u", "u", "u", "u", "y", "th", "y",
        "a", "a", "a", "a", "a", "a", "c", "c", "c", "c", "c", "c", "c", "c", "d", "d",
        "d", "d", "e", "e", "e", "e", "e", "e", "e", "e", "e", "e", "g", "g", "g", "g",
        "g", "g", "g", "g", "h", "h", "h", "h", "i", "i", "i", "i", "i", "i", "i", "i",
        "i", "i", "ij", "ij", "j", "j", "k", "k", "k", "l", "l", "l", "l", "l", "l", "l",
        "l", "l", "l", "n", "n", "n", "n", "n", "n", "n", "n", "n", "o", "o", "o", "o",
        "o", "o", "oe", "oe", "r", "r", "r", "r", "r", "r", "s", "s", "s", "s", "s", "s",
        "s", "s", "t", "t", "t", "t", "t", "t", "u", "u", "u", "u", "u", "u", "u", "u",
        "u", "u", "u", "u", "w", "w", "y", "y", "y", "z", "z", "z", "z", "z", "z", "s",
    ];

    private readonly HashSet<string> taken = new(StringComparer.Ordinal);
    private int cards;

    /// <summary>
    /// Whether no heading may have <paramref name="id"/>: one of <see cref="ShellIds"/>, or a recipe card's anchor and
    /// anything a card may add under it (<c>recipe-1</c>, <c>recipe-1-steps</c>; PP7.7). The sanitizer holds every id to it.
    /// </summary>
    public static bool IsReserved(string id) => RecipeCardFamily().IsMatch(id) || ShellIds.Contains(id, StringComparer.Ordinal);

    /// <summary>The next recipe card's anchor.</summary>
    public string NextRecipeCard()
    {
        var anchor = $"recipe-{++cards}";
        taken.Add(anchor);
        return anchor;
    }

    /// <summary>An id for a heading with these words, unique in this body.</summary>
    public string ForHeading(string words)
    {
        var id = Slug(words);
        if (IsFree(id))
        {
            return Take(id);
        }

        // "recipe" or "recipe-1-…" counted up would still be a card's, so it counts from a stem no reservation names.
        var stem = IsReserved($"{id}-2") ? $"heading-{id}" : id;
        if (stem != id && IsFree(stem))
        {
            return Take(stem);
        }

        for (var n = 2; ; n++)
        {
            var candidate = $"{stem}-{n.ToString(CultureInfo.InvariantCulture)}";
            if (IsFree(candidate))
            {
                return Take(candidate);
            }
        }
    }

    internal static string Slug(string words)
    {
        var slug = new StringBuilder(MaxHeadingIdLength);
        var gap = false;
        foreach (var c in words)
        {
            var letters = Letters(c);
            if (letters is null)
            {
                gap = slug.Length > 0;
                continue;
            }

            if (letters.Length == 0)
            {
                continue;
            }

            if (gap)
            {
                slug.Append('-');
                gap = false;
            }

            slug.Append(letters);
        }

        var text = slug.ToString();
        if (text.Length > MaxHeadingIdLength)
        {
            text = text[..MaxHeadingIdLength].TrimEnd('-');
        }

        return text.Length == 0 ? "section" : text;
    }

    // What one character becomes: ASCII letters for a letter or digit, nothing for an apostrophe or a combining accent
    // (words typed already decomposed), or null for anything that separates words.
    private static string? Letters(char c)
    {
        if (char.IsAsciiLetterOrDigit(c))
        {
            return char.ToLowerInvariant(c).ToString();
        }

        if (c is >= (char)0x00C0 and <= (char)0x017F)
        {
            return Latin[c - 0x00C0];
        }

        return c is '\'' or (char)0x2019 || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark
            ? string.Empty
            : null;
    }

    private bool IsFree(string id) => !taken.Contains(id) && !IsReserved(id);

    private string Take(string id)
    {
        taken.Add(id);
        return id;
    }

    [GeneratedRegex(@"\Arecipe-[0-9]+(?:-[a-z0-9-]*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex RecipeCardFamily();
}
