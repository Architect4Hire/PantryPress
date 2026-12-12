using System.Text.Json.Serialization;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

/// <summary>
/// A recipe as its card shows it (RCP-001 to RCP-006, RND-003, RND-004; PP7.2b), built from the published recipe revision a
/// post's card pins (PP-D04). Every size and unit system is already made (RND-003): the page only shows one and switches to
/// another, and does no arithmetic. Every text is the blogger's, with only amounts, units, and temperatures written anew where
/// a variant changes them (RCP-002). Nothing is invented: nutrition, diets, and allergens are only what was entered (RCP-006).
/// <para>
/// Its courses, cuisines, diets, and allergens are the vocabulary's words as readers read them (<c>Dessert</c>), in the order
/// the recipe holds them; the diets and allergens are only those the blogger chose (RND-004). (They are described here rather
/// than one by one, because a quoted vocabulary table's name is what DomainBoundaryTests looks for outside Recipes.)
/// </para>
/// </summary>
/// <param name="Anchor">The card's id on its page, which the jump link and the print page name (<c>recipe-1</c>).</param>
/// <param name="PrintHref">Its print page (RND-008).</param>
/// <param name="Title">The recipe's title.</param>
/// <param name="Summary">Its summary; none for none.</param>
/// <param name="Image">Its image, which is the post's featured image (PP6.1b); none for none.</param>
/// <param name="Author">Who it is by: the post's byline; none for none.</param>
/// <param name="Times">Its times.</param>
/// <param name="OffersServings">
/// Whether the recipe can be scaled to a number of servings: only a yield of one whole number can (<c>4 servings</c>,
/// <c>ScaleFactor.ForServings</c>). Without it the card offers the fixed sizes alone.
/// </param>
/// <param name="DefaultVariant">
/// The variant shown without JavaScript, an index into <see cref="Variants"/>: 1× as written, until a site setting chooses
/// another unit system (PP11). Always a real index: a document naming none is refused.
/// </param>
/// <param name="Variants">
/// Each size in each unit system: ½×, 1×, 2×, 3×, then each custom number of servings the build makes when the recipe offers
/// them (RCP-004; which numbers is PP7.11's), each as written, in US, and in metric, sizes in that order within each system.
/// </param>
/// <param name="Steps">The steps in each unit system, in the same order. Steps never scale: only temperatures convert.</param>
/// <param name="Equipment">The equipment, in order.</param>
/// <param name="Notes">The notes, in order.</param>
/// <param name="Nutrition">Nutrition per serving as entered (RCP-006); none when nothing was.</param>
/// <param name="Video">Its video; none for none.</param>
public sealed record RecipeCard(
    string Anchor,
    string PrintHref,
    string Title,
    string? Summary,
    Image? Image,
    string? Author,
    CardTimes Times,
    bool OffersServings,
    int DefaultVariant,
    IReadOnlyList<CardVariant> Variants,
    IReadOnlyList<CardSteps> Steps,
    IReadOnlyList<string> Equipment,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Courses,
    IReadOnlyList<string> Cuisines,
    IReadOnlyList<string> Diets,
    IReadOnlyList<string> Allergens,
    CardNutrition? Nutrition,
    CardVideo? Video);

/// <summary>A recipe's times as entered (RCP-001). An empty time was not entered; zero was, and shows.</summary>
/// <param name="Prep">The preparation time; none for none.</param>
/// <param name="Cook">The cooking time; none for none.</param>
/// <param name="Additional">A further time with the blogger's name for it (<c>Chill</c>); none for none.</param>
/// <param name="Total">The sum of the times entered, never stored; none when none was.</param>
public sealed record CardTimes(Duration? Prep, Duration? Cook, CardAdditionalTime? Additional, Duration? Total);

/// <summary>A further time and the blogger's name for it.</summary>
/// <param name="Label">The name (<c>Chill</c>, <c>Rest</c>).</param>
/// <param name="Duration">How long.</param>
public sealed record CardAdditionalTime(string Label, Duration Duration);

/// <summary>The unit systems a card offers (RCP-005). Their names are <c>RecipePreviewUnits</c>' (PP4.15).</summary>
public enum CardUnits
{
    /// <summary>The measures as the blogger wrote them, only scaled.</summary>
    AsWritten,

    /// <summary>US customary measures and degrees Fahrenheit.</summary>
    Us,

    /// <summary>Metric measures and degrees Celsius.</summary>
    Metric,
}

/// <summary>A recipe's yield and ingredients at one size in one unit system (its <c>Units</c>).</summary>
/// <param name="Factor">The size.</param>
/// <param name="Servings">The number of servings asked for, for a custom size; none for a fixed one.</param>
/// <param name="Yield">The yield at this size; none when the recipe has none.</param>
/// <param name="IngredientGroups">The ingredient groups and their lines, in order.</param>
public sealed record CardVariant(
    CardFactor Factor,
    int? Servings,
    CardUnits Units,
    CardYield? Yield,
    IReadOnlyList<CardIngredientGroup> IngredientGroups);

/// <summary>A yield as the card writes it: the amount, then the blogger's own word (<c>8 servings</c>).</summary>
/// <param name="Text">The yield.</param>
/// <param name="IsRounded">Whether the amount shown differs from the exact one.</param>
public sealed record CardYield(string Text, bool IsRounded);

/// <summary>How much a variant scales the recipe by.</summary>
/// <param name="Value">Exactly, as a fraction in lowest terms (<c>1/2</c>, <c>1</c>, <c>3</c>, <c>3/2</c> for 12 of 8 servings).</param>
/// <param name="Text">For readers (<c>½×</c>).</param>
public sealed record CardFactor(string Value, string Text);

/// <summary>One ingredient group in a variant.</summary>
/// <param name="Heading">Its heading; none for none.</param>
/// <param name="Lines">Its lines, in order.</param>
public sealed record CardIngredientGroup(string? Heading, IReadOnlyList<CardIngredientLine> Lines);

/// <summary>One ingredient line as a reader sees it in a variant.</summary>
/// <param name="Text">The line in the blogger's words, its amount, unit, and temperatures written anew where the variant changes them.</param>
/// <param name="Unscaled">Why the line is as written though the variant would change it; none when it was changed or had nothing to change.</param>
/// <param name="IsRounded">Whether the amount shown was rounded from the exact one.</param>
/// <param name="IsConverted">Whether any of the line was written in the other unit system.</param>
public sealed record CardIngredientLine(string Text, UnscaledReason? Unscaled, bool IsRounded, bool IsConverted);

/// <summary>The steps in one unit system (its <c>Units</c>).</summary>
/// <param name="Groups">The step groups and their steps, in order.</param>
public sealed record CardSteps(CardUnits Units, IReadOnlyList<CardStepGroup> Groups);

/// <summary>One step group.</summary>
/// <param name="Heading">Its heading; none for none.</param>
/// <param name="Steps">Its steps, in order.</param>
public sealed record CardStepGroup(string? Heading, IReadOnlyList<CardStep> Steps);

/// <summary>One step as a reader sees it.</summary>
/// <param name="Text">The step in the blogger's words, its temperatures converted where the unit system changes them.</param>
/// <param name="IsConverted">Whether a temperature was written in the other unit system.</param>
public sealed record CardStep(string Text, bool IsConverted);

/// <summary>Nutrition per serving exactly as entered (RCP-006, RND-004), shown only with the card's disclaimer.</summary>
/// <param name="ServingSize">The blogger's words for a serving; none for none.</param>
/// <param name="Facts">The nutrients entered, in a US label's order.</param>
public sealed record CardNutrition(string? ServingSize, IReadOnlyList<CardNutritionFact> Facts);

/// <summary>One nutrient as entered.</summary>
/// <param name="Nutrient">Which nutrient.</param>
/// <param name="Amount">Its amount written exactly: ASCII digits and <c>.</c>, no trailing zero (<c>14.5</c>).</param>
/// <param name="UnitText">
/// <c>kcal</c>, <c>g</c>, or <c>mg</c>, written as <c>unit</c> (Recipes' own <c>Unit</c> is a name no contract may use).
/// </param>
public sealed record CardNutritionFact(Nutrient Nutrient, string Amount, [property: JsonPropertyName("unit")] string UnitText);

/// <summary>A recipe's video, by host and that host's own public id for it, never an address (content.md).</summary>
/// <param name="Host">The host.</param>
/// <param name="Id">
/// The video's id at that host, which its embed address is made from: 1 to 64 of <c>A-Z a-z 0-9 _ -</c>, refused otherwise,
/// so no id can carry anything into the address.
/// </param>
public sealed record CardVideo(VideoHost Host, string Id);

/// <summary>The hosts a video may be embedded from.</summary>
public enum VideoHost
{
    /// <summary>YouTube.</summary>
    Youtube,

    /// <summary>Vimeo.</summary>
    Vimeo,
}
