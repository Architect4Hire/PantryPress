namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post's or a word's version as the API carries it (PP5.5): its row version, eight bytes, in standard Base64, in its
/// one spelling. The one writer and reader, so what an answer gives is exactly what a save is read by. The same shape
/// Recipes carries a version in (PP4.11), held here because a module may not reach another's Business.
/// </summary>
internal static class PostVersion
{
    /// <summary>A row version is eight bytes, which the database moves on every update.</summary>
    public const int Length = 8;

    private const int TextLength = 12;

    public static string Write(byte[] version) => Convert.ToBase64String(version);

    /// <summary>The bytes a version names, when it is one <see cref="Write"/> made: exactly those characters, that spelling.</summary>
    public static bool TryRead(string? version, out byte[] bytes)
    {
        bytes = [];
        if (version is not { Length: TextLength })
        {
            return false;
        }

        var buffer = new byte[Length];
        if (!Convert.TryFromBase64String(version, buffer, out var written)
            || written != Length
            || !string.Equals(Write(buffer), version, StringComparison.Ordinal))
        {
            return false;
        }

        bytes = buffer;
        return true;
    }

    /// <summary>
    /// Whether the row is still the one the caller read. Anything else is refused, never saved over edits the caller has
    /// not seen (Template D: no silent last-write-wins).
    /// </summary>
    public static bool IsCurrent(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual) =>
        expected.Length == Length && expected.SequenceEqual(actual);
}
