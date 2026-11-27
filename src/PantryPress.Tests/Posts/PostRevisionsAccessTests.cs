using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.12 (POST-003, SITE-010, RCP-009): who reaches a post's history, and the rules a restore keeps because it is a save.
// An Owner or Editor reaches every post's history, an Author only their own - anyone else's is a post that is not here,
// on all three calls; a stranger reaches no site at all; a post in the trash is never restored into; and a recipe card a
// version shows is checked as the site's own before it is put back. PostRevisionsFacadeTests holds what a restore does;
// the two-site cases are PostRevisionsTwoSiteTests' and PostRevisionsApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRevisionsAccessTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: s => s.AddSingleton<IClock>(_clock));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("owner")]
    [InlineData("editor")]
    public async Task An_owner_or_editor_reaches_any_posts_history(string who)
    {
        var world = await _harness.SeedAsync("pra-" + who);
        var caller = who == "owner" ? world.A.Owner : world.A.Editor;
        var (post, first) = await PostWithHistoryAsync(world.A, author: world.A.Author);

        Assert.Single(Succeeded(await ListAsync(world.A, caller, post.Id)).Items);
        Assert.Contains(
            Succeeded(await CompareAsync(world.A, caller, post.Id, first, null)).Fields,
            f => f is { Field: PostField.Title, Changed: true, To: "Lime tart" });
        Assert.True(Succeeded(await RestoreAsync(world.A, caller, post.Id, first, await VersionAsync(world.A, post.Id))).Changed);
    }

    [Fact]
    public async Task An_author_reaches_their_own_posts_history()
    {
        var world = await _harness.SeedAsync("pra-own");
        var (post, first) = await PostWithHistoryAsync(world.A, author: world.A.Author);

        Assert.Single(Succeeded(await ListAsync(world.A, world.A.Author, post.Id)).Items);
        Succeeded(await CompareAsync(world.A, world.A.Author, post.Id, first, null));
        var restored = Succeeded(await RestoreAsync(world.A, world.A.Author, post.Id, first, await VersionAsync(world.A, post.Id)));

        Assert.True(restored.Changed);
        Assert.Equal(world.A.Author.Value, restored.Current.AuthorId);
    }

    // SITE-010: someone else's post is one an Author does not see, so its history answers exactly as a post that never
    // existed does, on every call - and the restore that is refused writes nothing.
    [Fact]
    public async Task Someone_elses_post_is_no_post_to_an_author_on_every_call()
    {
        var world = await _harness.SeedAsync("pra-theirs");
        var (post, first) = await PostWithHistoryAsync(world.A, author: world.A.Editor);
        var unknown = new PostId(Guid.NewGuid());
        var version = await VersionAsync(world.A, post.Id);
        var before = await RowAsync(world.A, post.Id);

        (Error? Theirs, Error? Nothing)[] answers =
        [
            ((await ListAsync(world.A, world.A.Author, post.Id)).Error, (await ListAsync(world.A, world.A.Author, unknown)).Error),
            ((await CompareAsync(world.A, world.A.Author, post.Id, first, null)).Error,
                (await CompareAsync(world.A, world.A.Author, unknown, first, null)).Error),
            ((await RestoreAsync(world.A, world.A.Author, post.Id, first, version)).Error,
                (await RestoreAsync(world.A, world.A.Author, unknown, first, version)).Error),
        ];

        foreach (var (theirs, nothing) in answers)
        {
            Assert.Equal(PostErrors.PostNotFound, theirs);
            Assert.Equal(nothing, theirs);
        }

        Assert.Equal(before, await RowAsync(world.A, post.Id));
        Assert.Equal(1, await CountAsync(world.A, post.Id));
    }

    // A post nobody is the author of is one only an Owner or Editor reaches.
    [Fact]
    public async Task A_post_with_no_byline_is_no_post_to_an_author()
    {
        var world = await _harness.SeedAsync("pra-nobody");
        var (post, _) = await PostWithHistoryAsync(world.A, author: null);

        Assert.Equal(PostErrors.PostNotFound, (await ListAsync(world.A, world.A.Author, post.Id)).Error);
        Assert.Single(Succeeded(await ListAsync(world.A, world.A.Owner, post.Id)).Items);
    }

    // Someone who is no member of the site - a stranger, or a member suspended there - reaches no site at all: the site
    // policy refuses them first, and the facade answers the same if it is ever asked.
    [Fact]
    public async Task A_stranger_or_a_suspended_member_reaches_no_site()
    {
        var world = await _harness.SeedAsync("pra-stranger");
        var (post, first) = await PostWithHistoryAsync(world.A, author: world.A.Author);
        var version = await VersionAsync(world.A, post.Id);

        foreach (var caller in new[] { world.Stranger, world.A.Suspended })
        {
            Assert.Equal(SiteErrors.SiteNotFound, (await ListAsync(world.A, caller, post.Id)).Error);
            Assert.Equal(SiteErrors.SiteNotFound, (await CompareAsync(world.A, caller, post.Id, first, null)).Error);
            Assert.Equal(SiteErrors.SiteNotFound, (await RestoreAsync(world.A, caller, post.Id, first, version)).Error);
        }

        Assert.Equal(1, await CountAsync(world.A, post.Id));
    }

    // A restore is a save, and nothing in the trash is edited (PP5.6): it is refused, and nothing is written. Its history
    // can still be read and compared, so a blogger can see what a post held before putting it back.
    [Fact]
    public async Task A_post_in_the_trash_is_never_restored_into()
    {
        var world = await _harness.SeedAsync("pra-trash");
        var post = PostRows.NewDraft();
        post.AuthorAccountId = world.A.Author;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var first = await SaveAsync(world.A, post.Id);
        _clock.Now = Start.AddDays(1);
        await EditAsync(world.A, post.Id, p =>
        {
            p.Title = "Rewritten";
            p.DeletedAt = _clock.Now;
        });
        var version = await VersionAsync(world.A, post.Id);
        var before = await RowAsync(world.A, post.Id);

        var refused = await RestoreAsync(world.A, world.A.Owner, post.Id, first, version);

        Assert.Equal(PostErrors.PostDeleted, refused.Error);
        Assert.Equal(before, await RowAsync(world.A, post.Id));
        Assert.Equal(1, await CountAsync(world.A, post.Id));
        Assert.Single(Succeeded(await ListAsync(world.A, world.A.Owner, post.Id)).Items);
        Assert.Contains(
            Succeeded(await CompareAsync(world.A, world.A.Owner, post.Id, first, null)).Fields,
            f => f is { Field: PostField.Title, Changed: true, From: "Draft", To: "Rewritten" });
    }

    // RCP-009: a version whose recipe card names a recipe this blog does not have - here one that never was, since a
    // recipe is archived rather than deleted - is refused at that card's place, as a save holding it would be, and the post
    // is left exactly as it was.
    [Fact]
    public async Task A_version_whose_recipe_card_is_not_the_blogs_own_is_refused_at_the_card()
    {
        var world = await _harness.SeedAsync("pra-card-none");
        var post = await PostAsync(world.A, author: world.A.Owner);
        var planted = Planted(post.Id, 1, CardBody(Guid.NewGuid()), post);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(planted));
        var before = await RowAsync(world.A, post.Id);

        var refused = await RestoreAsync(world.A, world.A.Owner, post.Id, planted.Id.Value, await VersionAsync(world.A, post.Id));

        Assert.False(refused.IsSuccess);
        Assert.Equal("validation-failed", refused.Error!.Code);
        Assert.Equal(["body.doc.content[1].attrs.recipeId"], refused.Error.Fields.Keys);
        Assert.Equal([PostMessages.UnknownRecipe], refused.Error.Fields["body.doc.content[1].attrs.recipeId"]);
        Assert.Equal(before, await RowAsync(world.A, post.Id));
        Assert.Equal(1, await CountAsync(world.A, post.Id));
    }

    // And another site's recipe is no recipe of this blog's either: one site's post never comes to point at another's.
    [Fact]
    public async Task A_version_whose_recipe_card_is_another_sites_recipe_is_refused()
    {
        var world = await _harness.SeedAsync("pra-card-theirs");
        var post = await PostAsync(world.A, author: world.A.Owner);
        var planted = Planted(post.Id, 1, CardBody(await RecipeAsync(world.B.Id)), post);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(planted));

        var refused = await RestoreAsync(world.A, world.A.Owner, post.Id, planted.Id.Value, await VersionAsync(world.A, post.Id));

        Assert.Equal("validation-failed", refused.Error!.Code);
        Assert.Equal(1, await CountAsync(world.A, post.Id));
    }

    [Fact]
    public async Task A_version_whose_recipe_card_is_the_blogs_own_is_restored()
    {
        var world = await _harness.SeedAsync("pra-card-own");
        var ours = await RecipeAsync(world.A.Id);
        var post = await PostAsync(world.A, author: world.A.Owner);
        var planted = Planted(post.Id, 1, CardBody(ours), post);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(planted));

        var restored = Succeeded(await RestoreAsync(
            world.A,
            world.A.Owner,
            post.Id,
            planted.Id.Value,
            await VersionAsync(world.A, post.Id)));

        Assert.True(restored.Changed);
        Assert.Contains(ours.ToString("D"), restored.Current.Body.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<(Post Post, Guid First)> PostWithHistoryAsync(SeededSite site, AccountId? author)
    {
        var post = await PostAsync(site, author);
        var first = await SaveAsync(site, post.Id);
        _clock.Now = Start.AddDays(1);
        await EditAsync(site, post.Id, p => p.Title = "Lime tart");
        return (post, first);
    }

    private async Task<Post> PostAsync(SeededSite site, AccountId? author)
    {
        var post = PostRows.NewPost();
        post.AuthorAccountId = author;
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return post;
    }

    // The post's first version, as its own save keeps one.
    private async Task<Guid> SaveAsync(SeededSite site, PostId post)
    {
        var version = await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        var saved = await Facade(scope).SaveDraftRevisionAsync(new SaveDraftRevisionRequest(post, version), CancellationToken.None);
        return Succeeded(saved).Id;
    }

    private async Task<Result<PostRevisionPage>> ListAsync(SeededSite site, AccountId caller, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Facade(scope).ListAsync(caller, site.Slug, new ListPostRevisionsRequest(post), CancellationToken.None);
    }

    private async Task<Result<PostRevisionComparison>> CompareAsync(
        SeededSite site,
        AccountId caller,
        PostId post,
        Guid? from,
        Guid? to)
    {
        await using var scope = _harness.In(site.Id);
        return await Facade(scope).CompareAsync(
            caller,
            site.Slug,
            new ComparePostRevisionsRequest(
                post,
                from is { } f ? new PostRevisionId(f) : null,
                to is { } t ? new PostRevisionId(t) : null),
            CancellationToken.None);
    }

    private async Task<Result<PostRevisionRestored>> RestoreAsync(
        SeededSite site,
        AccountId caller,
        PostId post,
        Guid revision,
        byte[] version)
    {
        await using var scope = _harness.In(site.Id);
        return await Facade(scope).RestoreAsync(
            caller,
            site.Slug,
            new RestorePostRevisionRequest(post, new PostRevisionId(revision), PostVersion.Write(version)),
            CancellationToken.None);
    }

    private static IPostRevisionsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>();

    private async Task EditAsync(SeededSite site, PostId post, Action<Post> edit) =>
        await _harness.ChangeAsync(site.Id, db =>
        {
            var row = db.Set<Post>().Single(p => p.Id == post);
            edit(row);
            row.UpdatedAt = _clock.Now;
        });

    private async Task<byte[]> VersionAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .Where(p => p.Id == post).Select(p => p.Version).SingleAsync();
    }

    // Every column a restore could move, so "untouched" means untouched.
    private async Task<string> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        var row = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
        return string.Join(
            "|",
            row.Title,
            row.Slug,
            row.Excerpt,
            row.Body,
            row.SeoTitle,
            row.MetaDescription,
            row.CanonicalUrl,
            row.UpdatedAt.ToString("O"),
            Convert.ToBase64String(row.Version));
    }

    private async Task<int> CountAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .CountAsync(r => r.PostId == post);
    }

    private async Task<Guid> RecipeAsync(SiteId site)
    {
        var recipe = new Domain.Modules.Recipes.Recipe
        {
            Id = new Domain.Modules.Recipes.Contracts.RecipeId(Guid.NewGuid()),
            Title = "Lemon tart",
            CreatedAt = Start,
            UpdatedAt = Start,
        };
        await _harness.ChangeAsync(site, db => db.Add(recipe));
        return recipe.Id.Value;
    }

    // A body whose second block is a recipe card, as the editor writes one after an opening paragraph.
    private static BlockDocument CardBody(Guid recipe) =>
        new([new ParagraphBlock([new TextRun("Make this one.", null, false, false)]), new RecipeCardBlock(recipe)]);

    // A version holding the post's words with another body, written as a save would write it.
    private static PostRevision Planted(PostId post, int number, BlockDocument body, Post row)
    {
        var document = PostSnapshotJson.Write(PostSnapshot.Of(row) with { Body = body });
        return PostRevisionRules.NewRevision(
            new PostRevisionId(Guid.NewGuid()),
            post,
            number,
            PostRevisionKind.Draft,
            document,
            Start);
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }
}
