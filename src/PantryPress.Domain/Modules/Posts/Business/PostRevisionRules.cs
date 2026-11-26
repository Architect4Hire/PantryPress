using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The rules of a post's draft history (POST-003, PNFR-007; PP5.4), which the facade applies under the post's lock. Pure:
/// every decision is a function of what was read, the snapshot's bytes, and the time it was read at.
/// </summary>
internal static class PostRevisionRules
{
    /// <summary>A post's version is its row version: eight bytes the database moves on every update.</summary>
    public const int VersionLength = 8;

    /// <summary>
    /// How close two saves have to be for the later one to belong with the revision already there (POST-003's coalescing).
    /// The editor has no Save button and autosaves within two seconds of a pause (PNFR-007), so without this a morning's
    /// typing would leave a thousand revisions and no history anyone could read. Five minutes of continuous writing leaves
    /// one revision; the working copy still holds every word, saved or not.
    /// </summary>
    public static readonly TimeSpan CoalescingWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether the post is still the one the caller read. Anything else is refused, never frozen with edits the caller has
    /// not seen (Template D: no silent last-write-wins).
    /// </summary>
    public static bool IsCurrent(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual) =>
        expected.Length == VersionLength && expected.SequenceEqual(actual);

    /// <summary>
    /// Whether saving again would only repeat the latest revision of the same kind: the same bytes, so the same words. A
    /// repeat adds nothing, however long ago that revision was made, so a retried save is safe and a post saved without a
    /// word changed never grows its history.
    /// </summary>
    public static bool IsRepeat(ReadOnlySpan<byte> latestOfKind, ReadOnlySpan<byte> hash) =>
        !latestOfKind.IsEmpty && latestOfKind.SequenceEqual(hash);

    /// <summary>
    /// Whether a save made at <paramref name="now"/> belongs with a revision made at <paramref name="latestAt"/> rather
    /// than beside it. A clock that has gone backwards reads as "belongs with it", so no revision is ever dated before the
    /// one it follows.
    /// </summary>
    public static bool BelongsWith(DateTimeOffset latestAt, DateTimeOffset now) => now - latestAt < CoalescingWindow;

    /// <summary>The next revision's number, counting both kinds, from 1.</summary>
    public static int NextNumber(int? latest) => checked((latest ?? 0) + 1);

    /// <summary>The revision that freezes <paramref name="document"/> as <paramref name="kind"/>, under its number.</summary>
    public static PostRevision NewRevision(
        PostRevisionId id,
        PostId post,
        int number,
        PostRevisionKind kind,
        PostSnapshotDocument document,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new PostRevision
        {
            Id = id,
            PostId = post,
            Number = number,
            Kind = kind,
            SnapshotVersion = PostSnapshotJson.CurrentVersion,
            Snapshot = document.Json,
            ContentHash = document.Hash,
            CreatedAt = now,
        };
    }

    /// <summary>
    /// What the post would say with <paramref name="wanted"/>'s words put back: that revision's words, under the post's own
    /// id and its address as it stands. A restore never moves the slug - changing a published post's slug leaves a 301
    /// behind (POST-007, PP5.15), and a slug another post has taken since would refuse a restore for a reason the history
    /// screen cannot fix - so the address a reader knows is only ever changed on purpose, in the editor.
    /// </summary>
    public static PostSnapshot Restored(PostSnapshot current, PostSnapshot wanted)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(wanted);
        return wanted with { Id = current.Id, Slug = current.Slug };
    }

    /// <summary>
    /// Writes <paramref name="snapshot"/>'s words into the working copy. The slug is not written (see
    /// <see cref="Restored"/>), and neither is the status, the author, or any publishing time: a restore brings back what
    /// the post said, never where it stands. The body goes through <c>Post.SetBody</c>, so what is stored is the canonical
    /// form like every other save.
    /// </summary>
    public static void Apply(PostSnapshot snapshot, Post post, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(post);
        post.Title = snapshot.Title;
        post.Excerpt = snapshot.Excerpt;
        post.SeoTitle = snapshot.SeoTitle;
        post.MetaDescription = snapshot.MetaDescription;
        post.CanonicalUrl = snapshot.CanonicalUrl;
        post.SetBody(snapshot.Body);
        post.UpdatedAt = now;
    }
}

/// <summary>The latest revision of a kind, as much of it as deciding the next one needs.</summary>
internal sealed record PostRevisionHead(PostRevisionId Id, int Number, byte[] ContentHash, DateTimeOffset CreatedAt);

/// <summary>A revision's stored snapshot, as a compare or a restore reads it.</summary>
internal sealed record PostRevisionContent(PostRevisionId Id, int Number, int SnapshotVersion, string Snapshot, DateTimeOffset CreatedAt);

/// <summary>One revision as a history page reads it: no snapshot, because a page of bodies would be megabytes.</summary>
internal sealed record PostRevisionListed(PostRevisionId Id, int Number, PostRevisionKind Kind, DateTimeOffset CreatedAt);
