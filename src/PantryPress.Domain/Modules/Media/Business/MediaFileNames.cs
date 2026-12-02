using System.Globalization;
using System.Text;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// What an uploaded file's name may be (PP6.2): a name to tell photos apart, kept exactly as the device called it and never
/// part of where the file is kept. Pure. Everything the table would refuse is refused here first, so a request never meets
/// the database's own check (PP6.1).
/// </summary>
internal static class MediaFileNames
{
    /// <summary>Why a name is refused, or none when it may be kept.</summary>
    public static MediaFileNameProblem? Check(string? name)
    {
        // Spaces alone are no name: the table measures without trailing spaces, so it would refuse one, and a blank name
        // tells no photo apart.
        if (string.IsNullOrWhiteSpace(name))
        {
            return MediaFileNameProblem.Missing;
        }

        if (name.Length > MediaLimits.MaxFileNameLength)
        {
            return MediaFileNameProblem.TooLong;
        }

        // Where a file was kept on the device is none of the server's business, and the table refuses either slash.
        if (name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal))
        {
            return MediaFileNameProblem.Path;
        }

        // Half of a surrogate pair is text no encoder can write out.
        if (!IsWellFormed(name))
        {
            return MediaFileNameProblem.Unreadable;
        }

        foreach (var rune in name.EnumerateRunes())
        {
            if (IsHidden(rune))
            {
                return MediaFileNameProblem.HiddenCharacter;
            }
        }

        return null;
    }

    private static bool IsWellFormed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A control character or a line break, which no name shows; or a character that turns the text around (a direction
    /// override or isolate), which can make a program's name, ending in <c>exe</c>, show as one ending in <c>jpg</c>.
    /// </summary>
    private static bool IsHidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        || rune.Value is (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069) or 0x200E or 0x200F or 0x061C;
}

/// <summary>Why a file's name was refused (PP6.2).</summary>
internal enum MediaFileNameProblem
{
    Missing,
    TooLong,
    Path,
    Unreadable,
    HiddenCharacter,
}
