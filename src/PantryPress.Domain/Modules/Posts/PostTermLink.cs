using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// One post filed under one category or tag (POST-004; PP5.5): site-owned, and keyed by site on both sides, so the
/// database itself refuses a row that would file one site's post under another site's word - the join is never where a
/// site's posts leak into another's archive.
/// <para>
/// A post's own save writes these rows (PP5.6), inside the post's lock and with the post's version as the token, so the
/// post's words and the words it is filed under move together. Nothing here is a reader's: an archive's contents come from
/// the page data PP8.1 builds from published revisions.
/// </para>
/// </summary>
public sealed class PostTermLink : ISiteOwned
{
    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    public PostId PostId { get; init; }

    public PostTermId PostTermId { get; init; }

    /// <summary>
    /// Where the blogger put it among the post's words of the same kind, from 0, so a post's categories and tags are
    /// shown and described in the order they were chosen. Positions of the two kinds are counted apart, because the kind
    /// is the word's, not the row's.
    /// </summary>
    public int Position { get; set; }
}
