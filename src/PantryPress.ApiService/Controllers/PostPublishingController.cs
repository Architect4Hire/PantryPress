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
/// Publishing a post and taking it down (POST-005, PP-D04; PP5.14). Every route names its site, and the Author policy decides
/// and enters it (tenancy.md rule 4); who may reach the post is the facade's to decide, exactly as for the post itself
/// (SITE-010), so an Author publishes their own posts and anyone else's is a post that is not here.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostPublishingController(IPostPublishingFacade publishing) : ApiControllerBase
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

    /// <summary>
    /// Publishes the post as it was last saved, with the recipes its cards name, if it is still the version the caller read.
    /// </summary>
    [HttpPost(Post + "/publish")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "Freezes what readers will see into a published version that is never changed or removed: the post's words, its "
        + "categories and tags, the photos its body names, its featured and pinnable images with its words for each, and a "
        + "published version of every recipe its cards name, each as it stands. Nothing is live yet: a post first published, or published again after being taken down, is "
        + "publishing until its page is built, and then published - and until the page build exists (PP7) it stays "
        + "publishing; a published post being updated stays published, and its readers see the version before until the "
        + "new page is built. A publish that moves the post from the address readers were last shown leaves a redirect "
        + "there that leads to the post; one that changes its title, summary, body, or a card's recipe sets updatedOn, its "
        + "Updated on date; a new featured or pinnable image alone does not. A first publish does neither. A post waiting for review, or returned, is taken out of review: "
        + "its review becomes none. current is the post as it now stands, whole, with "
        + "the version its next save or publish sends; revision names the published version readers will see. A post "
        + "already published with exactly these words, filing, recipes, and images, and nothing stopping it, changes nothing and "
        + "answers 200 with changed false, whatever version was sent. Read the readiness route for what stops a post being published. If this answer "
        + "is lost, a retry with the same Idempotency-Key gets it again; one without a key is checked again first, as a new "
        + "publish is, and then gets changed false.")]
    [ProducesResponseType<PostPublished>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = Invalid + " A recipe card that names a recipe that is not this blog's own is refused at the card's "
            + "place (body.doc.content[2].attrs.recipeId).")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status403Forbidden,
        ApiProblems.ContentType,
        Description = "email-not-verified: the caller's email address is not confirmed yet; nothing was published. Once it "
            + "is, publish with a new Idempotency-Key, since this answer is replayed for the old one. review-required: the "
            + "blog asks for authors' posts to be reviewed before they go live, and the caller is an author; nothing was "
            + "published - submit the post for review instead.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-not-ready: the readiness check found something that stops the post being published; read the "
            + "readiness route for what, and once it is put right publish with a new Idempotency-Key. " + Changed)]
    public Task<IActionResult> Publish(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        PostPublishingBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => publishing.PublishAsync(
            account,
            siteSlug,
            new PostPublishingRequest(new PostId(postId), body.Version),
            cancellationToken));

    /// <summary>Takes the post down, if it is still the version the caller read. It can be published again.</summary>
    [HttpPost(Post + "/unpublish")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "The post becomes unpublished, and its page is removed once the page build gets to it. Its published versions are "
        + "kept, and its first published date stays for when it is published again. Its review is left as it stands: an "
        + "update waiting for review still waits. A post already taken down changes "
        + "nothing and answers 200 with changed false, whatever version was sent, so a retry with or without its key is "
        + "safe.")]
    [ProducesResponseType<PostUnpublished>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = Invalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-not-published: the post is a draft or set for later, so readers are shown nothing to take down. "
            + Changed)]
    public Task<IActionResult> Unpublish(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        PostPublishingBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => publishing.UnpublishAsync(
            account,
            siteSlug,
            new PostPublishingRequest(new PostId(postId), body.Version),
            cancellationToken));

    private async Task<IActionResult> ForAccount<TValue>(
        Func<AccountId, Task<Domain.Managers.Results.Result<TValue>>> call) =>
        User.TryGetAccountId(out var account) ? OkOr(await call(account)) : Challenge();
}
