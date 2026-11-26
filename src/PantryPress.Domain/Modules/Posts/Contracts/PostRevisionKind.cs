namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// What a post revision is (POST-003, POST-005; PP5.4). Both kinds are frozen copies of the post as it was written, and
/// neither is ever changed or removed once written; the numbers are stored and never change. Kebab-case wire names, a wire
/// contract, never renamed.
/// </summary>
public enum PostRevisionKind
{
    /// <summary>
    /// A save point of a draft nobody has published: what revision history lists, compares, and restores (POST-003). Kept,
    /// never shown to a reader.
    /// </summary>
    Draft = 1,

    /// <summary>
    /// What readers see: the one kind page data is built from (ARCH-004, PP-D04). Publishing writes it (PP5.14); nothing in
    /// PP5.4 does.
    /// </summary>
    Published = 2,
}
