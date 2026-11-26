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
/// A site's categories (POST-004; PP5.5): the shelves its posts are arranged on. Every route names its site, and the
/// route's policy decides and enters it (tenancy.md rule 4); a category is named by its id within that site alone, so
/// another site's category is no category here. Every member reads them, because the editor's sidebar offers them;
/// changing them is an Editor's or an Owner's, because a shelf belongs to the site rather than to one post's author.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class CategoriesController(IPostTermsFacade terms) : ApiControllerBase
{
    private const string List = "sites/{" + SiteAuthorization.SlugRouteValue + "}/categories";

    // The id is a GUID, so no word of this surface's own beside it (categories/suggestions) is ever read as one.
    private const string One = List + "/{categoryId:guid}";

    private const string Suggestions = List + "/suggestions";

    private const string IdDescription = "The category's id, as id in the category or the list gives it.";

    private const string Missing =
        "category-not-found: no category on this site has that id - unknown, another site's, or a tag's - one answer.";

    private const string Taken = "category-slug-taken: another of this site's categories already holds that web address.";

    private const string KeyInvalid = "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string KeyInUse = "idempotency-key-in-use: the first request with this key is still running.";

    private const string Fields =
        "errors names each field: a missing name, or one of only white space; a name longer than 60 characters; a name or "
        + "description holding a line break, a control character, or half of a surrogate pair; a description of only white "
        + "space or longer than 500 characters; a slug that is not 1 to 100 lowercase letters, numbers, and single hyphens; "
        + "or, when no slug was sent, a name with no letters or numbers to make one from.";

    /// <summary>The site's categories, by name, a page at a time.</summary>
    [HttpGet(List)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostTermRead)]
    [EndpointDescription(
        "A category added or renamed while the list is being paged moves in it, so it may be missed or shown twice; "
        + "nothing else moves. A cursor names a position and nothing else: one from another list only positions this one, "
        + "which is this site's categories alone.")]
    [ProducesResponseType<PostTermPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: limit is not a whole number from 1 to 100, or cursor is not one this API wrote; "
            + "errors names which.")]
    public async Task<IActionResult> ListCategories(
        [FromQuery, Description("How many categories at most, 1 to 100. Missing means 50.")] int? limit,
        [FromQuery, Description("The nextCursor of the page before, as given; missing for the first page.")] string? cursor,
        CancellationToken cancellationToken) =>
        OkOr(await terms.ListAsync(PostTermKind.Category, new ListPostTermsRequest(limit, cursor), cancellationToken));

    /// <summary>The category, with the version to send back with the next change.</summary>
    [HttpGet(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostTermRead)]
    [ProducesResponseType<PostTermDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = Missing)]
    public async Task<IActionResult> Get(
        [Description(IdDescription)] Guid categoryId,
        CancellationToken cancellationToken) =>
        OkOr(await terms.GetAsync(PostTermKind.Category, new PostTermId(categoryId), cancellationToken));

    /// <summary>
    /// Adds a category. Send a name; send a slug only to choose the web address yourself, since one is otherwise made from
    /// the name. The address is then kept: renaming the category never moves it.
    /// </summary>
    [HttpPost(List)]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostTermChange)]
    [EndpointDescription(
        "If this answer is lost, a retry with the same Idempotency-Key gets it again; a retry without one is answered 409 "
        + "category-slug-taken, because the first request took the address. List the site's categories to find it. "
        + "The web address comes from the name unless one is sent, and renaming the category never moves it.")]
    [ProducesResponseType<PostTermDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: " + Fields + " " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = Taken + " " + KeyInUse)]
    public async Task<IActionResult> Create(
        string siteSlug,
        CreatePostTermRequest request,
        CancellationToken cancellationToken) =>
        CreatedOr(
            await terms.CreateAsync(PostTermKind.Category, request, cancellationToken),
            category => $"/{ApiSurfaces.AdminV1Route}/sites/{siteSlug}/categories/{category.Id:D}");

    /// <summary>
    /// Changes the category's name and description, if it is still the version the caller read. Send a slug only to move
    /// the web address on purpose: readers who saved the old one will not find it, and nothing redirects them yet.
    /// </summary>
    [HttpPut(One)]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostTermChange)]
    [EndpointDescription(
        "Sending exactly what the category already holds saves nothing and answers 200 with its current version. Send the "
        + "version from the answer with the next change. A slug moves the web address on purpose: nothing redirects the "
        + "readers who saved the old one yet. If this answer is lost, a retry with the same Idempotency-Key gets it again; "
        + "a retry without one sends a version this change has already moved, and is answered 409 category-changed with "
        + "nothing saved - read the category again.")]
    [ProducesResponseType<PostTermDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a category gave; otherwise " + Fields + " " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = Missing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "category-changed: the category was changed since this version was read; nothing was saved - read it "
            + "again and try again. " + Taken + " " + KeyInUse)]
    public async Task<IActionResult> Update(
        [Description(IdDescription)] Guid categoryId,
        UpdatePostTermRequest request,
        CancellationToken cancellationToken) =>
        OkOr(await terms.UpdateAsync(PostTermKind.Category, new PostTermId(categoryId), request, cancellationToken));

    /// <summary>
    /// Removes the category and takes it off the posts that carried it, saying how many posts that was. The posts
    /// themselves are untouched.
    /// </summary>
    [HttpDelete(One)]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostTermChange)]
    [EndpointDescription(
        "Removing it again is answered 404 category-not-found; with the same Idempotency-Key a retry gets the first answer, "
        + "with its count, back.")]
    [ProducesResponseType<PostTermRemoved>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = Missing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "category-changed: the category was renamed since it was read, so nothing was removed - read it again. "
            + "A removal whose answer was lost still answers with its count, however it was retried. " + KeyInUse)]
    public async Task<IActionResult> Delete(
        [Description(IdDescription)] Guid categoryId,
        CancellationToken cancellationToken) =>
        OkOr(await terms.DeleteAsync(PostTermKind.Category, new PostTermId(categoryId), cancellationToken));

    /// <summary>
    /// The categories a new blog is offered: the courses, cuisines, and diets a recipe can be filed under and the four
    /// seasons, in groups, each with the address it would take and whether this site already holds it. The groups marked
    /// recommended are the ones to offer with their boxes ticked.
    /// </summary>
    [HttpGet(Suggestions)]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [EnableRateLimiting(ApiRateLimits.PostTermRead)]
    [EndpointDescription("The same words for every site; only held says anything about this one.")]
    [ProducesResponseType<PostCategorySuggestions>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSuggestions(CancellationToken cancellationToken) =>
        OkOr(await terms.GetCategorySuggestionsAsync(cancellationToken));

    /// <summary>
    /// Adds the suggested categories named by their slugs, skipping any the site already holds. The answer lists what was
    /// added and what was already there.
    /// </summary>
    [HttpPost(Suggestions)]
    [Authorize(Policy = SitePolicies.SiteEditor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostTermChange)]
    [EndpointDescription(
        "Safe to retry: asking again adds nothing the second time, and answers with the same categories under alreadyHeld. "
        + "With the same Idempotency-Key a retry gets the first answer back.")]
    [ProducesResponseType<PostCategoriesAdded>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: slugs is missing or empty, holds more than 100, repeats one, or names one that is "
            + "not in the suggestion list; errors names which. " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "category-slug-taken: another request took one of these addresses while this one ran, and this attempt "
            + "added nothing - the addresses here are the platform's, not yours to choose, so ask again and the word comes "
            + "back under alreadyHeld. " + KeyInUse)]
    public async Task<IActionResult> AddSuggestions(
        AddSuggestedCategoriesRequest request,
        CancellationToken cancellationToken) =>
        OkOr(await terms.AddSuggestedCategoriesAsync(request, cancellationToken));
}
