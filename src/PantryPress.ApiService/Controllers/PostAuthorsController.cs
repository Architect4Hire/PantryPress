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
/// Who a site's posts may be by (POST-004, SITE-010; PP5.19). The route names its site, and the Author policy decides and
/// enters it (tenancy.md rule 4). Read beside a post, so it spends the post read allowance.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostAuthorsController(IPostAuthorsFacade authors) : ApiControllerBase
{
    /// <summary>
    /// The people this caller's posts may be by, a page at a time: for an owner or editor, the blog's active members, any of
    /// whom a post's authorId may name; for an author, themself alone, since theirs is the byline their posts carry.
    /// </summary>
    [HttpGet("sites/{" + SiteAuthorization.SlugRouteValue + "}/post-authors")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostRead)]
    [EndpointDescription(
        "Each is named by the name on their account, which is null while they have not set one. Nothing else about them is "
        + "here: the member list, with addresses and roles, is the owner's alone. Suspended members are not offered. "
        + "A post already by someone who is suspended or has left the blog keeps them, and names them as its authorName, "
        + "though they are not listed here and no other post can be given to them. An author sends no authorId on a new "
        + "post, which is theirs without it. The order is fixed but says nothing, so sort by name to show it. A cursor names "
        + "a position and nothing else - not a site, and not who may read it.")]
    [ProducesResponseType<PostAuthorPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: limit is not a whole number from 1 to 100, or cursor is not one this list gave; "
            + "errors names which.")]
    public async Task<IActionResult> List(
        string siteSlug,
        [FromQuery, Description("How many people at most, 1 to 100. Missing means 50.")] int? limit,
        [FromQuery, Description("The nextCursor of the page before, as given; missing for the first page.")] string? cursor,
        CancellationToken cancellationToken) =>
        User.TryGetAccountId(out var account)
            ? OkOr(await authors.ListAsync(account, siteSlug, new ListPostAuthorsQuery(limit, cursor), cancellationToken))
            : Challenge();
}
