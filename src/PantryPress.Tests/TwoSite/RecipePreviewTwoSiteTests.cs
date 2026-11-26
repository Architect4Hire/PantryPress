using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;

namespace PantryPress.Tests.TwoSite;

// PP4.15: the recipe preview over ApiService in the two-site world (tenancy.md, "Two-site test"). Both sites hold
// look-alike recipes with different lines, and the shared account previews each: every line, group, step, and version in a
// site's preview is that site's own. Another site's recipe, and every caller who is not an active member, are covered with
// the other recipe routes (RecipesApiTwoSiteTests.Routes); this file adds what only the preview says.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class RecipePreviewTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Each_sites_preview_holds_only_its_own_recipe()
    {
        var world = await _harness.SeedAsync("rpv-own");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "2 cups flour", "Bake at 350°F.");
        var onB = await CreateAsync(world.B.Slug, world.B.Owner, "3 cups sugar", "Bake at 400°F.");
        using var shared = _harness.ClientFor(world.Shared);

        var previewA = await PreviewAsync(shared, world.A.Slug, onA.Id);
        var previewB = await PreviewAsync(shared, world.B.Slug, onB.Id);

        foreach (var (preview, recipe, other) in new[] { (previewA, onA, onB), (previewB, onB, onA) })
        {
            Assert.Equal(recipe.Id, preview.RecipeId);
            Assert.Equal(recipe.Version, preview.Version);
            var lineIds = recipe.IngredientGroups.SelectMany(g => g.Lines).Select(l => l.Id).ToHashSet();
            var stepIds = recipe.StepGroups.SelectMany(g => g.Steps).Select(s => s.Id).ToHashSet();
            Assert.All(preview.Variants.SelectMany(v => v.IngredientGroups).SelectMany(g => g.Lines), l => Assert.Contains(l.Id, lineIds));
            Assert.All(preview.Steps.SelectMany(s => s.Groups).SelectMany(g => g.Steps), s => Assert.Contains(s.Id, stepIds));
            var text = JsonSerializer.Serialize(preview, Web);
            Assert.DoesNotContain(other.IngredientGroups[0].Lines[0].OriginalText, text, StringComparison.Ordinal);
            Assert.DoesNotContain(other.Id.ToString(), text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("4 cups flour", Line(previewA, 2, RecipePreviewUnits.AsWritten));
        Assert.Equal("6 cups sugar", Line(previewB, 2, RecipePreviewUnits.AsWritten));
    }

    // From the isolation audit: the other site's recipe, live or archived, is no recipe here in either direction - the
    // shared account is an Author on A and an Owner on B - answered exactly as an id nobody holds.
    [Fact]
    public async Task The_other_sites_recipe_live_or_archived_is_unknown_both_ways()
    {
        var world = await _harness.SeedAsync("rpv-cross");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "2 cups flour", "Stir.");
        var onB = await CreateAsync(world.B.Slug, world.B.Owner, "3 cups sugar", "Stir.");
        using var shared = _harness.ClientFor(world.Shared);
        var unknown = Guid.NewGuid();

        foreach (var archived in new[] { false, true })
        {
            if (archived)
            {
                foreach (var (slug, owner, id) in new[] { (world.A.Slug, world.A.Owner, onA.Id), (world.B.Slug, world.B.Owner, onB.Id) })
                {
                    using var client = _harness.ClientFor(owner);
                    using var archive = await client.PostAsync($"{Recipes(slug)}/{id}/archive", null);
                    Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
                }
            }

            foreach (var (slug, other) in new[] { (world.A.Slug, onB.Id), (world.B.Slug, onA.Id) })
            {
                using var crossed = await shared.GetAsync($"{Recipes(slug)}/{other}/preview");
                using var none = await shared.GetAsync($"{Recipes(slug)}/{unknown}/preview");
                await TwoSiteChecks.AssertIndistinguishableAsync(crossed, none, HttpStatusCode.NotFound, RecipeErrors.RecipeNotFound.Code);
            }
        }
    }

    // With no site entered, the preview reads nothing: the working copy's read needs the site, and throws (tenancy.md rule 2).
    [Fact]
    public async Task With_no_site_the_preview_throws_rather_than_read()
    {
        var world = await _harness.SeedAsync("rpv-nosite");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "1 egg", "Beat.");

        await using var scope = _harness.Scope();
        var previews = scope.ServiceProvider.GetRequiredService<IRecipePreviewFacade>();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => previews.PreviewAsync(new RecipeId(onA.Id), new RecipePreviewQuery(null), CancellationToken.None));
    }

    // Every member previews every recipe, as every member reads it (SITE-010): an Author someone else's, and an archived one.
    [Fact]
    public async Task An_author_previews_anyones_recipe_and_an_archived_one()
    {
        var world = await _harness.SeedAsync("rpv-author");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "1 cup milk", "Stir.");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var archive = await owner.PostAsync($"{Recipes(world.A.Slug)}/{onA.Id}/archive", null);
        Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        using var author = _harness.ClientFor(world.A.Author);

        var preview = await PreviewAsync(author, world.A.Slug, onA.Id);

        Assert.Equal(onA.Id, preview.RecipeId);
    }

    [Fact]
    public async Task Servings_are_previewed_for_a_whole_yield_and_checked_first()
    {
        var world = await _harness.SeedAsync("rpv-servings");
        using var owner = _harness.ClientFor(world.A.Owner);
        var content = RecipeEditorTests.Content() with { Yield = new RecipeQuantity(QuantityKind.Amount, new RecipeFraction(8, 1), null) };
        using var created = await owner.PostAsJsonAsync(Recipes(world.A.Slug), content, Web);
        var recipe = (await created.Content.ReadFromJsonAsync<RecipeDetail>(Web))!;

        var preview = await PreviewAsync(owner, world.A.Slug, recipe.Id, "?servings=12");
        Assert.True(preview.OffersServings);
        Assert.Equal(15, preview.Variants.Count);
        Assert.Equal("12 servings", preview.Variants[^1].Yield!.Text);

        foreach (var bad in new[] { "0", "1001", "abc" })
        {
            using var refused = await owner.GetAsync($"{Recipes(world.A.Slug)}/{recipe.Id}/preview?servings={bad}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("validation-failed", await refused.CodeAsync());
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal(["servings"], problem.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        }
    }

    // From review: a preview, by any member, with servings or without, changes nothing of the recipe - not its version, not
    // when it was last edited, not a part - though it reads under the recipe's update lock.
    [Fact]
    public async Task A_preview_changes_nothing()
    {
        var world = await _harness.SeedAsync("rpv-nothing");
        using var owner = _harness.ClientFor(world.A.Owner);
        var content = RecipeEditorTests.Content() with { Yield = new RecipeQuantity(QuantityKind.Amount, new RecipeFraction(8, 1), null) };
        using var created = await owner.PostAsJsonAsync(Recipes(world.A.Slug), content, Web);
        var recipe = (await created.Content.ReadFromJsonAsync<RecipeDetail>(Web))!;
        var before = await owner.GetStringAsync($"{Recipes(world.A.Slug)}/{recipe.Id}");

        foreach (var account in new[] { world.A.Owner, world.A.Author })
        {
            using var client = _harness.ClientFor(account);
            await PreviewAsync(client, world.A.Slug, recipe.Id);
            await PreviewAsync(client, world.A.Slug, recipe.Id, "?servings=3");
        }

        Assert.Equal(before, await owner.GetStringAsync($"{Recipes(world.A.Slug)}/{recipe.Id}"));
    }

    // From review: the preview follows the saves - after a save, it names the new version and shows the new words only.
    [Fact]
    public async Task The_preview_names_the_latest_save_and_shows_its_words()
    {
        var world = await _harness.SeedAsync("rpv-follows");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "2 cups flour", "Stir.");
        using var owner = _harness.ClientFor(world.A.Owner);
        Assert.Equal("4 cups flour", Line(await PreviewAsync(owner, world.A.Slug, onA.Id), 2, RecipePreviewUnits.AsWritten));

        var group = RecipesFacadeTests.Echo(onA).IngredientGroups![0]!;
        var changed = RecipesFacadeTests.Echo(onA) with
        {
            IngredientGroups = [group with { Lines = [new RecipeIngredientLineInput(group.Lines![0]!.Id, "3 cups rye flour")] }],
        };
        using var save = await owner.PutAsJsonAsync($"{Recipes(world.A.Slug)}/{onA.Id}", new UpdateRecipeRequest(onA.Version, changed), Web);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var saved = (await save.Content.ReadFromJsonAsync<RecipeDetail>(Web))!;

        var preview = await PreviewAsync(owner, world.A.Slug, onA.Id);
        Assert.Equal(saved.Version, preview.Version);
        Assert.NotEqual(onA.Version, preview.Version);
        Assert.Equal("6 cups rye flour", Line(preview, 2, RecipePreviewUnits.AsWritten));
        Assert.DoesNotContain("2 cups flour", JsonSerializer.Serialize(preview, Web), StringComparison.Ordinal);
    }

    // From review: the edges of servings at the route - its ends taken, anything else refused at servings, and servings for
    // a yield that offers none ignored, though still checked first.
    [Fact]
    public async Task Servings_are_taken_at_their_ends_refused_past_them_and_ignored_for_a_range()
    {
        var world = await _harness.SeedAsync("rpv-edges");
        using var owner = _harness.ClientFor(world.A.Owner);
        async Task<RecipeDetail> MakeAsync(RecipeQuantity yield)
        {
            using var created = await owner.PostAsJsonAsync(Recipes(world.A.Slug), RecipeEditorTests.Content() with { Yield = yield }, Web);
            return (await created.Content.ReadFromJsonAsync<RecipeDetail>(Web))!;
        }

        var whole = await MakeAsync(new RecipeQuantity(QuantityKind.Amount, new RecipeFraction(8, 1), null));
        var range = await MakeAsync(new RecipeQuantity(QuantityKind.Range, new RecipeFraction(6, 1), new RecipeFraction(8, 1)));

        foreach (var servings in new[] { 1, RecipeLimits.MaxPreviewServings })
        {
            var preview = await PreviewAsync(owner, world.A.Slug, whole.Id, $"?servings={servings}");
            Assert.Equal(servings, preview.Variants[^1].Servings);
        }

        foreach (var bad in new[] { "1.5", "-1", "99999999999" })
        {
            using var refused = await owner.GetAsync($"{Recipes(world.A.Slug)}/{whole.Id}/preview?servings={bad}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal(["servings"], problem.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        }

        var ignored = await PreviewAsync(owner, world.A.Slug, range.Id, "?servings=12");
        Assert.False(ignored.OffersServings);
        Assert.Equal(12, ignored.Variants.Count);
        using var checkedFirst = await owner.GetAsync($"{Recipes(world.A.Slug)}/{range.Id}/preview?servings=0");
        Assert.Equal(HttpStatusCode.BadRequest, checkedFirst.StatusCode);
    }

    [Fact]
    public async Task A_preview_is_written_on_the_wire_as_the_contract_says()
    {
        var world = await _harness.SeedAsync("rpv-wire");
        var onA = await CreateAsync(world.A.Slug, world.A.Owner, "1 cup (120 g) flour", "Bake.");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var response = await owner.GetAsync($"{Recipes(world.A.Slug)}/{onA.Id}/preview");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var variants = json.RootElement.GetProperty("variants");

        Assert.Equal("as-written", variants[0].GetProperty("units").GetString());
        Assert.Equal(1, variants[0].GetProperty("factor").GetProperty("numerator").GetInt64());
        Assert.Equal(2, variants[0].GetProperty("factor").GetProperty("denominator").GetInt64());
        Assert.Equal("other-amounts", variants[6].GetProperty("ingredientGroups")[0].GetProperty("lines")[0].GetProperty("unscaled").GetString());
        Assert.Contains(
            json.RootElement.GetProperty("issues").EnumerateArray(),
            i => i.GetProperty("code").GetString() == "image-missing" && i.GetProperty("severity").GetString() == "required"
                && i.GetProperty("from").GetString() == "the-post");
    }

    // The preview's allowance is its own, one bucket per account across its sites: reading never spends it.
    [Fact]
    public async Task The_preview_allowance_is_one_bucket_per_account_across_its_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:RecipePreviewsPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("rpv-limits");
        using var shared = harness.ClientFor(world.Shared);
        using var other = harness.ClientFor(world.A.Owner);
        var onA = await CreateAsync(harness, world.A.Slug, world.A.Owner, "1 egg", "Beat.");
        var onB = await CreateAsync(harness, world.B.Slug, world.B.Owner, "2 eggs", "Beat.");

        using var first = await shared.GetAsync($"{Recipes(world.A.Slug)}/{onA.Id}/preview");
        using var second = await shared.GetAsync($"{Recipes(world.B.Slug)}/{onB.Id}/preview");
        using var third = await shared.GetAsync($"{Recipes(world.A.Slug)}/{onA.Id}/preview");
        using var read = await shared.GetAsync($"{Recipes(world.A.Slug)}/{onA.Id}");
        using var otherAccount = await other.GetAsync($"{Recipes(world.A.Slug)}/{onA.Id}/preview");

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK, HttpStatusCode.OK],
            new[] { first.StatusCode, second.StatusCode, third.StatusCode, read.StatusCode, otherAccount.StatusCode });

        // And the other way: reading, however often, never spends the preview's allowance.
        using var reader = harness.ClientFor(world.B.Owner);
        for (var i = 0; i < 3; i++)
        {
            using var reading = await reader.GetAsync($"{Recipes(world.B.Slug)}/{onB.Id}");
            Assert.Equal(HttpStatusCode.OK, reading.StatusCode);
        }

        using var afterReads = await reader.GetAsync($"{Recipes(world.B.Slug)}/{onB.Id}/preview");
        Assert.Equal(HttpStatusCode.OK, afterReads.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
        Assert.Equal("too-many-requests", await third.CodeAsync());
    }

    private Task<RecipeDetail> CreateAsync(string slug, Domain.Modules.Accounts.Contracts.AccountId account, string line, string step) =>
        CreateAsync(_harness, slug, account, line, step);

    private static async Task<RecipeDetail> CreateAsync(
        TwoSiteHarness harness,
        string slug,
        Domain.Modules.Accounts.Contracts.AccountId account,
        string line,
        string step)
    {
        using var client = harness.ClientFor(account);
        var content = RecipeEditorTests.Content(
            ingredients: [new RecipeIngredientGroupInput(null, "For the batter", [new(null, line)])],
            steps: [new RecipeStepGroupInput(null, null, [new(null, step)])]);
        using var response = await client.PostAsJsonAsync(Recipes(slug), content, Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RecipeDetail>(Web))!;
    }

    private static async Task<RecipePreview> PreviewAsync(HttpClient client, string slug, Guid recipe, string query = "")
    {
        using var response = await client.GetAsync($"{Recipes(slug)}/{recipe}/preview{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RecipePreview>(Web))!;
    }

    private static string Line(RecipePreview preview, long factor, RecipePreviewUnits units) =>
        preview.Variants.Single(v => v.Factor == new RecipeFraction(factor, 1) && v.Units == units && v.Servings is null)
            .IngredientGroups.Single().Lines.Single().Text;

    private static string Recipes(string slug) => $"/api/v1/sites/{slug}/recipes";
}
