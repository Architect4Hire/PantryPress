using System.Text.Json;
using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;
using static PantryPress.Tests.Recipes.RecipeJsonLdCases;

namespace PantryPress.Tests.Recipes;

// PP4.15: the editor's preview (RCP-004, RCP-005, RCP-008). It decides nothing of its own: every line, yield, step, and
// issue is what the scaler, the converter, and the JSON-LD generator give, laid out in a fixed order, so the golden corpora
// of those stay the proof of what each says, and these prove the preview shows exactly that.
public sealed class RecipePreviewerTests
{
    private const string Version = "AAAAAAAAB9E=";

    private static readonly RecipeFraction Half = new(1, 2);
    private static readonly RecipeFraction One = new(1, 1);
    private static readonly RecipeFraction Two = new(2, 1);
    private static readonly RecipeFraction Three = new(3, 1);

    [Fact]
    public void Every_fixed_size_comes_in_every_unit_system_in_the_cards_order()
    {
        var preview = RecipePreviewer.Build(Full(), Version, servings: null);

        Assert.Equal(
            from factor in new[] { Half, One, Two, Three }
            from units in new[] { RecipePreviewUnits.AsWritten, RecipePreviewUnits.Us, RecipePreviewUnits.Metric }
            select (factor, (int?)null, units),
            preview.Variants.Select(v => (v.Factor, v.Servings, v.Units)));
        Assert.Equal([RecipePreviewUnits.AsWritten, RecipePreviewUnits.Us, RecipePreviewUnits.Metric], preview.Steps.Select(s => s.Units));
        Assert.Equal(Version, preview.Version);
    }

    [Fact]
    public void At_one_times_as_written_every_line_is_exactly_the_bloggers()
    {
        var snapshot = Full();
        var variant = RecipePreviewer.Build(snapshot, Version, null).Variants
            .Single(v => v.Factor == One && v.Units == RecipePreviewUnits.AsWritten);

        Assert.Equal(
            snapshot.IngredientGroups.SelectMany(g => g.Lines).Select(l => (l.Id.Value, l.OriginalText)),
            variant.IngredientGroups.SelectMany(g => g.Lines).Select(l => (l.Id, l.Text)));
        Assert.All(variant.IngredientGroups.SelectMany(g => g.Lines), l => Assert.True(l is { Unscaled: null, IsRounded: false, IsConverted: false }));
        Assert.Equal(snapshot.IngredientGroups.Select(g => (g.Id.Value, g.Heading)), variant.IngredientGroups.Select(g => (g.Id, g.Heading)));
    }

    // The preview's every line is what page data's code gives for it: the scaler as written, the converter in US and metric.
    [Fact]
    public void Each_line_is_what_the_scaler_and_the_converter_give()
    {
        var snapshot = Recipe(
            "Pie",
            ingredients:
            [
                (null, ["2 1/2 cups all-purpose flour", "1 cup (120 g) flour", "250 g butter", "a pinch of salt", "oven at 350°F"]),
                ("Filling", ["3 pounds apples", "Juice of 2 lemons", "flour for dusting", "2 cups (flour"]),
            ]);
        var preview = RecipePreviewer.Build(snapshot, Version, null);

        foreach (var variant in preview.Variants)
        {
            var factor = ScaleFactor.Of(Rational.Create(variant.Factor.Numerator, variant.Factor.Denominator));
            var expected = snapshot.IngredientGroups.SelectMany(g => g.Lines).Select(l =>
            {
                var line = ScalableIngredientLine.From(l.OriginalText, IngredientLineParser.Parse(l.OriginalText));
                var scaled = variant.Units switch
                {
                    RecipePreviewUnits.AsWritten => RecipeScaler.ScaleLine(line, factor),
                    RecipePreviewUnits.Us => RecipeConverter.ConvertLine(line, factor, UnitSystem.UsCustomary),
                    _ => RecipeConverter.ConvertLine(line, factor, UnitSystem.Metric),
                };
                return (scaled.Text, scaled.Unscaled, scaled.IsRounded, scaled.IsConverted);
            });

            Assert.Equal(expected, variant.IngredientGroups.SelectMany(g => g.Lines).Select(l => (l.Text, l.Unscaled, l.IsRounded, l.IsConverted)));
        }
    }

    [Fact]
    public void A_line_kept_as_written_says_why_in_every_variant_that_would_change_it()
    {
        var snapshot = Recipe("Pie", ingredients: [(null, ["2 cups (flour", "1 cup (120 g) flour"])]);
        var preview = RecipePreviewer.Build(snapshot, Version, null);

        var doubled = Lines(preview, Two, RecipePreviewUnits.AsWritten);
        Assert.Equal([UnscaledReason.Unparsed, UnscaledReason.OtherAmounts], doubled.Select(l => l.Unscaled));
        Assert.Equal(["2 cups (flour", "1 cup (120 g) flour"], doubled.Select(l => l.Text));

        // A converted variant flags an unreadable line even at 1x (PP4.8).
        Assert.Equal(UnscaledReason.Unparsed, Lines(preview, One, RecipePreviewUnits.Metric)[0].Unscaled);
        Assert.Null(Lines(preview, One, RecipePreviewUnits.AsWritten)[0].Unscaled);
    }

    [Fact]
    public void A_measure_converts_and_says_so()
    {
        var preview = RecipePreviewer.Build(Recipe("Cake", ingredients: [(null, ["250 g butter"])]), Version, null);

        var us = Lines(preview, One, RecipePreviewUnits.Us).Single();
        Assert.True(us.IsConverted);
        Assert.DoesNotContain(" g ", us.Text, StringComparison.Ordinal);
        Assert.EndsWith(" butter", us.Text, StringComparison.Ordinal);
        Assert.False(Lines(preview, One, RecipePreviewUnits.Metric).Single().IsConverted);
    }

    [Fact]
    public void The_yield_is_scaled_in_the_cards_words_and_never_converted()
    {
        var preview = RecipePreviewer.Build(Full(), Version, null);

        Assert.Equal(
            [("4 servings", false), ("8 servings", false), ("16 servings", false), ("24 servings", false)],
            preview.Variants.Where(v => v.Units == RecipePreviewUnits.AsWritten).Select(v => (v.Yield!.Text, v.Yield.IsRounded)));
        Assert.All(preview.Variants, v => Assert.Equal(
            preview.Variants.Single(w => w.Factor == v.Factor && w.Units == RecipePreviewUnits.AsWritten).Yield,
            v.Yield));
    }

    [Fact]
    public void A_yield_with_no_word_is_its_amount_and_none_is_none()
    {
        var bare = RecipePreviewer.Build(Recipe("Rolls", yield: Quantity.Amount(Rational.Create(3, 1)), yieldUnit: "  "), Version, null);
        Assert.Equal(("1½", false), (bare.Variants[0].Yield!.Text, bare.Variants[0].Yield!.IsRounded));
        Assert.Equal("3", bare.Variants[3].Yield!.Text);

        Assert.All(RecipePreviewer.Build(Recipe("Toast"), Version, null).Variants, v => Assert.Null(v.Yield));
    }

    [Fact]
    public void Servings_asked_for_join_the_sizes_when_the_yield_is_one_whole_number()
    {
        var preview = RecipePreviewer.Build(Full(), Version, servings: 12);

        Assert.True(preview.OffersServings);
        var custom = preview.Variants.Skip(12).ToList();
        Assert.Equal(
            [(new RecipeFraction(3, 2), (int?)12, RecipePreviewUnits.AsWritten), (new RecipeFraction(3, 2), 12, RecipePreviewUnits.Us), (new RecipeFraction(3, 2), 12, RecipePreviewUnits.Metric)],
            custom.Select(v => (v.Factor, v.Servings, v.Units)));
        Assert.Equal("12 servings", custom[0].Yield!.Text);
    }

    [Theory]
    [InlineData(4, 6)]
    [InlineData(null, null)]
    public void Servings_are_ignored_for_a_yield_that_is_not_one_whole_number(int? low, int? high)
    {
        Quantity? yield = low is null ? null : Quantity.Range(Rational.Create(low.Value, 1), Rational.Create(high!.Value, 1));
        var preview = RecipePreviewer.Build(Recipe("Bread", yield: yield, yieldUnit: "loaves"), Version, servings: 12);

        Assert.False(preview.OffersServings);
        Assert.Equal(12, preview.Variants.Count);
        Assert.All(preview.Variants, v => Assert.Null(v.Servings));
    }

    [Fact]
    public void A_fractional_yield_offers_no_servings() =>
        Assert.False(RecipePreviewer.Build(Recipe("Jam", yield: Quantity.Amount(Rational.Create(3, 2)), yieldUnit: "jars"), Version, 4).OffersServings);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(RecipeLimits.MaxPreviewServings + 1)]
    public void Servings_out_of_range_are_a_callers_bug(int servings) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RecipePreviewer.Build(Full(), Version, servings));

    [Fact]
    public void The_most_servings_make_a_valid_size() =>
        Assert.Equal(15, RecipePreviewer.Build(Recipe("Soup", yield: Quantity.Amount(Rational.One), yieldUnit: "bowl", ingredients: [(null, ["1 cup stock"])]), Version, RecipeLimits.MaxPreviewServings).Variants.Count);

    [Fact]
    public void Steps_are_never_scaled_and_only_their_temperatures_convert()
    {
        var snapshot = Recipe("Bread", steps: [("Bake", ["Heat the oven to 425°F.", "Knead for 10 minutes."])]);
        var preview = RecipePreviewer.Build(snapshot, Version, null);

        var asWritten = preview.Steps.Single(s => s.Units == RecipePreviewUnits.AsWritten).Groups.Single();
        Assert.Equal("Bake", asWritten.Heading);
        Assert.Equal([("Heat the oven to 425°F.", false), ("Knead for 10 minutes.", false)], asWritten.Steps.Select(s => (s.Text, s.IsConverted)));

        var metric = preview.Steps.Single(s => s.Units == RecipePreviewUnits.Metric).Groups.Single().Steps;
        var expected = RecipeConverter.ConvertStep("Heat the oven to 425°F.", UnitSystem.Metric);
        Assert.Equal((expected.Text, true), (metric[0].Text, metric[0].IsConverted));
        Assert.Equal(("Knead for 10 minutes.", false), (metric[1].Text, metric[1].IsConverted));
        Assert.Equal(("Heat the oven to 425°F.", false), Single(preview, RecipePreviewUnits.Us, 0));
        Assert.Equal(snapshot.StepGroups[0].Steps.Select(s => s.Id.Value), metric.Select(s => s.Id));
    }

    [Fact]
    public void The_issues_are_the_reports_required_first_and_say_who_supplies_each()
    {
        var snapshot = Recipe("Toast", nutrition: Nutrition(calories: 10_000));
        var report = RecipeJsonLd.Write(snapshot, RecipeJsonLdContext.None).Issues;
        var issues = RecipePreviewer.Build(snapshot, Version, null).Issues;

        Assert.Equal(report.Order().ToHashSet(), issues.Select(i => i.Code).ToHashSet());
        Assert.Equal(
            [RecipeJsonLdIssue.ImageMissing, RecipeJsonLdIssue.YieldMissingForNutrition],
            issues.TakeWhile(i => i.Severity == RecipeJsonLdSeverity.Required).Select(i => i.Code));
        Assert.All(issues, i => Assert.Equal(RecipeJsonLdIssues.SeverityOf(i.Code), i.Severity));
        Assert.Equal(
            [RecipeJsonLdIssue.ImageMissing, RecipeJsonLdIssue.AuthorMissing, RecipeJsonLdIssue.DatePublishedMissing],
            issues.Where(i => i.From == RecipeJsonLdIssueSource.ThePost).Select(i => i.Code));
        Assert.Equal(report.Where(i => RecipeJsonLdIssues.SeverityOf(i) == RecipeJsonLdSeverity.Recommended), issues.Skip(2).Select(i => i.Code));
    }

    [Fact]
    public void A_full_recipe_lacks_only_what_its_post_will_give()
    {
        var issues = RecipePreviewer.Build(Full(), Version, null).Issues;
        Assert.All(issues, i => Assert.Equal(RecipeJsonLdIssueSource.ThePost, i.From));
    }

    [Fact]
    public void Only_the_image_the_author_and_the_publish_date_are_the_posts()
    {
        RecipeJsonLdIssue[] post = [RecipeJsonLdIssue.ImageMissing, RecipeJsonLdIssue.AuthorMissing, RecipeJsonLdIssue.DatePublishedMissing];
        Assert.All(Enum.GetValues<RecipeJsonLdIssue>(), issue => Assert.Equal(
            post.Contains(issue) ? RecipeJsonLdIssueSource.ThePost : RecipeJsonLdIssueSource.ThisRecipe,
            RecipeJsonLdIssues.SourceOf(issue)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecipeJsonLdIssues.SourceOf((RecipeJsonLdIssue)99));
    }

    // From review: within each severity the issues keep the report's own order, not only its members.
    [Fact]
    public void Within_each_severity_the_issues_keep_the_reports_order()
    {
        var snapshot = Recipe("Toast", nutrition: Nutrition(calories: 10_000), videoUrl: "https://www.youtube.com/watch?v=abc123");
        var report = RecipeJsonLd.Write(snapshot, RecipeJsonLdContext.None).Issues;
        var issues = RecipePreviewer.Build(snapshot, Version, null).Issues;

        Assert.Equal(
            [.. report.Where(i => RecipeJsonLdIssues.SeverityOf(i) == RecipeJsonLdSeverity.Required),
                .. report.Where(i => RecipeJsonLdIssues.SeverityOf(i) == RecipeJsonLdSeverity.Recommended)],
            issues.Select(i => i.Code));
    }

    // From review: at the stored cap, scaled to the most servings over a yield of one, every variant is made and none throws:
    // a factor's terms stay inside the cap, so the arithmetic stays far inside 64 bits (ScaleFactor).
    [Fact]
    public void The_largest_amounts_at_the_most_servings_make_every_variant()
    {
        var snapshot = Recipe(
            "Stock",
            yield: Quantity.Amount(Rational.One),
            yieldUnit: "pot",
            ingredients: [(null, ["999999 cups water", "1/999999 tsp salt", "999999 g flour", "999999 lb beef"])],
            steps: [(null, ["Simmer at 212°F.", "Rest at 100°C."])]);

        var preview = RecipePreviewer.Build(snapshot, Version, RecipeLimits.MaxPreviewServings);

        Assert.Equal(15, preview.Variants.Count);
        Assert.All(preview.Variants, v => Assert.Equal(4, v.IngredientGroups.Single().Lines.Count));
        Assert.Equal(new RecipeFraction(RecipeLimits.MaxPreviewServings, 1), preview.Variants[^1].Factor);
    }

    [Fact]
    public void The_same_snapshot_makes_the_same_preview() =>
        Assert.Equal(
            JsonSerializer.Serialize(RecipePreviewer.Build(Full(), Version, 6)),
            JsonSerializer.Serialize(RecipePreviewer.Build(Full(), Version, 6)));

    [Fact]
    public void An_empty_recipe_previews_with_nothing_in_it()
    {
        var preview = RecipePreviewer.Build(Recipe("Toast"), Version, null);
        Assert.All(preview.Variants, v => Assert.Empty(v.IngredientGroups));
        Assert.All(preview.Steps, s => Assert.Empty(s.Groups));
        Assert.Contains(preview.Issues, i => i.Code == RecipeJsonLdIssue.IngredientsMissing);
    }

    private static List<RecipePreviewLine> Lines(RecipePreview preview, RecipeFraction factor, RecipePreviewUnits units) =>
        [.. preview.Variants.Single(v => v.Factor == factor && v.Units == units && v.Servings is null).IngredientGroups.SelectMany(g => g.Lines)];

    private static (string, bool) Single(RecipePreview preview, RecipePreviewUnits units, int index)
    {
        var step = preview.Steps.Single(s => s.Units == units).Groups.SelectMany(g => g.Steps).ElementAt(index);
        return (step.Text, step.IsConverted);
    }
}
