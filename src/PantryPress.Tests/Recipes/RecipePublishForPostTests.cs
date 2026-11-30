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

// PP5.14 (RCP-007, PP-D04): the recipes a post's cards name, frozen with the post. Each of the entered site's recipes is
// frozen once as a published revision as it stands, answered in the order asked with the readiness of exactly what was
// frozen; an unchanged recipe reuses its revision; an archived one is frozen and says so; an id of nothing is left out; a
// twin of the other site's with the same id is frozen from the entered site's own working copy; and the other site's recipe
// over a post's publish is PostPublishingApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class RecipePublishForPostTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Each_recipe_is_frozen_once_as_published_in_the_order_asked()
    {
        var world = await _harness.SeedAsync("rpp-order");
        RecipeRowSet first = null!;
        RecipeRowSet second = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            first = RecipeRows.Add(db);
            second = RecipeRows.Add(db);
            second.Recipe.Summary = null;
        });

        var frozen = await FreezeAsync(world.A.Id, second.Recipe.Id, new RecipeId(Guid.NewGuid()), first.Recipe.Id, second.Recipe.Id);

        Assert.Equal([second.Recipe.Id, first.Recipe.Id], frozen.Select(f => f.Readiness.Id));
        Assert.All(frozen, f => Assert.Equal((RecipeRevisionKind.Published, true), (f.Revision.Kind, f.Revision.Created)));
        Assert.Equal(RecipePreviewer.Issues(RecipeRows.WorkingCopy(second).ToSnapshot()), frozen[0].Readiness.Issues);
        foreach (var answer in frozen)
        {
            var revision = Assert.Single(await RevisionsAsync(world.A.Id, answer.Readiness.Id));
            Assert.Equal((answer.Revision.Id, answer.Revision.Number, RecipeRevisionKind.Published), (revision.Id, revision.Number, revision.Kind));
        }
    }

    // A publish repeated adds nothing; a recipe changed since is frozen anew.
    [Fact]
    public async Task An_unchanged_recipe_reuses_its_revision_and_a_changed_one_is_frozen_again()
    {
        var world = await _harness.SeedAsync("rpp-again");
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db => rows = RecipeRows.Add(db));

        var first = Assert.Single(await FreezeAsync(world.A.Id, rows.Recipe.Id));
        var again = Assert.Single(await FreezeAsync(world.A.Id, rows.Recipe.Id));
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Recipe>().Single(r => r.Id == rows.Recipe.Id).Title = "Plum pie");
        var changed = Assert.Single(await FreezeAsync(world.A.Id, rows.Recipe.Id));

        Assert.Equal((first.Revision.Id, false), (again.Revision.Id, again.Revision.Created));
        Assert.NotEqual(first.Revision.Id, changed.Revision.Id);
        Assert.Equal((first.Revision.Number + 1, "Plum pie"), (changed.Revision.Number, changed.Readiness.Title));
        Assert.Equal(2, (await RevisionsAsync(world.A.Id, rows.Recipe.Id)).Count);
    }

    [Fact]
    public async Task An_archived_recipe_is_frozen_and_says_it_is_archived()
    {
        var world = await _harness.SeedAsync("rpp-archived");
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            rows = RecipeRows.Add(db);
            rows.Recipe.ArchivedAt = RecipeRows.Created.AddDays(1);
        });

        var frozen = Assert.Single(await FreezeAsync(world.A.Id, rows.Recipe.Id));

        Assert.True(frozen.Readiness.Archived);
    }

    // Twins: B holds a recipe with A's exact id, different words and an empty group, and a revision of its own. Freezing as A
    // freezes A's working copy into A's history alone; B's history is untouched; and B's own id, which A lacks, is nothing.
    [Fact]
    public async Task A_twin_recipe_is_frozen_from_the_entered_sites_own_copy()
    {
        var world = await _harness.SeedAsync("rpp-twin");
        var id = new RecipeId(Guid.NewGuid());
        RecipeRowSet onlyB = null!;
        await _harness.ChangeAsync(world.A.Id, db => RecipeRows.Add(db, recipeId: id).Recipe.Title = "Ours");
        await _harness.ChangeAsync(world.B.Id, db =>
        {
            var theirs = RecipeRows.Add(db, recipeId: id).Recipe;
            theirs.Title = "Theirs";
            var empty = RecipeRows.NewStepGroup(id);
            empty.Position = 1;
            db.Add(empty);
            onlyB = RecipeRows.Add(db);
        });
        var theirFirst = Assert.Single(await FreezeAsync(world.B.Id, id));
        var theirsBefore = await RevisionsAsync(world.B.Id, id);

        var ours = Assert.Single(await FreezeAsync(world.A.Id, id));

        Assert.Equal(("Ours", 0, 1), (ours.Readiness.Title, ours.Readiness.EmptyGroups, ours.Revision.Number));
        Assert.NotEqual(theirFirst.Revision.Id, ours.Revision.Id);
        Assert.Single(await RevisionsAsync(world.A.Id, id));
        Assert.Equal(theirsBefore.Select(r => r.Id), (await RevisionsAsync(world.B.Id, id)).Select(r => r.Id));
        Assert.Empty(await FreezeAsync(world.A.Id, onlyB.Recipe.Id));
        Assert.Empty(await RevisionsAsync(world.A.Id, onlyB.Recipe.Id));
    }

    [Fact]
    public async Task Asking_about_nothing_freezes_nothing()
    {
        var world = await _harness.SeedAsync("rpp-none");

        Assert.Empty(await FreezeAsync(world.A.Id));
        Assert.Empty(await FreezeAsync(world.A.Id, new RecipeId(Guid.NewGuid())));
    }

    private async Task<IReadOnlyList<RecipePublishedForPost>> FreezeAsync(SiteId site, params RecipeId[] recipes)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IRecipeRevisionsFacade>().PublishForPostAsync(recipes, default);
    }

    private async Task<List<RecipeRevision>> RevisionsAsync(SiteId site, RecipeId recipe)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<RecipeRevision>()
            .AsNoTracking().Where(r => r.RecipeId == recipe).ToListAsync();
    }
}
