using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Recipes.Business;

/// <summary>
/// The recipe editor's preview (RCP-004, RCP-005, RCP-008; PP4.15): pure and deterministic, made only from a snapshot of the
/// working copy by the code page data will use - <see cref="RecipeScaler"/>, <see cref="RecipeConverter"/>, and
/// <see cref="RecipeJsonLd"/> - so it shows what a reader would be shown and decides nothing of its own.
/// <list type="bullet">
/// <item>Every fixed size (<see cref="ScaleFactor.Multipliers"/>), then the servings asked for when the recipe offers servings,
/// each as written, in US measures, and in metric. As written is <see cref="RecipeScaler.ScaleLine"/>; the others are
/// <see cref="RecipeConverter.ConvertLine"/>.</item>
/// <item>The yield at each size, in the card's words. A yield is a count, so it never converts.</item>
/// <item>The steps in each unit system: never scaled, only their temperatures converted.</item>
/// <item>The JSON-LD's missing-fields report with no page context (<see cref="RecipeJsonLdContext.None"/>): what the post will
/// give is reported too, marked as the post's (<see cref="RecipeJsonLdIssues.SourceOf"/>). Required issues come first, the
/// rest in the report's own order.</item>
/// </list>
/// </summary>
internal static class RecipePreviewer
{
    /// <summary>The unit systems in the order the preview and a recipe card offer them.</summary>
    public static IReadOnlyList<RecipePreviewUnits> UnitSystems { get; } = [RecipePreviewUnits.AsWritten, RecipePreviewUnits.Us, RecipePreviewUnits.Metric];

    /// <summary>
    /// The preview of <paramref name="snapshot"/>, at <paramref name="version"/>, with <paramref name="servings"/> beside the
    /// fixed sizes when the recipe's yield is one whole number. Servings out of range are a caller's bug, and throw.
    /// </summary>
    public static RecipePreview Build(RecipeSnapshot snapshot, string version, int? servings)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(version);
        if (servings is < 1 or > RecipeLimits.MaxPreviewServings)
        {
            throw new ArgumentOutOfRangeException(nameof(servings), servings, "Servings are checked before a preview is made.");
        }

        var offersServings = ScaleFactor.OffersServings(snapshot.Yield);
        var sizes = ScaleFactor.Multipliers.Select(f => (Factor: f, Servings: (int?)null)).ToList();
        if (offersServings && servings is { } count)
        {
            sizes.Add((ScaleFactor.ForServings(snapshot.Yield, count)!, count));
        }

        var lines = snapshot.IngredientGroups
            .Select(g => (Group: g, Lines: g.Lines.Select(l => (l.Id, Line: Scalable(l))).ToList()))
            .ToList();

        var variants = new List<RecipePreviewVariant>(sizes.Count * UnitSystems.Count);
        foreach (var (factor, asked) in sizes)
        {
            var yield = snapshot.Yield is { } amount ? Yield(amount, snapshot.YieldUnit, factor) : null;
            foreach (var units in UnitSystems)
            {
                variants.Add(new RecipePreviewVariant(
                    new RecipeFraction(factor.Value.Numerator, factor.Value.Denominator),
                    asked,
                    units,
                    yield,
                    [.. lines.Select(g => new RecipePreviewIngredientGroup(
                        g.Group.Id.Value,
                        g.Group.Heading,
                        [.. g.Lines.Select(l => Line(l.Id, Variant(l.Line, factor, units)))]))]));
            }
        }

        var steps = UnitSystems
            .Select(units => new RecipePreviewSteps(
                units,
                [.. snapshot.StepGroups.Select(g => new RecipePreviewStepGroup(
                    g.Id.Value,
                    g.Heading,
                    [.. g.Steps.Select(s => Step(s, units))]))]))
            .ToList();

        return new RecipePreview(snapshot.Id.Value, version, offersServings, variants, steps, Issues(snapshot));
    }

    /// <summary>
    /// What <paramref name="snapshot"/>'s search result would lack, with no page context, required issues first and the rest
    /// in the report's own order: the one list the preview and the publish readiness check (POST-006; PP5.13) both rank.
    /// </summary>
    public static IReadOnlyList<RecipePreviewIssue> Issues(RecipeSnapshot snapshot) =>
        [.. RecipeJsonLd.Write(snapshot, RecipeJsonLdContext.None).Issues
            .Select(i => new RecipePreviewIssue(i, RecipeJsonLdIssues.SeverityOf(i), RecipeJsonLdIssues.SourceOf(i)))
            .OrderBy(i => i.Severity == RecipeJsonLdSeverity.Required ? 0 : 1)];

    /// <summary>
    /// How many of <paramref name="snapshot"/>'s ingredient and step groups hold nothing. An empty group is kept while a draft
    /// is worked on (the PP4.6 hand-off), and the publish readiness check warns about it (POST-006; PP5.13).
    /// </summary>
    public static int EmptyGroups(RecipeSnapshot snapshot) =>
        snapshot.IngredientGroups.Count(g => g.Lines.Count == 0) + snapshot.StepGroups.Count(g => g.Steps.Count == 0);

    /// <summary>
    /// A recipe's part in a post's readiness (POST-006; PP5.13, PP5.14): what its search result lacks, its empty groups, and
    /// whether it is archived - read from the working copy, which is exactly what a publish freezes.
    /// </summary>
    public static RecipeReadiness Readiness(RecipeWorkingCopy copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        var snapshot = copy.ToSnapshot();
        return new RecipeReadiness(snapshot.Id, snapshot.Title, Issues(snapshot), EmptyGroups(snapshot), copy.Recipe.ArchivedAt is not null);
    }

    private static ScaledIngredientLine Variant(ScalableIngredientLine line, ScaleFactor factor, RecipePreviewUnits units) => units switch
    {
        RecipePreviewUnits.AsWritten => RecipeScaler.ScaleLine(line, factor),
        RecipePreviewUnits.Us => RecipeConverter.ConvertLine(line, factor, UnitSystem.UsCustomary),
        RecipePreviewUnits.Metric => RecipeConverter.ConvertLine(line, factor, UnitSystem.Metric),
        _ => throw new ArgumentOutOfRangeException(nameof(units), units, "Not a unit system a recipe card offers."),
    };

    private static RecipePreviewStep Step(RecipeSnapshotStep step, RecipePreviewUnits units)
    {
        if (units == RecipePreviewUnits.AsWritten)
        {
            return new RecipePreviewStep(step.Id.Value, step.Text, IsConverted: false);
        }

        var converted = RecipeConverter.ConvertStep(step.Text, units == RecipePreviewUnits.Us ? UnitSystem.UsCustomary : UnitSystem.Metric);
        return new RecipePreviewStep(step.Id.Value, converted.Text, converted.IsConverted);
    }

    private static RecipePreviewLine Line(RecipeIngredientId id, ScaledIngredientLine line) =>
        new(id.Value, line.Text, line.Unscaled, line.IsRounded, line.IsConverted);

    // The yield as the card writes it, at this size (RecipeYieldText, as the JSON-LD writes it at 1x).
    private static RecipePreviewYield Yield(Quantity yield, string? unit, ScaleFactor factor)
    {
        var scaled = RecipeScaler.ScaleYield(yield, factor);
        return new RecipePreviewYield(RecipeYieldText.Write(scaled.Text, unit), scaled.IsRounded);
    }

    // A stored line as the scaler reads it: the blogger's text and the parts the parser stored beside it.
    private static ScalableIngredientLine Scalable(RecipeSnapshotIngredient line) => new(
        line.OriginalText,
        line.ParseStatus,
        line.Quantity,
        Span(line.QuantitySpan),
        line.UnitCode,
        Span(line.UnitSpan),
        line.Item);

    private static TextSpan? Span(RecipeSnapshotSpan? span) => span is { } s ? new TextSpan(s.Start, s.Length) : null;
}
