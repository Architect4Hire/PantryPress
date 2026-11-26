using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// The recipe editor's preview (RCP-004, RCP-005, RCP-008; PP4.15): a recipe's working copy at every size and in every unit
/// system a recipe card offers, and what its search result would lack. Nothing is saved. The route names its site, and the
/// Author policy decides and enters it (tenancy.md rule 4); a recipe is named by its id within that site alone.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class RecipePreviewController(IRecipePreviewFacade previews) : ApiControllerBase
{
    private const string Preview = "sites/{" + SiteAuthorization.SlugRouteValue + "}/recipes/{recipeId:guid}/preview";

    /// <summary>
    /// The recipe as last saved, as its card would show it: ½×, 1×, 2×, and 3×, and the servings asked for, each as written,
    /// in US measures, and in metric, with the steps in each unit system and what its search result would lack.
    /// </summary>
    [HttpGet(Preview)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.RecipePreview)]
    [EndpointDescription(
        "Saves nothing, and shows the recipe as it was last saved, archived recipes included: version names which save. "
        + "Variants come in a fixed "
        + "order - each size, then within it as-written, us, and metric - and every line keeps the blogger's words but for "
        + "its amount, its unit, and temperatures; unscaled says why one is shown as written. A custom number of servings is "
        + "previewed only when offersServings is true (a yield of one whole number), and is ignored otherwise; a value "
        + "outside 1 to 1,000 is refused either way. Issues come "
        + "required first; from says whether the recipe or the post it is published in supplies what is missing.")]
    [ProducesResponseType<RecipePreview>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: servings is not a whole number from 1 to 1,000; errors names it.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status404NotFound,
        ApiProblems.ContentType,
        Description = "recipe-not-found: no recipe on this site has that id - unknown, or another site's - one answer.")]
    public async Task<IActionResult> Get(
        [Description("The recipe's id, as id in the recipe or the list gives it.")] Guid recipeId,
        [FromQuery, Description("A number of servings to preview beside the fixed sizes, 1 to 1,000; missing for none.")] int? servings,
        CancellationToken cancellationToken) =>
        OkOr(await previews.PreviewAsync(new RecipeId(recipeId), new RecipePreviewQuery(servings), cancellationToken));
}
