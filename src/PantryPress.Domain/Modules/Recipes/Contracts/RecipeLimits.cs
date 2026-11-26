namespace PantryPress.Domain.Modules.Recipes.Contracts;

/// <summary>
/// The sizes a recipe's fields are stored at (RCP-001, RCP-002, RCP-006; PP4.3), shared by the schema and the validators
/// that come with its routes (PP4.11), and how many parts one recipe may hold.
/// </summary>
public static class RecipeLimits
{
    public const int MaxTitleLength = 200;

    /// <summary>The summary is plain text; recipes are structured, never rich text (PP-D05).</summary>
    public const int MaxSummaryLength = 1000;

    /// <summary>An ingredient or step group's heading ("For the crust").</summary>
    public const int MaxGroupHeadingLength = 100;

    /// <summary>An ingredient line as the blogger wrote it, which is kept exactly (RCP-002).</summary>
    public const int MaxIngredientTextLength = 500;

    /// <summary>The item a parsed line names ("all-purpose flour").</summary>
    public const int MaxIngredientItemLength = 200;

    /// <summary>A parsed line's note ("sifted", "at room temperature").</summary>
    public const int MaxIngredientNoteLength = 200;

    public const int MaxStepTextLength = 2000;

    /// <summary>
    /// The most a paste-to-parse request reads at once (RCP-003; PP4.6), in UTF-16 code units: room for a long recipe's
    /// ingredients or steps, far inside the admin body cap.
    /// </summary>
    public const int MaxPastedTextLength = 30_000;

    /// <summary>The most non-blank lines a paste-to-parse request reads at once (PP4.6), headings included.</summary>
    public const int MaxPastedLines = 200;

    public const int MaxEquipmentLength = 200;

    public const int MaxNoteLength = 2000;

    public const int MaxKeywordLength = 60;

    /// <summary>The blogger's word for what the recipe makes ("servings", "cookies", "9-inch pie").</summary>
    public const int MaxYieldUnitLength = 40;

    /// <summary>The label of the additional time ("Chill", "Rise").</summary>
    public const int MaxAdditionalTimeLabelLength = 30;

    /// <summary>
    /// A time in whole minutes: 30 days, room for a long ferment. Total time is not stored; it is the sum (PP4.9).
    /// </summary>
    public const int MaxMinutes = 43_200;

    public const int MaxVideoUrlLength = 2048;

    /// <summary>The serving the nutrition is for, in the blogger's words ("1 slice").</summary>
    public const int MaxServingSizeLength = 60;

    /// <summary>
    /// The largest numerator or denominator a stored quantity may have, so that scaling (PP4.7) and conversion (PP4.8) stay
    /// far inside the 64 bits a <c>Rational</c> holds.
    /// </summary>
    public const long MaxQuantityTerm = 1_000_000;

    /// <summary>
    /// The most servings the editor's preview scales a recipe to (PP4.15; owner decision): far past any kitchen's, and far
    /// inside <see cref="MaxQuantityTerm"/>, so a custom size is always a valid scale factor.
    /// </summary>
    public const int MaxPreviewServings = 1000;

    /// <summary>Nutrition values are entered per serving, to two decimal places (RCP-006).</summary>
    public const int NutritionPrecision = 9;

    public const int NutritionScale = 2;

    /// <summary>The largest nutrition amount its <c>decimal(9,2)</c> column holds, in hundredths (9,999,999.99).</summary>
    public const long MaxNutritionHundredths = 999_999_999;

    // How much one recipe may hold (PP4.11). Lines and steps leave room for the longest real recipes, and lines match what
    // one paste may propose (MaxPastedLines), so a pasted ingredient list always fits; a pasted step list longer than
    // MaxSteps does not, which the editor says (PP4.14). A recipe at every limit in text that is all non-ASCII can pass the
    // gateway's 1 MiB body cap; that save is refused whole, before anything reads it (413), so nothing is half saved.

    public const int MaxIngredientGroups = 20;

    /// <summary>Ingredient lines across every group.</summary>
    public const int MaxIngredientLines = 200;

    public const int MaxStepGroups = 20;

    /// <summary>Steps across every group.</summary>
    public const int MaxSteps = 100;

    public const int MaxEquipment = 30;

    public const int MaxNotes = 20;

    public const int MaxKeywords = 20;

    public const int MaxCourses = 5;

    public const int MaxCuisines = 5;
}
