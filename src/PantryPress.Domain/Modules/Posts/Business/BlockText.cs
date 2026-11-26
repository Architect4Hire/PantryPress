namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// What a block document's text may hold (POST-001; PP5.2). The blogger's words are kept exactly, so this only refuses,
/// never repairs. The same rule as <c>RecipeText.IsWellFormed</c> on one line, held here because a module may not reach
/// another's Business: a change to one is a change to both.
/// </summary>
public static class BlockText
{
    /// <summary>
    /// Whether <paramref name="text"/> is well-formed UTF-16 with no control character but a tab. Half of a surrogate pair
    /// is refused, never stored: SqlClient would read it back as U+FFFD, and the words would no longer be the blogger's.
    /// A paragraph holds no line break: the editor has none to give it.
    /// </summary>
    public static bool IsWellFormed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c) || (char.IsControl(c) && c != '\t'))
            {
                return false;
            }
        }

        return true;
    }
}
