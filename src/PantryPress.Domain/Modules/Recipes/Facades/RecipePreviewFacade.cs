using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Recipes.DataLayer;

namespace PantryPress.Domain.Modules.Recipes.Facades;

/// <inheritdoc cref="IRecipePreviewFacade"/>
/// <remarks>
/// Reads the working copy under the recipe's lock, as a read of the recipe does, so the preview is always one save's and
/// names that save's version; then everything is <see cref="RecipePreviewer"/>'s, which is pure. No role is asked: every
/// member who passed the route's site policy may preview every recipe of the site, as they may read it. Nothing is written,
/// audited, or sent through the outbox.
/// </remarks>
internal sealed class RecipePreviewFacade(IValidator<RecipePreviewQuery> validator, RecipesDataLayer data) : IRecipePreviewFacade
{
    public async Task<Result<RecipePreview>> PreviewAsync(RecipeId recipe, RecipePreviewQuery query, CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(query, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var copy = await data.RunLockedAsync(
            async token => await data.FindLockedAsync(recipe, token) is { } found
                ? await data.ReadWorkingCopyAsync(found, token)
                : null,
            cancellationToken);
        if (copy is null)
        {
            return RecipeErrors.RecipeNotFound;
        }

        return RecipePreviewer.Build(copy.ToSnapshot(), RecipeVersion.Write(copy.Recipe.Version), query.Servings);
    }
}
