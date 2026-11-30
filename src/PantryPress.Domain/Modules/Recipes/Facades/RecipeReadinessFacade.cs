using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Recipes.DataLayer;

namespace PantryPress.Domain.Modules.Recipes.Facades;

/// <inheritdoc cref="IRecipeReadiness"/>
/// <remarks>
/// Every recipe asked about is read under its lock in one unit of work, as the preview reads one, so each answer is one
/// save's and the call holds the locks only as long as the reads take. The issues are <see cref="RecipePreviewer.Issues"/>,
/// the preview's own list, so the editor's preview and the readiness check never disagree about a recipe. Nothing is
/// written, audited, or sent through the outbox.
/// </remarks>
internal sealed class RecipeReadinessFacade(RecipesDataLayer data) : IRecipeReadiness
{
    public async Task<IReadOnlyList<RecipeReadiness>> CheckAsync(
        IReadOnlyList<RecipeId> recipes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        var asked = recipes.Distinct().ToList();
        if (asked.Count == 0)
        {
            return [];
        }

        var copies = await data.RunLockedAsync(
            async token =>
            {
                var found = new List<RecipeWorkingCopy>(asked.Count);

                // Locked in id order, as every call that locks more than one recipe locks them, so two calls naming the
                // same recipes in another order wait for each other rather than deadlock; answered in the order asked.
                foreach (var recipe in asked.OrderBy(id => id.Value))
                {
                    // The global filter keeps the read to the entered site, so another site's id finds nothing, as an
                    // unknown one does.
                    if (await data.FindLockedAsync(recipe, token) is { } row)
                    {
                        found.Add(await data.ReadWorkingCopyAsync(row, token));
                    }
                }

                return found;
            },
            cancellationToken);

        var read = copies.ToDictionary(copy => copy.Recipe.Id);
        return [.. asked.Where(read.ContainsKey).Select(id => RecipePreviewer.Readiness(read[id]))];
    }
}
