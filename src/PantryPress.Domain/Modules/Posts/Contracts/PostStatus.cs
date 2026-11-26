namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// Where a post stands with its readers (POST-005; PP5.3). It says what the public sees, not whether the working copy has
/// edits: a published post is still edited, and its readers see its published revision until it is published again
/// (PP-D04). Stored as these numbers, so they never change; on the wire they are kebab-case names (api-contract.md).
/// </summary>
public enum PostStatus
{
    /// <summary>Never published: no reader has seen it.</summary>
    Draft = 0,

    /// <summary>
    /// Not live now, and set to publish at a time of the blogger's choosing, in the site's time zone (PP5.16): a first
    /// publish, or an unpublished post coming back. A live post with an update set for later is still
    /// <see cref="Published"/>; this status never says that.
    /// </summary>
    Scheduled = 1,

    /// <summary>Readers see its published revision (PP5.14).</summary>
    Published = 2,

    /// <summary>Published once and taken down: readers no longer see it, and it can be published again.</summary>
    Unpublished = 3,
}
