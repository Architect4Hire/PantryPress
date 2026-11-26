using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// A category or a tag of one site (POST-004; PP5.5): the words a blogger files posts under. Site-owned and private
/// (PP-D06): the global filter and the save's stamp keep it to its site. Both kinds are one table, told apart by
/// <see cref="Kind"/>, because they differ only in which archive they file a post under (RND-001) - never a hierarchy, so
/// no parent and no nesting (PP-D18).
/// <para>
/// This is the working copy, which page data never reads (ARCH-004): what a reader sees of a shelf comes from the
/// taxonomy page data PP8.1 builds after a publish. Which posts are filed here is <see cref="PostTermLink"/>, written by
/// a post's save (PP5.6).
/// </para>
/// <para>
/// No account data at all, so erasing an account never reaches a word. There is no foreign key to the sites table, so
/// erasing a site lists this table and its filings itself (PP19.11a), the filings first.
/// </para>
/// </summary>
public sealed class PostTerm : ISiteOwned
{
    public PostTermId Id { get; init; }

    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    /// <summary>Whether it is a category or a tag. Settled when it is made; nothing moves a word from one to the other.</summary>
    public PostTermKind Kind { get; init; }

    /// <summary>As the blogger wrote it, never trimmed. Two words of a kind may share a name; their addresses may not.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Its address on the site, under the prefix PP8 gives taxonomy archives: unique among the site's words of the same
    /// kind, so a category and a tag may share one. Stable: a rename never moves it, and changing it is its own deliberate
    /// edit, which leaves no redirect behind yet (PP5.15).
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Plain text, as the blogger wrote it: the sentence or two its archive page opens with (PP8.3).</summary>
    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The concurrency token: the database moves it on every update, and a save from a stale read fails.</summary>
    public byte[] Version { get; set; } = [];
}
