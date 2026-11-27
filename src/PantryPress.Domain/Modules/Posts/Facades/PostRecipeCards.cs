using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Whether the recipe cards a body holds name the site's own recipes (RCP-009, content.md): checked where a save is made -
/// a post's own save and a restore from history alike (PP5.6, PP5.12) - so both decide it the same way. Asked of Recipes
/// through its contract rather than read from its tables (ARCH-001); its answer is about the entered site alone.
/// </summary>
internal sealed class PostRecipeCards(IRecipesFacade recipes)
{
    /// <summary>
    /// The field errors for every recipe card in <paramref name="body"/> that names a recipe this site does not have, at
    /// the card's JSON path under <paramref name="prefix"/>. No question is asked at all of a body with no card.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string[]>> UnknownAsync(
        BlockDocument body,
        string prefix,
        CancellationToken cancellationToken)
    {
        if (BlockReferences.Recipes(body) is not { Count: > 0 } cards)
        {
            return new Dictionary<string, string[]>(StringComparer.Ordinal);
        }

        var owned = await recipes.FindOwnedAsync([.. cards.Select(id => new RecipeId(id))], cancellationToken);
        return BlockReferences.UnknownRecipes(body, owned.Select(id => id.Value).ToHashSet(), prefix);
    }
}
