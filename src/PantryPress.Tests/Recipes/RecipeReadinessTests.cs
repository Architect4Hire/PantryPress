using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Recipes;

// PP5.13 (POST-006, RCP-008): what a post's readiness check asks of the recipes its cards name. Each recipe of the entered
// site is answered once, in the order asked, archived or not, with exactly the issues the recipe preview lists and the
// number of its empty groups; an id of nothing is left out; and nothing is written. Another site's recipe is
// PostReadinessTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class RecipeReadinessTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Each_recipe_is_answered_once_in_the_order_asked_with_the_previews_issues()
    {
        var world = await _harness.SeedAsync("rrd-order");
        RecipeRowSet first = null!;
        RecipeRowSet second = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            first = RecipeRows.Add(db);
            second = RecipeRows.Add(db);
            second.Recipe.Title = "Plum cake";
            second.Recipe.Summary = null;
            second.Recipe.PrepMinutes = null;
        });

        var answers = await CheckAsync(world.A.Id, second.Recipe.Id, new RecipeId(Guid.NewGuid()), first.Recipe.Id, second.Recipe.Id);

        Assert.Equal([second.Recipe.Id, first.Recipe.Id], answers.Select(a => a.Id));
        Assert.Equal(["Plum cake", "Apple pie"], answers.Select(a => a.Title));
        Assert.Equal(RecipePreviewer.Issues(RecipeRows.WorkingCopy(second).ToSnapshot()), answers[0].Issues);
        Assert.Equal(RecipePreviewer.Issues(RecipeRows.WorkingCopy(first).ToSnapshot()), answers[1].Issues);
        Assert.Contains(answers[0].Issues, i => i.Code == RecipeJsonLdIssue.DescriptionMissing);
        Assert.Contains(answers[0].Issues, i => i.Code == RecipeJsonLdIssue.PrepTimeMissing);
        Assert.All(answers, a => Assert.Equal(0, a.EmptyGroups));
    }

    [Fact]
    public async Task Empty_ingredient_and_step_groups_are_counted()
    {
        var world = await _harness.SeedAsync("rrd-empty");
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            rows = RecipeRows.Add(db);
            var ingredients = RecipeRows.NewIngredientGroup(rows.Recipe.Id);
            ingredients.Position = 1;
            ingredients.Heading = "For the glaze";
            var steps = RecipeRows.NewStepGroup(rows.Recipe.Id);
            steps.Position = 1;
            steps.Heading = "Glaze it";
            db.AddRange(ingredients, steps);
        });

        var answer = Assert.Single(await CheckAsync(world.A.Id, rows.Recipe.Id));

        Assert.Equal(2, answer.EmptyGroups);
    }

    [Fact]
    public async Task An_archived_recipe_is_still_answered_and_nothing_is_written()
    {
        var world = await _harness.SeedAsync("rrd-archived");
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            rows = RecipeRows.Add(db);
            rows.Recipe.ArchivedAt = RecipeRows.Created.AddDays(1);
        });
        var before = await VersionAsync(world.A.Id, rows.Recipe.Id);

        Assert.Single(await CheckAsync(world.A.Id, rows.Recipe.Id));
        Assert.Equal(before, await VersionAsync(world.A.Id, rows.Recipe.Id));
    }

    [Fact]
    public async Task Asking_about_no_recipe_answers_nothing()
    {
        var world = await _harness.SeedAsync("rrd-none");

        Assert.Empty(await CheckAsync(world.A.Id));
        Assert.Empty(await CheckAsync(world.A.Id, new RecipeId(Guid.NewGuid())));
    }

    private async Task<IReadOnlyList<RecipeReadiness>> CheckAsync(SiteId site, params RecipeId[] recipes)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IRecipeReadiness>().CheckAsync(recipes, CancellationToken.None);
    }

    private async Task<byte[]> VersionAsync(SiteId site, RecipeId recipe)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Recipe>()
            .Where(r => r.Id == recipe).Select(r => r.Version).SingleAsync();
    }
}
