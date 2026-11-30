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
/// The review workflow (POST-010, SITE-010; PP5.17): an author submits a post for review, and an Editor or Owner approves it,
/// which publishes it now, or returns it with a note. Every route names its site, and its policy decides and enters it
/// (tenancy.md rule 4); who may reach the post is the facade's to decide, exactly as for the post itself, so an Author
/// submits their own posts and anyone else's is a post that is not here.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostReviewController(IPostReviewFacade review) : ApiControllerBase
{
    private const string Post = "sites/{" + SiteAuthorization.SlugRouteValue + "}/posts/{postId:guid}";

    private const string PostIdDescription = "The post's id, as id in the post or the list gives it.";

    private const string PostMissing =
        "post-not-found: no post on this site has that id - unknown, another site's, or, for an author, someone else's - "
        + "one answer.";

    private const string Invalid =
        "validation-failed: version is missing or not one a post gave. errors names it. "
        + "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string Changed =
        "post-changed: the post was saved by someone since it was read; nothing was done - read it again and try again "
        + "with a new Idempotency-Key, since every refusal is replayed for the key it was given. post-deleted: the post is "
        + "in the trash; put it back first. idempotency-key-in-use: the first request with this key is still running.";

    private const string NotSubmitted =
        "post-not-submitted: the post isn't waiting for review - never submitted, or approved, returned, published, set "
        + "for later, or deleted since; nothing was done. ";

    private const string ReviewersOnly =
        "site-role-required: only an editor or owner reviews posts.";

    /// <summary>Asks for the post to be reviewed by an editor or owner, if it is still the version the caller read.</summary>
    [HttpPost(Post + "/submit")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "The post's review becomes submitted, and any note a reviewer sent back before goes; it is not published, and "
        + "readers see exactly what its status says. Any member who reaches the post may submit it, whether or not the blog "
        + "asks for review; while it does (the site's reviewRequired), this is how an author's post goes live. The post can "
        + "still be edited while it waits: an approval publishes only the version its reviewer read. A post already "
        + "submitted changes nothing and answers 200 with changed false, whatever version was sent and whatever was edited "
        + "since, so a retry with or without its key is safe. Shares the publish allowance.")]
    [ProducesResponseType<PostReviewed>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = Invalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status403Forbidden,
        ApiProblems.ContentType,
        Description = "email-not-verified: the caller's email address is not confirmed yet; nothing was submitted. Once it "
            + "is, submit with a new Idempotency-Key, since this answer is replayed for the old one.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-scheduled: the post is set to publish later; cancel its time first. post-not-ready: the "
            + "readiness check found something that stops the post being published, so no reviewer is asked to approve it; "
            + "read the readiness route for what. " + Changed)]
    public Task<IActionResult> Submit(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        PostPublishingBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => review.SubmitAsync(
            account,
            siteSlug,
            new PostPublishingRequest(new PostId(postId), body.Version),
            cancellationToken));

    /// <summary>
    /// Approves a post waiting for review: publishes it now, as the publish route does, and takes it out of review.
    /// </summary>
    [HttpPost(Post + "/approve")]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "An editor's or owner's approval. The post is published exactly as the publish route publishes it - the same "
        + "answer, the same readiness check, the approver's own confirmed address - if it is still the version the "
        + "approver read, and its review becomes none in the same commit, even for an update that shows readers nothing "
        + "new. To approve a post for later, set its time with the schedule route instead, which also takes it out of "
        + "review. If this answer is lost, a retry with the same Idempotency-Key gets it again; one without a key is "
        + "answered post-not-submitted, since the post is no longer waiting. Shares the publish allowance.")]
    [ProducesResponseType<PostPublished>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = Invalid + " A recipe card that names a recipe that is not this blog's own is refused at the card's "
            + "place (body.doc.content[2].attrs.recipeId).")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status403Forbidden,
        ApiProblems.ContentType,
        Description = ReviewersOnly + " email-not-verified: the approver's email address is not confirmed yet; nothing was "
            + "published.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = NotSubmitted + "post-not-ready: the readiness check found something that stops the post being "
            + "published; read the readiness route for what. " + Changed)]
    public Task<IActionResult> Approve(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        PostPublishingBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => review.ApproveAsync(
            account,
            siteSlug,
            new PostPublishingRequest(new PostId(postId), body.Version),
            cancellationToken));

    /// <summary>Returns a post waiting for review to its author, with a note, if it is still the version the caller read.</summary>
    [HttpPost(Post + "/return")]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "An editor's or owner's return. The post's review becomes returned, with reviewNote holding the note exactly as "
        + "written (none when it is missing, empty, or only white space), and nothing is published. Its author changes it and submits it "
        + "again. If this answer is lost, a retry with the same Idempotency-Key gets it again; one without a key is "
        + "answered post-not-submitted. Shares the publish allowance.")]
    [ProducesResponseType<PostReviewed>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = Invalid + " A note longer than 1,000 characters, or holding a character that cannot be kept, is "
            + "refused at note.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ApiProblems.ContentType, Description = ReviewersOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ApiProblems.ContentType, Description = NotSubmitted + Changed)]
    public Task<IActionResult> Return(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        ReturnPostBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => review.ReturnAsync(
            account,
            siteSlug,
            new ReturnPostRequest(new PostId(postId), body.Version, body.Note),
            cancellationToken));

    private async Task<IActionResult> ForAccount<TValue>(
        Func<AccountId, Task<Domain.Managers.Results.Result<TValue>>> call) =>
        User.TryGetAccountId(out var account) ? OkOr(await call(account)) : Challenge();
}
