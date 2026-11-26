using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Recipes.Contracts;

/// <summary>
/// The recipe editor's preview (RCP-004, RCP-005, RCP-008; PP4.15): a recipe's working copy as its card would show it at
/// each size and in each unit system, and what its search result would lack. Works on the request's site, which the route's
/// site policy entered (tenancy.md rule 4): a recipe of any other site is no recipe here, one answer with an unknown id.
/// <para>
/// Saves nothing, and reads only what the recipe was last saved as: the editor saves every pause (PNFR-007), so the preview
/// follows a step behind the typing, and the answer names the version it shows. Every variant is made by the same pure code
/// that page data will use (PP7.11), so what a blogger sees here is what readers will be shown. Every member of the site may
/// preview every recipe, as every member may read it (SITE-010).
/// </para>
/// </summary>
public interface IRecipePreviewFacade
{
    /// <summary>
    /// The recipe's working copy, archived or not, in every variant, with its search issues; or
    /// <see cref="RecipeErrors.RecipeNotFound"/>, or a validation error when <see cref="RecipePreviewQuery.Servings"/> is out
    /// of range.
    /// </summary>
    Task<Result<RecipePreview>> PreviewAsync(RecipeId recipe, RecipePreviewQuery query, CancellationToken cancellationToken);
}

/// <summary>What to preview beyond the fixed sizes.</summary>
/// <param name="Servings">
/// A custom number of servings, 1 to <see cref="RecipeLimits.MaxPreviewServings"/>, previewed beside the fixed sizes when the
/// recipe offers servings; ignored when it does not. None for none.
/// </param>
public sealed record RecipePreviewQuery(int? Servings);

/// <summary>The unit systems a recipe card offers (RCP-005): the blogger's own words, US measures, or metric.</summary>
public enum RecipePreviewUnits
{
    /// <summary>The measures as the blogger wrote them, only scaled.</summary>
    AsWritten,

    /// <summary>US customary measures and degrees Fahrenheit.</summary>
    Us,

    /// <summary>Metric measures and degrees Celsius.</summary>
    Metric,
}

/// <summary>
/// A recipe as its card would show it, in every variant, and what its search result would lack.
/// </summary>
/// <param name="RecipeId">The recipe previewed.</param>
/// <param name="Version">The version previewed, as the recipe gives it: what the recipe was last saved as.</param>
/// <param name="OffersServings">
/// Whether the recipe can be scaled to a number of servings: only a yield of one whole number can (<c>4 servings</c>). Without
/// it, a recipe offers the fixed sizes alone.
/// </param>
/// <param name="Variants">
/// Each size - ½×, 1×, 2×, 3×, then the servings asked for, when offered - in each unit system, in that order.
/// </param>
/// <param name="Steps">The steps in each unit system, in the same order. Steps are never scaled: only their temperatures convert.</param>
/// <param name="Issues">What the recipe's search result would lack, most needed first, then in a fixed order.</param>
public sealed record RecipePreview(
    Guid RecipeId,
    string Version,
    bool OffersServings,
    IReadOnlyList<RecipePreviewVariant> Variants,
    IReadOnlyList<RecipePreviewSteps> Steps,
    IReadOnlyList<RecipePreviewIssue> Issues);

/// <summary>The recipe's yield and ingredients at one size in one unit system.</summary>
/// <param name="Factor">How much the recipe is scaled by, exactly: 1/2, 1, 2, 3, or servings over the yield.</param>
/// <param name="Servings">The servings asked for, for the custom size; none for a fixed one.</param>
/// <param name="Units">The unit system.</param>
/// <param name="Yield">The yield at this size; none when the recipe has none.</param>
/// <param name="IngredientGroups">The ingredient groups and their lines, in order.</param>
public sealed record RecipePreviewVariant(
    RecipeFraction Factor,
    int? Servings,
    RecipePreviewUnits Units,
    RecipePreviewYield? Yield,
    IReadOnlyList<RecipePreviewIngredientGroup> IngredientGroups);

/// <summary>A yield as the card writes it: the amount, then the blogger's own word (<c>8 servings</c>).</summary>
/// <param name="Text">The yield.</param>
/// <param name="IsRounded">Whether the amount shown differs from the exact one.</param>
public sealed record RecipePreviewYield(string Text, bool IsRounded);

/// <summary>One ingredient group in a variant.</summary>
/// <param name="Id">The group's id, as the recipe gives it.</param>
/// <param name="Heading">Its heading.</param>
/// <param name="Lines">Its lines, in order.</param>
public sealed record RecipePreviewIngredientGroup(Guid Id, string? Heading, IReadOnlyList<RecipePreviewLine> Lines);

/// <summary>One ingredient line as a reader would see it in a variant.</summary>
/// <param name="Id">The line's id, as the recipe gives it.</param>
/// <param name="Text">
/// The line: the blogger's words, with only the amount, the unit, and temperatures written anew where the variant changes
/// them (RCP-002).
/// </param>
/// <param name="Unscaled">
/// Why the line is shown as written though the variant would otherwise change it; none when it was changed, or has nothing
/// to change.
/// </param>
/// <param name="IsRounded">Whether the amount shown was rounded from the exact one.</param>
/// <param name="IsConverted">Whether any of the line was written in the other unit system.</param>
public sealed record RecipePreviewLine(Guid Id, string Text, UnscaledReason? Unscaled, bool IsRounded, bool IsConverted);

/// <summary>The steps in one unit system.</summary>
/// <param name="Units">The unit system.</param>
/// <param name="Groups">The step groups and their steps, in order.</param>
public sealed record RecipePreviewSteps(RecipePreviewUnits Units, IReadOnlyList<RecipePreviewStepGroup> Groups);

/// <summary>One step group.</summary>
/// <param name="Id">The group's id, as the recipe gives it.</param>
/// <param name="Heading">Its heading.</param>
/// <param name="Steps">Its steps, in order.</param>
public sealed record RecipePreviewStepGroup(Guid Id, string? Heading, IReadOnlyList<RecipePreviewStep> Steps);

/// <summary>One step as a reader would see it.</summary>
/// <param name="Id">The step's id, as the recipe gives it.</param>
/// <param name="Text">The step in the blogger's words, its temperatures converted where the unit system changes them.</param>
/// <param name="IsConverted">Whether a temperature was written in the other unit system.</param>
public sealed record RecipePreviewStep(Guid Id, string Text, bool IsConverted);

/// <summary>One thing the recipe's search result would lack (RCP-008), named as a fact, never as a fix.</summary>
/// <param name="Code">What is missing.</param>
/// <param name="Severity">Whether the recipe can have a recipe search result without it.</param>
/// <param name="From">Who supplies it: this recipe, or the post it is published in.</param>
public sealed record RecipePreviewIssue(RecipeJsonLdIssue Code, RecipeJsonLdSeverity Severity, RecipeJsonLdIssueSource From);
