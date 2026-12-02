using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// A post's publish readiness (POST-006; PP5.13): what stands between it and publishing, and what would make it better.
/// Nothing is saved. The route names its site, and the Author policy decides and enters it (tenancy.md rule 4); who may
/// reach the post is the facade's to decide, exactly as for the post itself (SITE-010).
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostReadinessController(IPostReadinessFacade readiness) : ApiControllerBase
{
    private const string Readiness = "sites/{" + SiteAuthorization.SlugRouteValue + "}/posts/{postId:guid}/readiness";

    /// <summary>
    /// What would stop the post being published by the caller, and what would make it better, each in plain words with
    /// where in the post it is.
    /// </summary>
    [HttpGet(Readiness)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostReadiness)]
    [EndpointDescription(
        "Saves nothing, and checks the post as it was last saved: version names which save. ready is true when no item is "
        + "blocking; warnings never stop a post being published. Items come blocking first, then warnings, each code in a "
        + "fixed order, and each code's items in the order a reader meets them. New codes may be added: show an unknown "
        + "code's message as it is and go by its severity. message is plain words for any client to show as it is; path "
        + "names the field (metaDescription) or the place in the body (body.doc.content[3].attrs.alt) as a new post's field "
        + "errors do - a save's carry the same paths under content. - and is null for what is not in the post, the caller's "
        + "own email address. An item about a recipe card carries recipeId, and recipe-search-gap carries recipeIssue, what "
        + "the recipe's search result would lack; both are null otherwise. recipeIssue is only what the recipe itself "
        + "supplies, never image-missing, author-missing, or date-published-missing, which the post gives it. The same "
        + "post, recipes, photos, and caller always get the same answer. photo-unavailable is a photo the post names that this "
        + "blog cannot use, at its place (featuredImage.mediaId, pinnableImage.mediaId, or in the body). "
        + "featured-image-missing is a warning at featuredImage: the post has no featured image, which its recipe cards' "
        + "recipes take as their image too. placeholder-left may also name featuredImage.alt or pinnableImage.alt, and "
        + "image-alt-missing featuredImage.alt. A check reads every recipe the post's cards name, so it has "
        + "a small allowance of its own; past it, wait as long as the 429's Retry-After says.")]
    [ProducesResponseType<PostReadiness>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status404NotFound,
        ApiProblems.ContentType,
        Description = "post-not-found: no post on this site has that id - unknown, another site's, or, for an author, "
            + "someone else's - one answer.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-deleted: the post is in the trash; put it back first.")]
    public async Task<IActionResult> Get(
        string siteSlug,
        [Description("The post's id, as id in the post or the list gives it.")] Guid postId,
        CancellationToken cancellationToken) =>
        User.TryGetAccountId(out var account)
            ? OkOr(await readiness.CheckAsync(account, siteSlug, new PostId(postId), cancellationToken))
            : Challenge();
}
