namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The template placeholders a post may still hold (content.md; SITE-012): words in double square brackets,
/// <c>[[like this]]</c>, which a template marks for the blogger to replace and which block publishing until they are. Pure.
/// </summary>
internal static class BlockPlaceholders
{
    /// <summary>
    /// Whether <paramref name="text"/> holds a placeholder: <c>[[</c>, then at least one character that is not a square
    /// bracket, then <c>]]</c>. Brackets with nothing between them, or with brackets of their own inside, are left alone,
    /// so <c>[[]]</c> is no placeholder and <c>[[[x]]]</c> holds one, <c>[[x]]</c>.
    /// </summary>
    public static bool Contains(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var start = text.IndexOf("[[", StringComparison.Ordinal);
        while (start >= 0)
        {
            var i = start + 2;
            while (i < text.Length && text[i] is not ('[' or ']'))
            {
                i++;
            }

            if (i > start + 2 && i + 1 < text.Length && text[i] == ']' && text[i + 1] == ']')
            {
                return true;
            }

            start = text.IndexOf("[[", start + 1, StringComparison.Ordinal);
        }

        return false;
    }
}
