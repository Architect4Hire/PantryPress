using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The Posts module's expected failures. Codes are stable (api-contract.md); titles are what a blogger reads.</summary>
public static class PostErrors
{
    /// <summary>
    /// No post on this site has that id: unknown, another site's, or - for an Author, who sees only their own posts
    /// (SITE-010; PP5.6) - someone else's. One answer, so an id says nothing about any other site, and no refusal tells an
    /// Author a post is there (tenancy.md).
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
    /// Another of the site's posts is already at that address (POST-007; PP5.6). An address the blogger chose is never
    /// quietly given to a second post, because a post's address is what its readers and search engines hold.
    /// </summary>
    public static readonly Error PostSlugTaken = new(
        ErrorKind.Conflict,
        "post-slug-taken",
        "Another post already uses that web address. Pick a different one.");

    /// <summary>
    /// The post was deleted (PP5.6). Its words are kept, and putting it back is one request, but nothing is edited while
    /// it is in the trash.
    /// </summary>
    public static readonly Error PostDeleted = new(
        ErrorKind.Conflict,
        "post-deleted",
        "This post is in the trash. Put it back before editing it.");

    /// <summary>
    /// Only a post no reader has seen is deleted outright (PP5.6): one that has been published is unpublished first
    /// (PP5.14), so taking a post away from its readers is always a decision of its own.
    /// </summary>
    public static readonly Error PostNotDraft = new(
        ErrorKind.Conflict,
        "post-not-draft",
        "This post has been published. Unpublish it first, then delete it.");

    /// <summary>
    /// No revision of that post has that id: unknown, another post's, or another site's - one answer again. History is
    /// never rewritten, so a revision that was there is there still; this is an id that never named one.
    /// </summary>
    public static readonly Error RevisionNotFound = new(
        ErrorKind.NotFound,
        "post-revision-not-found",
        "We couldn't find that version of the post.");

    /// <summary>
    /// No category on this site has that id: unknown, another site's, or a tag's id - one answer, so an id says nothing
    /// about any other site or kind (tenancy.md).
    /// </summary>
    public static readonly Error CategoryNotFound = new(
        ErrorKind.NotFound,
        "category-not-found",
        "We couldn't find that category.");

    /// <inheritdoc cref="CategoryNotFound"/>
    public static readonly Error TagNotFound = new(
        ErrorKind.NotFound,
        "tag-not-found",
        "We couldn't find that tag.");

    /// <summary>
    /// Another of the site's categories is already at that address (PP5.5). A slug is stable, so a second word is never
    /// quietly given a different one.
    /// </summary>
    public static readonly Error CategorySlugTaken = new(
        ErrorKind.Conflict,
        "category-slug-taken",
        "Another category already uses that web address. Pick a different one.");

    /// <inheritdoc cref="CategorySlugTaken"/>
    public static readonly Error TagSlugTaken = new(
        ErrorKind.Conflict,
        "tag-slug-taken",
        "Another tag already uses that web address. Pick a different one.");

    /// <summary>
    /// The category was changed since the caller read it: nothing was saved, so no edit is lost to the other one
    /// (Template D: no silent last-write-wins).
    /// </summary>
    public static readonly Error CategoryChanged = new(
        ErrorKind.Conflict,
        "category-changed",
        "This category was changed just now, maybe in another tab. Reload it and try again.");

    /// <inheritdoc cref="CategoryChanged"/>
    public static readonly Error TagChanged = new(
        ErrorKind.Conflict,
        "tag-changed",
        "This tag was changed just now, maybe in another tab. Reload it and try again.");

    /// <summary>The answer for a category or tag of <paramref name="kind"/> that no id of this site names.</summary>
    public static Error NotFound(PostTermKind kind) => kind is PostTermKind.Category ? CategoryNotFound : TagNotFound;

    /// <summary>The answer when another word of <paramref name="kind"/> already holds the address asked for.</summary>
    public static Error SlugTaken(PostTermKind kind) => kind is PostTermKind.Category ? CategorySlugTaken : TagSlugTaken;

    /// <summary>The answer when the word of <paramref name="kind"/> has changed since it was read.</summary>
    public static Error Changed(PostTermKind kind) => kind is PostTermKind.Category ? CategoryChanged : TagChanged;
}
