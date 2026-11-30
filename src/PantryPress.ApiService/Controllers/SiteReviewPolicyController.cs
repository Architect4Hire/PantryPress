using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// The Owner's review policy (POST-010, SITE-010; PP5.17): whether Authors' posts are reviewed before they go live. The route
/// names its site, and the Owner policy decides and enters it (tenancy.md rule 4). Who may publish is a membership matter,
/// so a change spends the member-change allowance.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class SiteReviewPolicyController(ISiteReviewPolicyFacade policy) : ApiControllerBase
{
    /// <summary>Turns the review policy on or off. The site's reviewRequired reads it.</summary>
    [HttpPut("sites/{" + SiteAuthorization.SlugRouteValue + "}/review-policy")]
    [Authorize(Policy = SitePolicies.SiteOwner)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.SiteMemberChange)]
    [EndpointDescription(
        "While reviewRequired is true, an author's publish and schedule are refused with review-required, and an author "
        + "submits a post for review instead, which an editor or owner approves or returns; editors and owners publish as "
        + "before. A schedule an author set before it was turned on is missed when its time comes, and nothing is "
        + "published. Turning it off leaves posts waiting for review waiting: they can still be approved or returned, and "
        + "their authors can now publish them. Setting the value the site already holds changes nothing and answers 200 "
        + "with changed false, so a retry with or without its key is safe. A change is recorded in the site's audit log.")]
    [ProducesResponseType<SiteReviewPolicy>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: reviewRequired is missing or not true or false; errors names it. "
            + "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "site-changed: another change to the site landed at the same moment and nothing was set; read the "
            + "site and try again with a new Idempotency-Key, since this answer is replayed for the old one. "
            + "idempotency-key-in-use: the first request with this key is still running.")]
    public async Task<IActionResult> Set(
        string siteSlug,
        SetReviewPolicyRequest request,
        CancellationToken cancellationToken) =>
        User.TryGetAccountId(out var account)
            ? OkOr(await policy.SetAsync(account, siteSlug, request, cancellationToken))
            : Challenge();
}
