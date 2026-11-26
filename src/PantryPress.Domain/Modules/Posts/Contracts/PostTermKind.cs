namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// What a word a site files its posts under is (POST-004; PP5.5). Both kinds are the blogger's own: a category is the
/// handful of shelves a blog is arranged on, a tag the looser word a post shares with a few others. They differ only in
/// which archive they file a post under (RND-001), so one table holds both and the kind tells them apart. Kebab-case wire
/// names, a wire contract, never renamed.
/// </summary>
public enum PostTermKind
{
    /// <summary>A shelf: few per site, shown in menus (PP8.6), and what a site's starter set offers (PP5.5).</summary>
    Category = 1,

    /// <summary>A looser word: many per site, never in a menu.</summary>
    Tag = 2,
}
