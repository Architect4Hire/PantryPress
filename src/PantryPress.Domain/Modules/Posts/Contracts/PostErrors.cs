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
        "This post is in the trash. Put it back first.");

    /// <summary>
    /// Only a post no reader sees is deleted (PP5.6, PP5.14): a draft, or one taken down. One readers see, or are about to -
    /// published, on its way, or set for later - is taken down first, so taking a post away from its readers is always a
    /// decision of its own. The title names both ways back, because a post set for later is cancelled, not unpublished
    /// (PP5.16): unpublishing one answers <see cref="PostNotPublished"/>.
    /// </summary>
    public static readonly Error PostNotDraft = new(
        ErrorKind.Conflict,
        "post-not-draft",
        "Readers see this post, or soon will. Unpublish it, or cancel its scheduled time, then delete it.");

    /// <summary>
    /// The readiness check found something that stops the post being published (POST-006; PP5.14): nothing was published.
    /// What it found is the readiness route's answer, which a client reads again to show it.
    /// </summary>
    public static readonly Error PostNotReady = new(
        ErrorKind.Conflict,
        "post-not-ready",
        "This post isn't ready to publish yet. Fix what the checklist shows, then publish.");

    /// <summary>
    /// A post readers are shown, or soon will be, is never set for later or has a schedule to cancel (PP5.16): scheduling
    /// is for a post no reader sees yet - a draft, or one taken down - and an update to a live post is published now.
    /// </summary>
    public static readonly Error PostAlreadyLive = new(
        ErrorKind.Conflict,
        "post-already-live",
        "Readers see this post, or soon will, so it has no time to set or cancel. Publish an update now instead.");

    /// <summary>
    /// The blog asks for Authors' posts to be reviewed before they go live (POST-010; PP5.17), and the caller is an Author:
    /// nothing was published or set for later. The way on is to submit the post for review.
    /// </summary>
    public static readonly Error ReviewRequired = new(
        ErrorKind.Forbidden,
        "review-required",
        "This blog asks for posts to be reviewed before they go live. Submit it for review instead.");

    /// <summary>
    /// The post is not waiting for review (PP5.17): it was never submitted, or was already approved, returned, published, set
    /// for later, or deleted since. Nothing was done.
    /// </summary>
    public static readonly Error PostNotSubmitted = new(
        ErrorKind.Conflict,
        "post-not-submitted",
        "This post isn't waiting for review. Reload it to see where it stands.");

    /// <summary>
    /// The post is set to publish later (PP5.17), so it is not submitted for review: its time is cancelled first, which a
    /// blog that asks for review leaves to an Editor or Owner to choose again.
    /// </summary>
    public static readonly Error PostScheduled = new(
        ErrorKind.Conflict,
        "post-scheduled",
        "This post is set to publish later. Cancel its scheduled time first, then submit it for review.");

    /// <summary>A post no reader is shown cannot be taken down (PP5.14): a draft, or one already set to publish later.</summary>
    public static readonly Error PostNotPublished = new(
        ErrorKind.Conflict,
        "post-not-published",
        "This post isn't published, so there is nothing to take down.");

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
