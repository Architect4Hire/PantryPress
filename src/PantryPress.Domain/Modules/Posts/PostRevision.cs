using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// A post frozen at one moment (POST-003; PP-D04; PP5.4): its words as one canonical snapshot document, written once and
/// never changed or removed (<see cref="IAppendOnly"/>), so history is never rewritten. A draft revision is a save point
/// the blogger can compare and restore; a published one is what readers see, and what page data is built from (ARCH-004,
/// PP5.14). Editing the post afterwards changes only the working copy, the posts table. Site-owned and private (PP-D06),
/// under its post by <c>(SiteId, PostId)</c>.
/// <para>
/// Autosave does not fill this table: saves close together coalesce, so a burst of typing leaves one revision rather than
/// one every two seconds (<c>PostRevisionRules.CoalescingWindow</c>). Nothing is ever pruned.
/// </para>
/// <para>
/// No account data is frozen here: who wrote a post is the post's, and erasing an account (PP19.11a) must never have to
/// reach an append-only row. A snapshot is never rewritten, so <see cref="SnapshotVersion"/> says which format each one was
/// written in and every format ever written has to stay readable: this build has written only version 1, and a build that
/// writes a second one keeps an arm for the first rather than replacing it, or history stops opening.
/// Its hash is of the snapshot's exact bytes: two revisions with the same hash hold the same words.
/// </para>
/// </summary>
public sealed class PostRevision : ISiteOwned, IAppendOnly
{
    public PostRevisionId Id { get; init; }

    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    public PostId PostId { get; init; }

    /// <summary>Its place among the post's revisions of either kind, from 1, in the order they were made.</summary>
    public int Number { get; init; }

    public PostRevisionKind Kind { get; init; }

    /// <summary>Which format <see cref="Snapshot"/> is written in.</summary>
    public int SnapshotVersion { get; init; }

    /// <summary>The post as canonical JSON, the same bytes for the same words.</summary>
    public string Snapshot { get; init; } = string.Empty;

    /// <summary>SHA-256 of <see cref="Snapshot"/>'s UTF-8 bytes.</summary>
    public byte[] ContentHash { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }
}
