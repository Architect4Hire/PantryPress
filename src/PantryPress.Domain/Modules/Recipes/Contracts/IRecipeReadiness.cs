namespace PantryPress.Domain.Modules.Recipes.Contracts;

/// <summary>
/// What a post's publish readiness check (POST-006; PP5.13) asks of the recipes its cards name: for each one, what its search
/// result would lack (RCP-008) and how many of its groups are empty (the PP4.6 hand-off: an empty group is kept while a
/// draft is worked on, and readiness warns about it). Reads the working copy, which is what publishing will freeze (PP5.14),
/// on the site the request entered (tenancy.md rule 4), and saves nothing.
/// <para>
/// It takes no site and no account, as <see cref="IRecipesFacade.FindOwnedAsync"/> does not: the site is the one the route's
/// policy entered, so it can never be pointed at another, and every member of a site may read every recipe of it
/// (SITE-010), so it tells a caller nothing they could not read anyway. An id of another site, or of nothing, is simply not
/// in the answer.
/// </para>
/// <para>
/// It runs its own unit of work, reading each recipe under its lock as the preview does, so it is never called inside
/// another module's: a caller already holding a lock - a publish deciding under the post's (PP5.14) - judges the recipe
/// revisions it freezes instead, with the same issue list, rather than reading the working copies again.
/// </para>
/// </summary>
public interface IRecipeReadiness
{
    /// <summary>
    /// The readiness of each of <paramref name="recipes"/> that is a recipe of the entered site, archived or not, in the order
    /// asked and each once. Every issue is reported, the ones the post supplies too, marked as the post's
    /// (<see cref="RecipePreviewIssue.From"/>), ranked as the preview ranks them.
    /// </summary>
    Task<IReadOnlyList<RecipeReadiness>> CheckAsync(IReadOnlyList<RecipeId> recipes, CancellationToken cancellationToken);
}

/// <summary>One recipe's part in a post's readiness.</summary>
/// <param name="Id">The recipe.</param>
/// <param name="Title">Its title as the blogger wrote it, so an item can name which recipe it is about.</param>
/// <param name="Issues">What its search result would lack, required first, exactly as the recipe preview lists them.</param>
/// <param name="EmptyGroups">How many of its ingredient and step groups hold no line.</param>
/// <param name="Archived">
/// Whether the blogger archived it: a recipe taken off the blog's list, which a post publishing it would show again
/// (RCP-009; PP5.14).
/// </param>
public sealed record RecipeReadiness(
    RecipeId Id,
    string Title,
    IReadOnlyList<RecipePreviewIssue> Issues,
    int EmptyGroups,
    bool Archived);
