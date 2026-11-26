namespace PantryPress.Domain.Modules.Recipes.Business;

/// <summary>
/// A yield as a recipe card writes it (PP4.7, PP4.10): the amount, then the blogger's own word for what it counts when
/// there is one (<c>8 servings</c>, <c>2–3 loaves</c>, <c>12</c>). The word is never changed. The one writer, for the
/// JSON-LD's <c>recipeYield</c> at 1× and the editor's preview at every size (PP4.15).
/// </summary>
internal static class RecipeYieldText
{
    /// <summary><paramref name="amount"/>, already written, followed by <paramref name="unit"/> unless it is blank.</summary>
    public static string Write(string amount, string? unit)
    {
        ArgumentNullException.ThrowIfNull(amount);
        return string.IsNullOrWhiteSpace(unit) ? amount : amount + " " + unit;
    }
}
