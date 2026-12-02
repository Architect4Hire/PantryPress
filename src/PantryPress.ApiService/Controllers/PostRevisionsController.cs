using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// A post's history (POST-003; PP5.12): the versions kept as it was written, what changed between one and another, and
/// putting one back. Every route names its site, and the Author policy decides and enters it (tenancy.md rule 4); who may
/// reach the post is the facade's to decide, exactly as for the post itself (SITE-010), so an Author's history is their own
/// posts' alone and anyone else's post is one that is not here.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostRevisionsController(IPostRevisionsFacade revisions) : ApiControllerBase
{
    private const string Post = "sites/{" + SiteAuthorization.SlugRouteValue + "}/posts/{postId:guid}";

    private const string List = Post + "/revisions";

    private const string PostIdDescription = "The post's id, as id in the post or the list gives it.";

    private const string RevisionIdDescription = "The version's id, as id in the post's history gives it.";

    private const string PostMissing =
        "post-not-found: no post on this site has that id - unknown, another site's, or, for an author, someone else's - "
        + "one answer.";

    private const string RevisionMissing =
        "post-revision-not-found: that post has no version with that id - unknown, or another post's.";

    private const string KeyInvalid = "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string KeyInUse = "idempotency-key-in-use: the first request with this key is still running.";

    /// <summary>The versions of the post kept as it was written, newest first, a page at a time.</summary>
    [HttpGet(List)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostRead)]
    [EndpointDescription(
        "A version is kept as the post is saved, at most one every few minutes, and one more each time a version is put "
        + "back. Versions are never changed or removed, so a page read once reads the same later; a version kept while the "
        + "list is being paged arrives at the top, never in the middle. A cursor holds a position in a post's history and "
        + "nothing else - not a post, not a site - so send it only with the post it came from.")]
    [ProducesResponseType<PostRevisionPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: limit is not a whole number from 1 to 100, or cursor is not one a post's history "
            + "gave. errors names which.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    public Task<IActionResult> ListRevisions(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        [FromQuery, Description("How many versions at most, 1 to 100. Missing means 20.")] int? limit,
        [FromQuery, Description("The nextCursor of the page before, as given; missing for the first page.")] string? cursor,
        CancellationToken cancellationToken) =>
        ForAccount(
            account => revisions.ListAsync(
                account,
                siteSlug,
                new ListPostRevisionsRequest(new PostId(postId), limit, cursor),
                cancellationToken),
            OkOr);

    /// <summary>
    /// What changed between two versions of the post: each field with both values, and the body block by block. Leave a
    /// side out to compare with the post as it stands now.
    /// </summary>
    [HttpGet(List + "/compare")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostCompare)]
    [EndpointDescription(
        "Every field is listed, changed or not, in a fixed order, each with both values exactly as written. The body is "
        + "listed in the order a reader of the newer side meets it, each block unchanged, added, or removed, with what was "
        + "removed placed where it was; a block edited in place is a removed block followed by an added one. Each block is "
        + "one node of the post's block document, as the post itself carries it. The same two versions always compare the "
        + "same way. A comparison is the dearest read a post has, so it has a small allowance of its own, apart from the "
        + "post's other reads; past it, wait as long as the 429's Retry-After says.")]
    [ProducesResponseType<PostRevisionComparison>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: from or to is not a version id. errors names which.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status404NotFound,
        ApiProblems.ContentType,
        Description = PostMissing + " " + RevisionMissing)]
    public Task<IActionResult> CompareRevisions(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        [FromQuery, Description("The older version's id; missing for the post as it stands now.")] Guid? from,
        [FromQuery, Description("The newer version's id; missing for the post as it stands now.")] Guid? to,
        CancellationToken cancellationToken) =>
        ForAccount(
            account => revisions.CompareAsync(
                account,
                siteSlug,
                new ComparePostRevisionsRequest(
                    new PostId(postId),
                    from is { } older ? new PostRevisionId(older) : null,
                    to is { } newer ? new PostRevisionId(newer) : null),
                cancellationToken),
            OkOr);

    /// <summary>
    /// Puts a version's words back into the post, if it is still the version the caller read, and answers with the post
    /// as it now stands. The words it replaces are kept as a version first, so putting that one back undoes this, unless it
    /// shows a photo the blog may no longer use.
    /// </summary>
    [HttpPost(List + "/{revisionId:guid}/restore")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostSave)]
    [EndpointDescription(
        "The title, excerpt, body, and what search engines show come back; the web address, the byline, the categories and "
        + "tags, the featured and pinnable images, and where the post stands stay as they are. current is the post as it now stands, whole, with the version "
        + "to send with its next save, and kept names the version that holds the words this replaced - put it back to undo, "
        + "unless it shows a photo this blog can no longer use. A version whose words the post already holds changes nothing "
        + "and answers 200 with changed false. If this answer is "
        + "lost, a retry with the same Idempotency-Key gets it again; a retry without one meets a post that has moved and is "
        + "answered post-changed, with the version already back - read the post to see it.")]
    [ProducesResponseType<PostRevisionRestored>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a post gave; revisionId is all zeros; a recipe "
            + "card the version shows "
            + "names a recipe that is no longer this blog's own, at that card's place (body.doc.content[2].attrs.recipeId); or "
            + "the version shows a photo the post does not name now that is not one this blog can use, at that photo's place "
            + "(body.doc.content[2].attrs.mediaId, body.doc.content[3].attrs.images[1].mediaId). This answer is replayed for "
            + "the key it was given; ask again with a new Idempotency-Key. "
            + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status404NotFound,
        ApiProblems.ContentType,
        Description = PostMissing + " " + RevisionMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-changed: the post was changed since this version was read - by someone else, or by this "
            + "restore's own first attempt when it was retried without its key; nothing was saved - read it again and try "
            + "again with a new Idempotency-Key, since this answer is replayed for the old one. post-deleted: the post is in "
            + "the trash; put it back first. " + KeyInUse)]
    public Task<IActionResult> RestoreRevision(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        [Description(RevisionIdDescription)] Guid revisionId,
        RestorePostRevisionBody body,
        CancellationToken cancellationToken) =>
        ForAccount(
            account => revisions.RestoreAsync(
                account,
                siteSlug,
                new RestorePostRevisionRequest(new PostId(postId), new PostRevisionId(revisionId), body.Version),
                cancellationToken),
            OkOr);

    private async Task<IActionResult> ForAccount<TResult>(
        Func<AccountId, Task<TResult>> call,
        Func<TResult, IActionResult> map) =>
        User.TryGetAccountId(out var account) ? map(await call(account)) : Challenge();
}
