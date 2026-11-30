namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// Where a post stands with the blog's reviewers (POST-010; PP5.17): a column of its own beside <see cref="PostStatus"/>,
/// never a status, because a post waiting for review may be a draft, one taken down, or an update to a live post, and its
/// readers see exactly what its status says meanwhile. Stored as these numbers, so they never change; on the wire they are
/// kebab-case names (api-contract.md).
/// </summary>
public enum PostReviewState
{
    /// <summary>Not waiting for anyone: never submitted, or approved, published, set for later, or deleted since.</summary>
    None = 0,

    /// <summary>Its author asked for it to be reviewed; an Editor or Owner approves it, which publishes it, or returns it.</summary>
    Submitted = 1,

    /// <summary>A reviewer sent it back, with a note when they wrote one; its author changes it and submits it again.</summary>
    Returned = 2,
}
