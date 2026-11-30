using System.Globalization;
using System.Text;

namespace PantryPress.Domain.Modules.Accounts.Business;

/// <summary>
/// The rules for an account's display name (POST-004; PP5.19a): what a person is called where their writing is named. Kept
/// exactly as typed, so this only refuses, never repairs; shown encoded, as plain text, wherever it is shown.
/// </summary>
internal static class DisplayNameRules
{
    /// <summary>The most characters a name holds, counted as the column counts them: UTF-16 units.</summary>
    public const int MaxLength = 100;

    public const string Blank = "Type your name, or leave it out.";

    public const string Unreadable = "Take out the line breaks and hidden characters.";

    public static readonly string TooLong =
        $"Use a name of at most {MaxLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    /// <summary>
    /// Whether <paramref name="name"/> is one line of plain text: no control character, no line or paragraph separator, no
    /// half of a surrogate pair, which the database would hand back as another character, and no mark that turns the text
    /// after it around, which would spill out of a byline into the words beside it.
    /// </summary>
    public static bool IsSingleLine(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(c)
                || char.IsControl(c)
                || TurnsTextAround(c)
                || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="name"/> shows something: at least one character that is not a space of some kind, an
    /// invisible or combining mark, or a letter that is drawn as nothing. A name of those alone would be a byline nobody can
    /// see.
    /// </summary>
    public static bool IsWritten(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var rune in name.EnumerateRunes())
        {
            if (!Rune.IsWhiteSpace(rune)
                && !DrawnAsNothing.Contains(rune.Value)
                && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The embedding, override, and isolate marks of right-to-left text, which reorder what follows them.</summary>
    private static bool TurnsTextAround(char c) => c is >= (char)0x202A and <= (char)0x202E or >= (char)0x2066 and <= (char)0x2069;

    /// <summary>The Hangul fillers and the blank Braille pattern: letters and symbols by category, and nothing to see.</summary>
    private static readonly HashSet<int> DrawnAsNothing = [0x115F, 0x1160, 0x3164, 0xFFA0, 0x2800];
}
