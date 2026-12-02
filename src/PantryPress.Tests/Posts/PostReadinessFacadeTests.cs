using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.13 (POST-006, ACCT-001, SITE-010): the readiness check's facade against the migrated database. Who reaches a post's
// readiness is who reaches the post - an Author's answer for anyone else's is the one an unknown id gets - a post in the
// trash is put back first, the caller's own email address decides the blocking item and nobody else's does, the cards'
// recipes are asked of Recipes, the version checked is named, and nothing is written. The account check is a stand-in
// here, because the harness registers no Accounts module; PostReadinessApiTwoSiteTests runs the real one.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReadinessFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private readonly ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            domainServices: s => s.AddSingleton<IAccountPublishingEligibility>(_confirmed));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("owner")]
    [InlineData("editor")]
    [InlineData("author")]
    public async Task A_member_who_reaches_the_post_hears_its_readiness(string who)
    {
        var world = await _harness.SeedAsync("prd-" + who);
        var caller = who switch { "owner" => world.A.Owner, "editor" => world.A.Editor, _ => world.A.Author };
        _confirmed.Add(caller);
        var post = await PostAsync(world.A, p => p.AuthorAccountId = world.A.Author);

        var readiness = Succeeded(await CheckAsync(world.A, caller, post.Id));

        Assert.Equal(post.Id.Value, readiness.PostId);
        Assert.Equal(PostVersion.Write(await VersionAsync(world.A, post.Id)), readiness.Version);
        Assert.True(readiness.Ready);

        // A post with no featured image (PP6.1b) hears that and nothing else: a warning, so it is still ready.
        Assert.Equal([PostReadinessCode.FeaturedImageMissing], readiness.Items.Select(i => i.Code));
    }

    // SITE-010: someone else's post, and a post nobody is the author of, are posts an Author does not see - answered as
    // an id that names nothing.
    [Fact]
    public async Task Someone_elses_post_is_no_post_to_an_author()
    {
        var world = await _harness.SeedAsync("prd-theirs");
        var theirs = await PostAsync(world.A, p => p.AuthorAccountId = world.A.Editor, slug: "theirs");
        var nobodys = await PostAsync(world.A, p => p.AuthorAccountId = null, slug: "nobodys");
        var unknown = (await CheckAsync(world.A, world.A.Author, new PostId(Guid.NewGuid()))).Error;

        Assert.Equal(PostErrors.PostNotFound, unknown);
        Assert.Equal(unknown, (await CheckAsync(world.A, world.A.Author, theirs.Id)).Error);
        Assert.Equal(unknown, (await CheckAsync(world.A, world.A.Author, nobodys.Id)).Error);
    }

    [Fact]
    public async Task A_stranger_or_a_suspended_member_reaches_no_site()
    {
        var world = await _harness.SeedAsync("prd-stranger");
        var post = await PostAsync(world.A, p => p.AuthorAccountId = world.A.Owner);

        Assert.Equal(SiteErrors.SiteNotFound, (await CheckAsync(world.A, world.Stranger, post.Id)).Error);
        Assert.Equal(SiteErrors.SiteNotFound, (await CheckAsync(world.A, world.A.Suspended, post.Id)).Error);
    }

    [Fact]
    public async Task A_post_in_the_trash_is_put_back_first()
    {
        var world = await _harness.SeedAsync("prd-trash");
        _confirmed.Add(world.A.Owner);
        var post = await PostAsync(world.A, p =>
        {
            p.Status = PostStatus.Draft;
            p.FirstPublishedAt = null;
            p.DeletedAt = PostRows.Published;
        });

        Assert.Equal(PostErrors.PostDeleted, (await CheckAsync(world.A, world.A.Owner, post.Id)).Error);
    }

    // ACCT-001: the caller's own address decides it - a post by someone confirmed is still not ready for a caller who
    // is not, and the other way round.
    [Fact]
    public async Task The_callers_own_unconfirmed_address_blocks()
    {
        var world = await _harness.SeedAsync("prd-email");
        _confirmed.Add(world.A.Author);
        var post = await PostAsync(world.A, p => p.AuthorAccountId = world.A.Author);

        var owners = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));
        var authors = Succeeded(await CheckAsync(world.A, world.A.Author, post.Id));

        Assert.False(owners.Ready);
        Assert.Equal(
            [(PostReadinessCode.EmailNotVerified, PostReadinessSeverity.Blocking), (PostReadinessCode.FeaturedImageMissing, PostReadinessSeverity.Warning)],
            owners.Items.Select(i => (i.Code, i.Severity)));
        Assert.True(authors.Ready);
    }

    // Warnings never stop a post: a post with nothing but warnings is ready.
    [Fact]
    public async Task A_post_with_only_warnings_is_ready_and_one_with_a_blocking_item_is_not()
    {
        var world = await _harness.SeedAsync("prd-ready");
        _confirmed.Add(world.A.Owner);
        var warned = await PostAsync(world.A, p => p.MetaDescription = null, slug: "warned");
        var blocked = await PostAsync(world.A, p => p.Title = "Lemon tart by [[your name]]", slug: "blocked");

        var warnings = Succeeded(await CheckAsync(world.A, world.A.Owner, warned.Id));
        var blocking = Succeeded(await CheckAsync(world.A, world.A.Owner, blocked.Id));

        Assert.True(warnings.Ready);
        Assert.Equal([PostReadinessCode.MetaDescriptionMissing, PostReadinessCode.FeaturedImageMissing], warnings.Items.Select(i => i.Code));
        Assert.False(blocking.Ready);
        Assert.Equal(
            [(PostReadinessCode.PlaceholderLeft, "title"), (PostReadinessCode.FeaturedImageMissing, "featuredImage")],
            blocking.Items.Select(i => (i.Code, i.Path)));
    }

    [Fact]
    public async Task A_recipe_cards_recipe_is_asked_of_recipes_and_reported_at_its_card()
    {
        var world = await _harness.SeedAsync("prd-recipe");
        _confirmed.Add(world.A.Owner);
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            rows = RecipeRows.Add(db);
            rows.Recipe.Summary = null;
            rows.Recipe.VideoUrl = null;
            var empty = RecipeRows.NewStepGroup(rows.Recipe.Id);
            empty.Position = 1;
            db.Add(empty);
        });
        var post = await PostAsync(world.A, p => p.SetBody(new BlockDocument(
        [
            new ParagraphBlock([new TextRun("Here it is.", null, false, false)]),
            new RecipeCardBlock(rows.Recipe.Id.Value),
        ])));

        var readiness = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));

        Assert.True(readiness.Ready);
        Assert.Equal(
            [
                (PostReadinessCode.RecipeGroupEmpty, (RecipeJsonLdIssue?)null),
                (PostReadinessCode.RecipeSearchGap, RecipeJsonLdIssue.DescriptionMissing),
                (PostReadinessCode.FeaturedImageMissing, null),
            ],
            readiness.Items.Select(i => (i.Code, i.RecipeIssue)));
        var cards = readiness.Items.Where(i => i.Code != PostReadinessCode.FeaturedImageMissing).ToList();
        Assert.All(cards, i => Assert.Equal("body.doc.content[1]", i.Path));
        Assert.All(cards, i => Assert.Equal(rows.Recipe.Id.Value, i.RecipeId));

        // The recipe's image is the post's (PP6.1b): one item, at the post's own field, saying what the recipe loses.
        var image = readiness.Items[^1];
        Assert.Equal(("featuredImage", (Guid?)null), (image.Path, image.RecipeId));
        Assert.Equal(PostReadinessMessages.FeaturedImageMissingWithRecipe, image.Message);
    }

    [Fact]
    public async Task A_check_writes_nothing_and_answers_the_same_twice()
    {
        var world = await _harness.SeedAsync("prd-pure");
        var post = await PostAsync(world.A, p => p.MetaDescription = null);
        var before = await VersionAsync(world.A, post.Id);

        var first = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));
        var second = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));

        Assert.Equal(first.Items, second.Items);
        Assert.Equal((first.Version, first.Ready), (second.Version, second.Ready));
        Assert.Equal(before, await VersionAsync(world.A, post.Id));
        Assert.Equal(0, await RevisionsAsync(world.A, post.Id));
    }

    // Every item a stored post can hold, read from the row the facade finds - planted, because a save refuses a kept word -
    // so each field reaches the check as itself and nothing is passed in another's place.
    [Fact]
    public async Task Every_item_a_saved_post_holds_is_reported_at_its_place()
    {
        var world = await _harness.SeedAsync("prd-every");
        var photo = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(photo));
        var post = await PostAsync(world.A, p =>
        {
            p.Slug = ReservedPostSlugs.All.First();
            p.Title = "Title [[t]]";
            p.Excerpt = "Excerpt [[e]]";
            p.SeoTitle = "Search [[s]]";
            p.MetaDescription = "Description [[m]]";
            p.AuthorAccountId = null;

            // PP6.1b: the featured image is one the blog may not use, and both images' words hold a placeholder.
            p.SetImages(new PostImages(
                new PostImage(Guid.NewGuid(), "Featured [[f]]"),
                new PostImage(photo.Id.Value, "[[p]]")));
            p.SetBody(new BlockDocument(
            [
                new ParagraphBlock([new TextRun("Body [[b]]", null, false, false)]),
                new ImageBlock(new BlockImage(photo.Id.Value, string.Empty)),
                new ImageBlock(new BlockImage(Guid.NewGuid(), "Nobody's")),
            ]));
        });

        var readiness = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));

        Assert.False(readiness.Ready);
        Assert.Equal(
            [
                (PostReadinessCode.EmailNotVerified, (string?)null),
                (PostReadinessCode.SlugReserved, "slug"),
                (PostReadinessCode.PlaceholderLeft, "title"),
                (PostReadinessCode.PlaceholderLeft, "excerpt"),
                (PostReadinessCode.PlaceholderLeft, "featuredImage.alt"),
                (PostReadinessCode.PlaceholderLeft, "pinnableImage.alt"),
                (PostReadinessCode.PlaceholderLeft, "seoTitle"),
                (PostReadinessCode.PlaceholderLeft, "metaDescription"),
                (PostReadinessCode.PlaceholderLeft, "body.doc.content[0]"),
                (PostReadinessCode.PhotoUnavailable, "featuredImage.mediaId"),
                (PostReadinessCode.PhotoUnavailable, "body.doc.content[2].attrs.mediaId"),
                (PostReadinessCode.AuthorMissing, "authorId"),
                (PostReadinessCode.ImageAltMissing, "body.doc.content[1].attrs.alt"),
            ],
            readiness.Items.Select(i => (i.Code, i.Path)));
    }

    // SITE-010 before the trash: someone else's post in the trash is still no post to an Author, so a refusal never tells
    // them it is there.
    [Fact]
    public async Task Someone_elses_post_in_the_trash_is_still_no_post_to_an_author()
    {
        var world = await _harness.SeedAsync("prd-theirs-trash");
        var post = await PostAsync(world.A, p =>
        {
            p.AuthorAccountId = world.A.Editor;
            p.Status = PostStatus.Draft;
            p.FirstPublishedAt = null;
            p.DeletedAt = PostRows.Published;
        });

        Assert.Equal(PostErrors.PostNotFound, (await CheckAsync(world.A, world.A.Author, post.Id)).Error);
        Assert.Equal(PostErrors.PostDeleted, (await CheckAsync(world.A, world.A.Editor, post.Id)).Error);
    }

    // ACCT-001: an account the check cannot find has no confirmed address either, and a refusal readiness has no item for
    // fails loudly rather than being told as one.
    [Fact]
    public async Task An_account_the_check_cannot_find_is_blocked_and_any_other_refusal_throws()
    {
        var world = await _harness.SeedAsync("prd-refusals");
        var post = await PostAsync(world.A, p => { });
        _confirmed.Answer(world.A.Owner, AccountErrors.AccountNotFound);
        _confirmed.Answer(world.A.Editor, new Error(ErrorKind.Forbidden, "something-else", "Something else."));

        var blocked = Succeeded(await CheckAsync(world.A, world.A.Owner, post.Id));

        Assert.False(blocked.Ready);
        Assert.Equal([PostReadinessCode.EmailNotVerified, PostReadinessCode.FeaturedImageMissing], blocked.Items.Select(i => i.Code));
        await Assert.ThrowsAsync<InvalidOperationException>(() => CheckAsync(world.A, world.A.Editor, post.Id));
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<Post> PostAsync(SeededSite site, Action<Post> shape, string slug = "lemon-tart")
    {
        var post = PostRows.NewPost(slug: slug);
        post.AuthorAccountId = site.Owner;
        shape(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return post;
    }

    private async Task<Result<PostReadiness>> CheckAsync(SeededSite site, AccountId caller, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>()
            .CheckAsync(caller, site.Slug, post, CancellationToken.None);
    }

    private async Task<byte[]> VersionAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .Where(p => p.Id == post).Select(p => p.Version).SingleAsync();
    }

    private async Task<int> RevisionsAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .CountAsync(r => r.PostId == post);
    }

    /// <summary>
    /// The accounts whose address counts as confirmed, and any other answer an account is given on purpose; every other
    /// account is answered as unconfirmed.
    /// </summary>
    internal sealed class ConfirmedAccounts : IAccountPublishingEligibility
    {
        private readonly Dictionary<AccountId, Result> _answers = [];

        public void Add(AccountId account) => Answer(account, Result.Success);

        public void Answer(AccountId account, Result answer)
        {
            lock (_answers)
            {
                _answers[account] = answer;
            }
        }

        public Task<Result> CheckAsync(AccountId account, CancellationToken cancellationToken)
        {
            lock (_answers)
            {
                return Task.FromResult(_answers.TryGetValue(account, out var answer) ? answer : (Result)AccountErrors.EmailNotVerified);
            }
        }
    }
}
