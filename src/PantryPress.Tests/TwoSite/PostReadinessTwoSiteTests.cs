using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;
using PantryPress.Tests.Recipes;

namespace PantryPress.Tests.TwoSite;

// PP5.13: the readiness check's new read in the two-site world (tenancy.md, "Two-site test"). Recipes' readiness read is
// in the floor; a twin recipe with the same id on both sites is answered as the entered site's own; and a post whose body
// names the other site's recipe - planted, since a save refuses one - never reads a word of it. The routes are
// PostReadinessApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReadinessTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            domainServices: s => s.AddSingleton<IAccountPublishingEligibility>(_confirmed));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Recipes_readiness_read_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("prt-floor");

        // The floor seeds A's recipe and then B's, so each answered id's site is known by which was made first.
        var made = new List<RecipeId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<Domain.Modules.Recipes.Recipe>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var recipe = RecipeRows.Add(db).Recipe;
                made.Add(recipe.Id);
                return Task.FromResult(recipe);
            },
            async services =>
            {
                var answers = await services.GetRequiredService<IRecipeReadiness>().CheckAsync(made, CancellationToken.None);
                return [.. answers.Select(a => new object?[] { made.IndexOf(a.Id) == 0 ? world.A.Id : world.B.Id, a.Id })];
            });
    }

    [Fact]
    public async Task A_twin_recipe_with_the_same_id_is_answered_as_the_entered_sites_own()
    {
        var world = await _harness.SeedAsync("prt-twin");
        var id = new RecipeId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => RecipeRows.Add(db, recipeId: id).Recipe.Title = "Ours");
        await _harness.ChangeAsync(world.B.Id, db =>
        {
            var theirs = RecipeRows.Add(db, recipeId: id).Recipe;
            theirs.Title = "Theirs";
            theirs.Summary = null;

            // B's twin also has parts A's has not - two empty groups - so a read that picked up B's parts would show.
            var ingredients = RecipeRows.NewIngredientGroup(id);
            ingredients.Position = 1;
            var steps = RecipeRows.NewStepGroup(id);
            steps.Position = 1;
            db.AddRange(ingredients, steps);
        });

        await using var scope = _harness.In(world.A.Id);
        var answer = Assert.Single(await scope.ServiceProvider.GetRequiredService<IRecipeReadiness>().CheckAsync([id], CancellationToken.None));

        Assert.Equal("Ours", answer.Title);
        Assert.Equal(0, answer.EmptyGroups);
        Assert.DoesNotContain(answer.Issues, i => i.Code == RecipeJsonLdIssue.DescriptionMissing);
    }

    [Fact]
    public async Task A_card_naming_the_other_sites_recipe_never_reads_it()
    {
        var world = await _harness.SeedAsync("prt-card");
        _confirmed.Add(world.A.Owner);
        RecipeRowSet theirs = null!;
        await _harness.ChangeAsync(world.B.Id, db =>
        {
            theirs = RecipeRows.Add(db);
            theirs.Recipe.Summary = null;
            theirs.Recipe.CookMinutes = null;
        });
        var post = PostRows.NewPost();
        post.AuthorAccountId = world.A.Owner;
        post.SetBody(new BlockDocument([new RecipeCardBlock(theirs.Recipe.Id.Value)]));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var readiness = await scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>()
            .CheckAsync(world.A.Owner, world.A.Slug, post.Id, CancellationToken.None);

        Assert.True(readiness.IsSuccess, readiness.Error?.Code);
        Assert.Equal([PostReadinessCode.FeaturedImageMissing], readiness.Value.Items.Select(i => i.Code));

        // Exactly what a card naming no recipe at all hears.
        var nothing = PostRows.NewPost(slug: "nothing");
        nothing.AuthorAccountId = world.A.Owner;
        nothing.SetBody(new BlockDocument([new RecipeCardBlock(Guid.NewGuid())]));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(nothing));
        await using var again = _harness.In(world.A.Id);
        var unknown = await again.ServiceProvider.GetRequiredService<IPostReadinessFacade>()
            .CheckAsync(world.A.Owner, world.A.Slug, nothing.Id, CancellationToken.None);
        Assert.Equal(readiness.Value.Items, unknown.Value.Items);
    }

    // The same post id on both sites: A's post is the one checked, whatever B's twin holds - B's is in the trash, holds a
    // placeholder, and is by the shared account, and none of it reaches A's answer or A's reach.
    [Fact]
    public async Task A_twin_post_with_the_same_id_is_checked_as_the_entered_sites_own()
    {
        var world = await _harness.SeedAsync("prt-twin-post");
        _confirmed.Add(world.A.Owner);
        var id = new PostId(Guid.NewGuid());
        var ours = PostRows.NewPost(id);
        ours.AuthorAccountId = world.A.Editor;
        var theirs = PostRows.NewPost(id);
        theirs.AuthorAccountId = world.Shared;
        theirs.Title = "Theirs [[x]]";
        theirs.Status = PostStatus.Draft;
        theirs.FirstPublishedAt = null;
        theirs.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(ours));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(theirs));

        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>();
        var owners = await facade.CheckAsync(world.A.Owner, world.A.Slug, id, CancellationToken.None);
        var shared = await facade.CheckAsync(world.Shared, world.A.Slug, id, CancellationToken.None);

        Assert.True(owners.IsSuccess, owners.Error?.Code);
        Assert.True(owners.Value.Ready);
        Assert.Equal([PostReadinessCode.FeaturedImageMissing], owners.Value.Items.Select(i => i.Code));
        Assert.Equal(PostErrors.PostNotFound, shared.Error);
    }

    // The post itself: as A, B's post is no post, answered as an id nobody holds.
    [Fact]
    public async Task The_other_sites_post_is_no_post_here()
    {
        var world = await _harness.SeedAsync("prt-post");
        var onB = PostRows.NewPost();
        onB.AuthorAccountId = world.B.Owner;
        await _harness.ChangeAsync(world.B.Id, db => db.Add(onB));

        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>();

        Assert.Equal(PostErrors.PostNotFound, (await facade.CheckAsync(world.A.Owner, world.A.Slug, onB.Id, CancellationToken.None)).Error);
    }

    // A slug that names one site while the request entered another is a bug, never an answer about either.
    [Fact]
    public async Task A_slug_other_than_the_entered_sites_throws()
    {
        var world = await _harness.SeedAsync("prt-slug");
        var post = new PostId(Guid.NewGuid());

        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => facade.CheckAsync(world.Shared, world.B.Slug, post, CancellationToken.None));
    }
}
