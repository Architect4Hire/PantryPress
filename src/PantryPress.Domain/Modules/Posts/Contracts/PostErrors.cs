using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The Posts module's expected failures. Codes are stable (api-contract.md); titles are what a blogger reads.</summary>
public static class PostErrors
{
    /// <summary>
    /// No post on this site has that id: unknown, or another site's - one answer, so an id says nothing about any other
    /// site (tenancy.md).
    /// </summary>
    public static readonly Error PostNotFound = new(
        ErrorKind.NotFound,
        "post-not-found",
        "We couldn't find that post.");

    /// <summary>
    /// The post was changed since the caller read it (PP5.4): nothing was saved, so no edit is lost to the other one
    /// (Template D: no silent last-write-wins).
    /// </summary>
    public static readonly Error PostChanged = new(
        ErrorKind.Conflict,
        "post-changed",
        "This post was changed just now, maybe in another tab. Reload it and try again.");

    /// <summary>
    /// No revision of that post has that id: unknown, another post's, or another site's - one answer again. History is
    /// never rewritten, so a revision that was there is there still; this is an id that never named one.
    /// </summary>
    public static readonly Error RevisionNotFound = new(
        ErrorKind.NotFound,
        "post-revision-not-found",
        "We couldn't find that version of the post.");
}
