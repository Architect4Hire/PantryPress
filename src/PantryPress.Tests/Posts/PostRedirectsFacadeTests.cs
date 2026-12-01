using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.15 (POST-007; Template A): a published post's move leaves a redirect behind, and a material republish moves its
// "Updated on" date, through the publish facade against the migrated database. The address that counts is the one readers
// were last shown - the latest published revision's - never the working copy's; a redirect leads to the post, so a post
// moved again and again leaves every old address leading to it; a post that comes back to an address loses its redirect
// from there; and all of it commits with the published revision or not at all. A derived address passes over one a
// redirect still leads from; one the blogger sends is theirs to take. The other site is PostRedirectsTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRedirectsFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly MovableClock _clock = new(Start);
    private readonly FailingSave _failingSave = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(_failingSave),
            domainServices: Services);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_first_publish_leaves_no_redirect_and_no_updated_on_date()
    {
        var world = await SeedAsync("prf-first");
        var post = await DraftAsync(world.A, "prf-first");

        var published = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.Null(published.Current.UpdatedOn);
        Assert.Empty(await RedirectsAsync(world.A));
    }

    // The working copy may move many times between publishes; readers saw one address, and only that one owes a redirect.
    [Fact]
    public async Task A_published_move_leaves_one_redirect_from_where_readers_last_saw_the_post()
    {
        var world = await SeedAsync("prf-move");
        var post = await DraftAsync(world.A, "prf-move-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-move-b");
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-move-c");
        Assert.Empty(await RedirectsAsync(world.A));
        _clock.Now = Start.AddDays(1);

        var moved = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.Equal("prf-move-c", moved.Current.Slug);
        var redirect = Assert.Single(await RedirectsAsync(world.A));
        Assert.Equal(("prf-move-a", post.Id, Start.AddDays(1), world.A.Id), (redirect.FromSlug, redirect.PostId, redirect.CreatedAt, redirect.SiteId));
    }

    // a, then b, then c: both old addresses lead to the post itself, so no redirect ever leads to another.
    [Fact]
    public async Task Every_address_a_post_left_leads_straight_to_it()
    {
        var world = await SeedAsync("prf-chain");
        var post = await DraftAsync(world.A, "prf-chain-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await MoveAndPublishAsync(world.A, post.Id, "prf-chain-b");
        await MoveAndPublishAsync(world.A, post.Id, "prf-chain-c");

        Assert.Equal(
            [("prf-chain-a", post.Id), ("prf-chain-b", post.Id)],
            (await RedirectsAsync(world.A)).Select(r => (r.FromSlug, r.PostId)));
    }

    // a, then b, then a again: the post answers at a itself, so its redirect from there goes, and one from b is made.
    [Fact]
    public async Task Coming_back_to_an_address_takes_its_redirect_away()
    {
        var world = await SeedAsync("prf-back");
        var post = await DraftAsync(world.A, "prf-back-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await MoveAndPublishAsync(world.A, post.Id, "prf-back-b");

        await MoveAndPublishAsync(world.A, post.Id, "prf-back-a");

        var redirect = Assert.Single(await RedirectsAsync(world.A));
        Assert.Equal(("prf-back-b", post.Id), (redirect.FromSlug, redirect.PostId));
    }

    // Taken down, moved, and published again: the address readers last saw is the one the redirect leads from.
    [Fact]
    public async Task A_post_taken_down_and_moved_leaves_a_redirect_when_it_comes_back()
    {
        var world = await SeedAsync("prf-down");
        var post = await DraftAsync(world.A, "prf-down-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        Succeeded(await UnpublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-down-b");
        Assert.Empty(await RedirectsAsync(world.A));

        Succeeded(await PublishAsync(world.A, post.Id));

        Assert.Equal("prf-down-a", Assert.Single(await RedirectsAsync(world.A)).FromSlug);
    }

    // A publish that changes nothing changes nothing: no second redirect, no new date.
    [Fact]
    public async Task Publishing_again_unchanged_adds_no_redirect_and_keeps_the_date()
    {
        var world = await SeedAsync("prf-again");
        var post = await DraftAsync(world.A, "prf-again-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p =>
        {
            p.Slug = "prf-again-b";
            p.Title = "Lemon tart, better";
        });
        _clock.Now = Start.AddDays(1);
        Succeeded(await PublishAsync(world.A, post.Id));
        _clock.Now = Start.AddDays(2);

        var again = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.False(again.Changed);
        Assert.Equal(Start.AddDays(1), again.Current.UpdatedOn);
        Assert.Single(await RedirectsAsync(world.A));
    }

    // A material republish sets "Updated on"; one that changes only what a reader does not read leaves it; the next
    // material one moves it on. The first published date never moves.
    [Fact]
    public async Task Updated_on_follows_material_republishes_only()
    {
        var world = await SeedAsync("prf-updated");
        var post = await DraftAsync(world.A, "prf-updated");
        Succeeded(await PublishAsync(world.A, post.Id));

        _clock.Now = Start.AddDays(1);
        await EditAsync(world.A, post.Id, p => p.SeoTitle = "The lemon tart to make");
        var minor = Succeeded(await PublishAsync(world.A, post.Id));
        Assert.True(minor.Changed);
        Assert.Null(minor.Current.UpdatedOn);

        _clock.Now = Start.AddDays(2);
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, better");
        var material = Succeeded(await PublishAsync(world.A, post.Id));
        Assert.Equal((Start.AddDays(2), Start), (material.Current.UpdatedOn, material.Current.FirstPublishedAt));

        _clock.Now = Start.AddDays(3);
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-updated-2");
        var moved = Succeeded(await PublishAsync(world.A, post.Id));
        Assert.Equal(Start.AddDays(2), moved.Current.UpdatedOn);

        _clock.Now = Start.AddDays(4);
        await EditAsync(world.A, post.Id, p => p.Excerpt = "Sharper than before.");
        var again = Succeeded(await PublishAsync(world.A, post.Id));
        Assert.Equal(Start.AddDays(4), again.Current.UpdatedOn);
        Assert.Equal(Start.AddDays(4), (await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    // A card's recipe changed since the last publish is re-frozen as a new revision: readers see a changed recipe, so it is
    // material; one re-frozen unchanged keeps its revision and is not.
    [Fact]
    public async Task A_cards_changed_recipe_is_a_material_change()
    {
        var world = await SeedAsync("prf-recipe");
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, "prf-recipe", p => p.SetBody(CardBody(recipe)));
        Succeeded(await PublishAsync(world.A, post.Id));

        _clock.Now = Start.AddDays(1);
        await EditAsync(world.A, post.Id, p => p.MetaDescription = "Still sharp.");
        Assert.Null(Succeeded(await PublishAsync(world.A, post.Id)).Current.UpdatedOn);

        _clock.Now = Start.AddDays(2);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Recipe>().Single(r => r.Id == recipe).Title = "Lemon tart filling, sharper");
        var changed = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.True(changed.Changed);
        Assert.Equal(Start.AddDays(2), changed.Current.UpdatedOn);
    }

    // A refused publish writes none of it: the stale version is the commonest refusal.
    [Fact]
    public async Task A_refused_publish_leaves_no_redirect_and_no_date()
    {
        var world = await SeedAsync("prf-refused");
        var post = await DraftAsync(world.A, "prf-refused-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p =>
        {
            p.Slug = "prf-refused-b";
            p.Title = "Moved";
        });
        var stale = await VersionAsync(world.A, post.Id);
        await EditAsync(world.A, post.Id, p => p.Title = "Moved again");

        Assert.Equal(PostErrors.PostChanged, (await PublishAsync(world.A, post.Id, stale)).Error);
        Assert.Empty(await RedirectsAsync(world.A));
        Assert.Null((await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    // Template D's rollback: a commit that fails takes the redirect, its removal, and the date with it.
    [Fact]
    public async Task A_publish_whose_commit_fails_leaves_the_redirects_and_the_date_as_they_were()
    {
        var world = await SeedAsync("prf-rollback");
        var post = await DraftAsync(world.A, "prf-rollback-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await MoveAndPublishAsync(world.A, post.Id, "prf-rollback-b");
        await EditAsync(world.A, post.Id, p =>
        {
            p.Slug = "prf-rollback-a";
            p.Title = "Back where it was";
        });
        var before = await RowAsync(world.A, post.Id);

        _failingSave.Fail = true;
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => PublishAsync(world.A, post.Id));
        }
        finally
        {
            _failingSave.Fail = false;
        }

        Assert.Equal("prf-rollback-a", Assert.Single(await RedirectsAsync(world.A)).FromSlug);
        Assert.Equal(before.UpdatedOn, (await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    // A commit that landed and lost its answer: the retry meets its own revision, and the redirect is made once.
    [Fact]
    public async Task A_retry_of_a_publish_that_landed_makes_the_redirect_once()
    {
        var world = await SeedAsync("prf-landed");
        var post = await DraftAsync(world.A, "prf-landed-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-landed-b");

        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure, domainServices: Services);
        await using var scope = retrying.In(world.A.Id);
        var moved = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
            world.A.Owner,
            world.A.Slug,
            new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
            default));

        Assert.True(fault.Attempts >= 2);
        Assert.True(moved.Changed);
        Assert.Equal("prf-landed-a", Assert.Single(await RedirectsAsync(world.A)).FromSlug);
    }

    // An address derived from a title passes over one a redirect still leads from, so a new post titled like an old one is
    // never put where the old one's readers are sent; the next free one is taken instead.
    [Fact]
    public async Task A_derived_address_passes_over_one_a_redirect_leads_from()
    {
        var world = await SeedAsync("prf-derive");
        var old = await DraftAsync(world.A, "prf-derive-tart");
        Succeeded(await PublishAsync(world.A, old.Id));
        await MoveAndPublishAsync(world.A, old.Id, "prf-derive-moved");

        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Prf derive tart", slug: null)));

        Assert.Equal("prf-derive-tart-2", made.Slug);
    }

    // An address the blogger sends is theirs: a redirect never refuses it. Once that post is live there, it is what readers
    // get (PP8.9 serves by that rule), and the old post's redirect is left as it was.
    [Fact]
    public async Task A_sent_address_may_take_one_a_redirect_leads_from()
    {
        var world = await SeedAsync("prf-send");
        var old = await DraftAsync(world.A, "prf-send-tart");
        Succeeded(await PublishAsync(world.A, old.Id));
        await MoveAndPublishAsync(world.A, old.Id, "prf-send-moved");

        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Another tart", slug: "prf-send-tart")));
        Succeeded(await PublishAsync(world.A, new PostId(made.Id)));

        Assert.Equal("prf-send-tart", made.Slug);
        var redirect = Assert.Single(await RedirectsAsync(world.A));
        Assert.Equal(("prf-send-tart", old.Id), (redirect.FromSlug, redirect.PostId));
    }

    // Refused under the lock, after the recipes were frozen: a card's recipe archived in between. The post had moved and
    // changed, so a redirect and a date were owed had it gone through; neither is left behind.
    [Fact]
    public async Task A_publish_refused_after_the_freeze_leaves_no_redirect_and_no_date()
    {
        var world = await SeedAsync("prf-late");
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, "prf-late-a", p => p.SetBody(CardBody(recipe)));
        Succeeded(await PublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p =>
        {
            p.Slug = "prf-late-b";
            p.Title = "Moved and changed";
        });
        await using var hooked = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            Services(services);
            services.AddScoped<IRecipeRevisionsFacade>(provider => new HookedRecipeRevisions(
                ActivatorUtilities.CreateInstance<Domain.Modules.Recipes.Facades.RecipeRevisionsFacade>(provider),
                () => _harness.ChangeAsync(world.A.Id, db => db.Set<Recipe>().Single(r => r.Id == recipe).ArchivedAt = Start)));
        });

        await using var scope = hooked.In(world.A.Id);
        var refused = await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
            world.A.Owner,
            world.A.Slug,
            new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
            default);

        Assert.Equal(PostErrors.PostNotReady, refused.Error);
        Assert.Empty(await RedirectsAsync(world.A));
        Assert.Null((await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    // Taken down and published again exactly as it was: readers are shown what they were shown, so no redirect, no date -
    // even though its working copy wandered to another address and back in between.
    [Fact]
    public async Task Taken_down_and_published_again_unchanged_keeps_the_date_and_adds_no_redirect()
    {
        var world = await SeedAsync("prf-down-same");
        var post = await DraftAsync(world.A, "prf-down-same");
        Succeeded(await PublishAsync(world.A, post.Id));
        _clock.Now = Start.AddDays(1);
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, better");
        Succeeded(await PublishAsync(world.A, post.Id));
        Succeeded(await UnpublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-down-same-elsewhere");
        await EditAsync(world.A, post.Id, p => p.Slug = "prf-down-same");
        _clock.Now = Start.AddDays(2);

        var back = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.True(back.Changed);
        Assert.Equal(Start.AddDays(1), back.Current.UpdatedOn);
        Assert.Empty(await RedirectsAsync(world.A));
    }

    // a, then b, taken down, back to a with new words, published: the redirect from a goes, one from b is made, and the
    // change is material.
    [Fact]
    public async Task Coming_back_to_an_address_after_a_take_down_takes_its_redirect_away()
    {
        var world = await SeedAsync("prf-down-back");
        var post = await DraftAsync(world.A, "prf-down-back-a");
        Succeeded(await PublishAsync(world.A, post.Id));
        await MoveAndPublishAsync(world.A, post.Id, "prf-down-back-b");
        Succeeded(await UnpublishAsync(world.A, post.Id));
        await EditAsync(world.A, post.Id, p =>
        {
            p.Slug = "prf-down-back-a";
            p.Title = "Back, and better";
        });
        _clock.Now = Start.AddDays(3);

        var back = Succeeded(await PublishAsync(world.A, post.Id));

        Assert.Equal(Start.AddDays(3), back.Current.UpdatedOn);
        Assert.Equal(["prf-down-back-b"], (await RedirectsAsync(world.A)).Select(r => r.FromSlug));
    }

    // Through the real save, which writes draft revisions at every address the working copy passes through: only the
    // address readers were shown owes a redirect, and no save moves "Updated on".
    [Fact]
    public async Task Saves_between_publishes_never_decide_the_redirect_or_move_the_date()
    {
        var world = await SeedAsync("prf-saves");
        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(slug: "prf-saves-a")));
        var post = new PostId(made.Id);
        Succeeded(await PublishAsync(world.A, post));
        _clock.Now = Start.AddDays(1);
        await SaveAsync(world.A, post, PostRows.Content(title: "Lemon tart, better", slug: "prf-saves-b"));
        _clock.Now = Start.AddDays(2);
        var saved = await SaveAsync(world.A, post, PostRows.Content(title: "Lemon tart, best", slug: "prf-saves-c"));
        Assert.Null(saved.UpdatedOn);
        Assert.Empty(await RedirectsAsync(world.A));

        var published = Succeeded(await PublishAsync(world.A, post));

        Assert.Equal(Start.AddDays(2), published.Current.UpdatedOn);
        Assert.Equal(["prf-saves-a"], (await RedirectsAsync(world.A)).Select(r => r.FromSlug));
    }

    // PP5.21: a redirect leading from the post's own address never keeps it out of it. The post was there first, and a
    // save that keeps the address its post already has is not asked about redirects either; a live post at an address
    // comes before a redirect from it (PP8.9).
    [Fact]
    public async Task A_put_back_goes_back_to_its_own_address_though_a_redirect_leads_from_it()
    {
        var world = await SeedAsync("prf-back-own");
        var mine = Succeeded(await CreateAsync(world.A, PostRows.Content(slug: "prf-back-own-a")));
        var post = new PostId(mine.Id);
        Assert.True((await DeleteAsync(world.A, post)).IsSuccess);

        // Another post takes the freed address, publishes there, then moves on - leaving its own redirect from it.
        var other = Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Another tart", slug: "prf-back-own-a")));
        Succeeded(await PublishAsync(world.A, new PostId(other.Id)));
        await MoveAndPublishAsync(world.A, new PostId(other.Id), "prf-back-own-b");
        Assert.Equal(["prf-back-own-a"], (await RedirectsAsync(world.A)).Select(r => r.FromSlug));

        var back = Succeeded(await RestoreAsync(world.A, post, new RestorePostRequest(null, true)));

        Assert.Equal("prf-back-own-a", back.Slug);
        Assert.Equal(["prf-back-own-a"], (await RedirectsAsync(world.A)).Select(r => r.FromSlug));
    }

    // PP5.21: a put-back that lands at a new address writes no redirect of its own. The address a 301 is owed from is the
    // one readers were last shown, so the post that was published before leaves it behind at its next publish - and the
    // post that never was leaves none at all.
    [Fact]
    public async Task A_put_back_at_a_new_address_leaves_its_redirect_to_the_next_publish()
    {
        var world = await SeedAsync("prf-back");
        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(slug: "prf-back-a")));
        var post = new PostId(made.Id);
        Succeeded(await PublishAsync(world.A, post));
        Succeeded(await UnpublishAsync(world.A, post));

        // In the trash, its address taken, and back at another: the put-back itself owes nothing.
        Assert.True((await DeleteAsync(world.A, post)).IsSuccess);
        Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Another tart", slug: "prf-back-a")));
        var back = Succeeded(await RestoreAsync(world.A, post, new RestorePostRequest(null, true)));
        Assert.Equal("prf-back-a-2", back.Slug);
        Assert.Empty(await RedirectsAsync(world.A));

        // The publish that follows leaves the redirect, from where readers last saw it.
        _clock.Now = Start.AddDays(1);
        Succeeded(await PublishAsync(world.A, post));

        var redirect = Assert.Single(await RedirectsAsync(world.A));
        Assert.Equal(("prf-back-a", post), (redirect.FromSlug, redirect.PostId));
    }

    [Fact]
    public async Task A_put_back_of_a_post_never_published_owes_no_redirect_at_all()
    {
        var world = await SeedAsync("prf-back-new");
        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(slug: "prf-back-new-a")));
        var post = new PostId(made.Id);

        Assert.True((await DeleteAsync(world.A, post)).IsSuccess);
        Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Another tart", slug: "prf-back-new-a")));
        var back = Succeeded(await RestoreAsync(world.A, post, new RestorePostRequest(null, true)));
        Assert.Equal("prf-back-new-a-2", back.Slug);

        // Its first publish has nowhere it was before, so it leaves nothing behind either.
        Succeeded(await PublishAsync(world.A, post));

        Assert.Empty(await RedirectsAsync(world.A));
    }

    // The editor's list carries the date too, from the row.
    [Fact]
    public async Task The_list_reads_the_updated_on_date()
    {
        var world = await SeedAsync("prf-list");
        var post = await DraftAsync(world.A, "prf-list");
        Succeeded(await PublishAsync(world.A, post.Id));
        _clock.Now = Start.AddDays(1);
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, better");
        Succeeded(await PublishAsync(world.A, post.Id));

        await using var scope = _harness.In(world.A.Id);
        var page = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostsFacade>().ListAsync(
            world.A.Owner,
            world.A.Slug,
            new ListPostsQuery(null, null, null, null, null, null),
            default));

        Assert.Equal(Start.AddDays(1), Assert.Single(page.Items, i => i.Id == post.Id.Value).UpdatedOn);
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        return world;
    }

    private void Services(IServiceCollection services)
    {
        services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
        services.AddSingleton<IClock>(_clock);
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private static BlockDocument CardBody(RecipeId recipe) =>
        new([new ParagraphBlock([new TextRun("Here it is.", null, false, false)]), new RecipeCardBlock(recipe.Value)]);

    private async Task<Post> DraftAsync(SeededSite site, string slug, Action<Post>? shape = null)
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    private async Task<RecipeId> RecipeAsync(SeededSite site)
    {
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(site.Id, db => rows = RecipeRows.Add(db));
        return rows.Recipe.Id;
    }

    private async Task MoveAndPublishAsync(SeededSite site, PostId post, string slug)
    {
        await EditAsync(site, post, p => p.Slug = slug);
        Succeeded(await PublishAsync(site, post));
    }

    private async Task<Result<PostPublished>> PublishAsync(SeededSite site, PostId post, byte[]? version = null)
    {
        var sent = version ?? await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostUnpublished>> UnpublishAsync(SeededSite site, PostId post)
    {
        var sent = await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .UnpublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostDetail>> CreateAsync(SeededSite site, PostContent content)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().CreateAsync(site.Owner, site.Slug, content, default);
    }

    private async Task<PostDetail> SaveAsync(SeededSite site, PostId post, PostContent content)
    {
        var version = PostVersion.Write(await VersionAsync(site, post));
        await using var scope = _harness.In(site.Id);
        return Succeeded(await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
            .UpdateAsync(site.Owner, site.Slug, post, new UpdatePostRequest(version, content), default));
    }

    private async Task EditAsync(SeededSite site, PostId post, Action<Post> edit) =>
        await _harness.ChangeAsync(site.Id, db => edit(db.Set<Post>().Single(p => p.Id == post)));

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<byte[]> VersionAsync(SeededSite site, PostId post) => (await RowAsync(site, post)).Version;

    private async Task<Result> DeleteAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().DeleteAsync(site.Owner, site.Slug, post, default);
    }

    private async Task<Result<PostDetail>> RestoreAsync(SeededSite site, PostId post, RestorePostRequest? request)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
            .RestoreAsync(site.Owner, site.Slug, post, request, default);
    }

    private async Task<List<PostRedirect>> RedirectsAsync(SeededSite site)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRedirect>()
            .AsNoTracking().OrderBy(r => r.FromSlug).ToListAsync();
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }

    /// <summary>The recipe freeze, with something done just before it: a change made between the first look and the lock.</summary>
    private sealed class HookedRecipeRevisions(IRecipeRevisionsFacade inner, Func<Task> before) : IRecipeRevisionsFacade
    {
        public Task<Result<RecipeRevisionCreated>> CreateRevisionAsync(CreateRecipeRevisionRequest request, CancellationToken cancellationToken) =>
            inner.CreateRevisionAsync(request, cancellationToken);

        public async Task<IReadOnlyList<RecipePublishedForPost>> PublishForPostAsync(
            IReadOnlyList<RecipeId> recipes,
            CancellationToken cancellationToken)
        {
            await before();
            return await inner.PublishForPostAsync(recipes, cancellationToken);
        }
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public volatile bool Fail;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            Fail ? throw new DbUpdateException("The save failed (test).") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
