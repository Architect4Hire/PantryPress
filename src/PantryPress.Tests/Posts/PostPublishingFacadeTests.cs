using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Recipes.Facades;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.14 (POST-005, PP-D04, ACCT-001; Template D): publishing, taking down, and publishing again, through the facade against
// the migrated database. A publish writes one published revision, moves the post to publishing (never live: the page build
// confirms that, PP7.12), sets its first published date once, and stages one build message, all in one commit; a publish
// that would change nothing changes nothing; a stale version, the trash, an unconfirmed address, and anything blocking are
// refused with nothing written; the cards' recipes are frozen as published revisions and pinned; and a commit that lands or
// fails never publishes twice or half. The account check is a stand-in, as in PostReadinessFacadeTests; the routes and the
// other site are PostPublishingApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostPublishingFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly MovableClock _clock = new(Start);
    private readonly FailingSave _failingSave = new();
    private TwoSiteHarness _harness = null!;

    // The site the test's messages are read from: each test works on its own world's site A.
    private Guid _site;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(_failingSave),
            domainServices: Services);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Publishing_a_draft_freezes_it_and_owes_a_build_but_never_makes_it_live()
    {
        var world = await _harness.SeedAsync("ppf-first");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);

        var published = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        Assert.True(published.Changed);
        Assert.Equal(PostStatus.Publishing, published.Current.Status);
        Assert.Equal(Start, published.Current.FirstPublishedAt);
        Assert.Null(published.Current.ScheduledAt);
        Assert.Equal(PostStatus.Publishing, (await RowAsync(world.A, post.Id)).Status);
        Assert.NotEqual(PostVersion.Write(post.Version), published.Current.Version);

        var revision = Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Equal(
            (published.Revision, published.Number, PostRevisionKind.Published, PostSnapshotJson.PublishedVersion),
            (revision.Id.Value, revision.Number, revision.Kind, revision.SnapshotVersion));
        Assert.Equal(published.At, revision.CreatedAt);

        var message = Assert.Single(await MessagesAsync(post.Id));
        Assert.Equal((PostPublishedMessage.OutboxType, world.A.Id.Value), (message.Type, message.SiteId));
        Assert.Contains(published.Revision.ToString("D"), message.Payload, StringComparison.OrdinalIgnoreCase);
    }

    // Template D's no-op: a post already publishing or live with exactly these words writes nothing, whatever version it sent.
    [Theory]
    [InlineData(PostStatus.Publishing)]
    [InlineData(PostStatus.Published)]
    public async Task Publishing_again_with_nothing_changed_changes_nothing(PostStatus status)
    {
        var world = await _harness.SeedAsync("ppf-again-" + (int)status);
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p => p.Status = status);
        var before = await RowAsync(world.A, post.Id);

        var again = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id, version: post.Version));

        Assert.False(again.Changed);
        Assert.Equal((first.Revision, first.Number), (again.Revision, again.Number));
        Assert.Equal(status, again.Current.Status);
        Assert.Equal(before.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Single(await MessagesAsync(post.Id));
    }

    // A live post's update is frozen and owes a build, and the post stays live: its readers see the version before.
    [Fact]
    public async Task Publishing_an_update_to_a_live_post_keeps_it_live()
    {
        var world = await _harness.SeedAsync("ppf-update");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p =>
        {
            p.Status = PostStatus.Published;
            p.Title = "Lemon tart, again";
        });
        _clock.Now = Start.AddDays(1);

        var update = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        Assert.True(update.Changed);
        Assert.Equal(PostStatus.Published, update.Current.Status);
        Assert.Equal(Start, update.Current.FirstPublishedAt);
        Assert.Equal(first.Number + 1, update.Number);
        Assert.Equal(2, (await RevisionsAsync(world.A, post.Id)).Count);
        Assert.Equal(2, (await MessagesAsync(post.Id)).Count);
        Assert.Equal("Lemon tart, again", Published(await RevisionsAsync(world.A, post.Id), update.Revision).Words.Title);
    }

    [Fact]
    public async Task Taking_down_and_publishing_again_keeps_the_first_date_and_reuses_an_unchanged_revision()
    {
        var world = await _harness.SeedAsync("ppf-down");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        _clock.Now = Start.AddDays(2);

        var down = Succeeded(await UnpublishAsync(world.A, world.A.Owner, post.Id));
        var downAgain = Succeeded(await UnpublishAsync(world.A, world.A.Owner, post.Id, version: post.Version));
        var back = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        Assert.True(down.Changed);
        Assert.Equal(PostStatus.Unpublished, down.Current.Status);
        Assert.Equal(Start, down.Current.FirstPublishedAt);
        Assert.False(downAgain.Changed);
        Assert.True(back.Changed);
        Assert.Equal(PostStatus.Publishing, back.Current.Status);
        Assert.Equal(Start, back.Current.FirstPublishedAt);
        Assert.Equal(first.Revision, back.Revision);
        Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Equal(
            [PostPublishedMessage.OutboxType, PostUnpublishedMessage.OutboxType, PostPublishedMessage.OutboxType],
            (await MessagesAsync(post.Id)).Select(m => m.Type));
    }

    [Fact]
    public async Task A_draft_cannot_be_taken_down()
    {
        var world = await _harness.SeedAsync("ppf-not-live");
        var post = await DraftAsync(world.A);

        Assert.Equal(PostErrors.PostNotPublished, (await UnpublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Empty(await MessagesAsync(post.Id));
    }

    // Template D's conflict: a post changed since it was read is refused on both calls, and nothing is written.
    [Fact]
    public async Task A_stale_version_is_refused_and_nothing_is_written()
    {
        var world = await _harness.SeedAsync("ppf-stale");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var stale = post.Version;
        await EditAsync(world.A, post.Id, p => p.Title = "Changed meanwhile");
        var before = await RowAsync(world.A, post.Id);

        Assert.Equal(PostErrors.PostChanged, (await PublishAsync(world.A, world.A.Owner, post.Id, stale)).Error);
        Assert.Equal(before.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id));

        Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p => p.Title = "Changed again");
        var live = await RowAsync(world.A, post.Id);
        Assert.Equal(PostErrors.PostChanged, (await UnpublishAsync(world.A, world.A.Owner, post.Id, stale)).Error);
        Assert.Equal(live.Version, (await RowAsync(world.A, post.Id)).Version);
    }

    [Fact]
    public async Task A_post_in_the_trash_is_put_back_first()
    {
        var world = await _harness.SeedAsync("ppf-trash");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A, p => p.DeletedAt = Start);

        Assert.Equal(PostErrors.PostDeleted, (await PublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Equal(PostErrors.PostDeleted, (await UnpublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
    }

    // ACCT-001: an unconfirmed caller publishes nothing - and no recipe is frozen for them either.
    [Fact]
    public async Task An_unconfirmed_address_publishes_nothing()
    {
        var world = await _harness.SeedAsync("ppf-email");
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));

        Assert.Equal(AccountErrors.EmailNotVerified, (await PublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await RecipeRevisionsAsync(world.A, recipe));
        Assert.Empty(await MessagesAsync(post.Id));
    }

    // POST-006: anything blocking refuses the publish, before a recipe is frozen.
    [Fact]
    public async Task A_post_with_something_blocking_publishes_nothing()
    {
        var world = await _harness.SeedAsync("ppf-blocked");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p =>
        {
            p.Title = "Lemon tart by [[your name]]";
            p.SetBody(CardBody(recipe));
        });

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, post.Id)).Status);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await RecipeRevisionsAsync(world.A, recipe));
    }

    // RCP-009 (owner default): a card naming an archived recipe blocks the publish.
    [Fact]
    public async Task A_card_naming_an_archived_recipe_blocks_the_publish()
    {
        var world = await _harness.SeedAsync("ppf-archived");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A, archived: true);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(world.A, world.A.Owner, post.Id)).Error);
        Assert.Empty(await RecipeRevisionsAsync(world.A, recipe));
    }

    // The cards' recipes are frozen as published revisions and pinned in the post's, with the filing and the photos; a
    // second publish of an unchanged recipe reuses its revision.
    [Fact]
    public async Task The_cards_recipes_are_frozen_and_pinned_with_the_filing_and_photos()
    {
        var world = await _harness.SeedAsync("ppf-recipes");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var asset = MediaAssetRows.NewReady(world.A.Id);
        var photo = asset.Id.Value;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(asset));
        var category = new PostTerm { Id = new PostTermId(Guid.NewGuid()), Kind = PostTermKind.Category, Name = "Pies", Slug = "pies", CreatedAt = Start, UpdatedAt = Start };
        var tag = new PostTerm { Id = new PostTermId(Guid.NewGuid()), Kind = PostTermKind.Tag, Name = "Summer", Slug = "summer", CreatedAt = Start, UpdatedAt = Start };
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(category, tag));
        var post = await DraftAsync(world.A, p => p.SetBody(new BlockDocument(
        [
            new RecipeCardBlock(recipe.Value),
            new ImageBlock(new BlockImage(photo, "A slice of lemon tart")),
        ])));
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(
            new PostTermLink { PostId = post.Id, PostTermId = category.Id, Position = 0 },
            new PostTermLink { PostId = post.Id, PostTermId = tag.Id, Position = 0 }));

        var first = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p => p.Title = "Lemon tart, again");
        var second = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        var frozen = Assert.Single(await RecipeRevisionsAsync(world.A, recipe));
        Assert.Equal(RecipeRevisionKind.Published, frozen.Kind);
        foreach (var publish in new[] { first, second })
        {
            var snapshot = Published(await RevisionsAsync(world.A, post.Id), publish.Revision);
            Assert.Equal([new PublishedRecipe(recipe.Value, frozen.Id.Value)], snapshot.Recipes);
            Assert.Equal([photo], snapshot.Media);
            Assert.Equal([new PostTermRef(category.Id.Value, "Pies", "pies")], snapshot.Categories);
            Assert.Equal([new PostTermRef(tag.Id.Value, "Summer", "summer")], snapshot.Tags);
        }
    }

    // RCP-009's backstop: a card naming a recipe the blog does not have - planted, since every save checks - is refused at
    // the card's own place, and nothing is published.
    [Fact]
    public async Task A_card_naming_a_recipe_the_blog_does_not_have_is_refused_at_the_card()
    {
        var world = await _harness.SeedAsync("ppf-unknown");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A, p => p.SetBody(new BlockDocument(
        [
            new ParagraphBlock([new TextRun("Here.", null, false, false)]),
            new RecipeCardBlock(Guid.NewGuid()),
        ])));

        var refused = await PublishAsync(world.A, world.A.Owner, post.Id);

        Assert.Equal("validation-failed", refused.Error!.Code);
        Assert.Equal(["body.doc.content[1].attrs.recipeId"], refused.Error.Fields.Keys);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
    }

    // SITE-010: an Author publishes their own posts; anyone else's is a post that is not here, on both calls.
    [Fact]
    public async Task An_author_publishes_their_own_post_and_no_one_elses()
    {
        var world = await _harness.SeedAsync("ppf-author");
        _confirmed.Add(world.A.Author);
        var own = await DraftAsync(world.A, p => p.AuthorAccountId = world.A.Author, slug: "own");
        var theirs = await DraftAsync(world.A, p => p.AuthorAccountId = world.A.Editor, slug: "theirs");

        Assert.Equal(PostStatus.Publishing, Succeeded(await PublishAsync(world.A, world.A.Author, own.Id)).Current.Status);
        Assert.Equal(PostErrors.PostNotFound, (await PublishAsync(world.A, world.A.Author, theirs.Id)).Error);
        Assert.Equal(PostErrors.PostNotFound, (await UnpublishAsync(world.A, world.A.Author, theirs.Id)).Error);
        Assert.Equal(SiteErrors.SiteNotFound, (await PublishAsync(world.A, world.Stranger, own.Id)).Error);
        Assert.Empty(await RevisionsAsync(world.A, theirs.Id));
    }

    // Decision 4: a post taken down may be put in the trash; one published or on its way may not.
    [Fact]
    public async Task A_post_taken_down_may_be_deleted_and_one_on_its_way_may_not()
    {
        var world = await _harness.SeedAsync("ppf-delete");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        await using (var scope = _harness.In(world.A.Id))
        {
            var posts = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
            Assert.Equal(PostErrors.PostNotDraft, (await posts.DeleteAsync(world.A.Owner, world.A.Slug, post.Id, default)).Error);
        }

        Succeeded(await UnpublishAsync(world.A, world.A.Owner, post.Id));
        await using (var scope = _harness.In(world.A.Id))
        {
            var posts = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
            Assert.True((await posts.DeleteAsync(world.A.Owner, world.A.Slug, post.Id, default)).IsSuccess);
        }

        Assert.NotNull((await RowAsync(world.A, post.Id)).DeletedAt);
    }

    // Template D's rollback: a commit that fails leaves the post, its history, and the outbox exactly as they were.
    [Fact]
    public async Task A_publish_whose_commit_fails_leaves_nothing()
    {
        var world = await _harness.SeedAsync("ppf-rollback");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var before = await RowAsync(world.A, post.Id);

        _failingSave.Fail = true;
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => PublishAsync(world.A, world.A.Owner, post.Id));
        }
        finally
        {
            _failingSave.Fail = false;
        }

        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(PostStatus.Draft, after.Status);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id));
    }

    // A commit that landed and lost its answer: the retry meets its own revision and stages no second message.
    [Fact]
    public async Task A_retry_of_a_publish_that_landed_publishes_once()
    {
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure, domainServices: Services);
        var world = await _harness.SeedAsync("ppf-landed");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var version = post.Version;

        await using var scope = retrying.In(world.A.Id);
        var published = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
            world.A.Owner,
            world.A.Slug,
            new PostPublishingRequest(post.Id, PostVersion.Write(version)),
            default));

        Assert.True(fault.Attempts >= 2);
        Assert.True(published.Changed);
        Assert.Equal(PostStatus.Publishing, published.Current.Status);
        Assert.Single(await RevisionsAsync(world.A, post.Id));
        Assert.Single(await MessagesAsync(post.Id));
    }

    // A stale version with a card is refused before the recipe is frozen: the commonest conflict freezes nothing.
    [Fact]
    public async Task A_stale_version_freezes_no_recipe()
    {
        var world = await _harness.SeedAsync("ppf-stale-card");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));
        await EditAsync(world.A, post.Id, p => p.Title = "Changed meanwhile");

        Assert.Equal(PostErrors.PostChanged, (await PublishAsync(world.A, world.A.Owner, post.Id, post.Version)).Error);
        Assert.Empty(await RecipeRevisionsAsync(world.A, recipe));
    }

    // The check runs again under the lock over exactly what was frozen: a recipe archived after the first look is never
    // published. The revision frozen for it is left behind, pinned by no post.
    [Fact]
    public async Task A_recipe_archived_between_the_first_look_and_the_lock_is_never_published()
    {
        var world = await _harness.SeedAsync("ppf-late-archive");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));
        await using var hooked = await HookedAsync(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Set<Recipe>().Single(r => r.Id == recipe).ArchivedAt = Start));

        var refused = await PublishWithAsync(hooked, world.A, post);

        Assert.Equal(PostErrors.PostNotReady, refused.Error);
        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(post.Version, after.Version);
        Assert.Equal(PostStatus.Draft, after.Status);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id));
        Assert.Single(await RecipeRevisionsAsync(world.A, recipe));
    }

    // Template D's conflict in the window between the freeze and the lock: a save that lands there is post-changed.
    [Fact]
    public async Task A_save_landing_while_the_recipes_are_frozen_is_post_changed()
    {
        var world = await _harness.SeedAsync("ppf-late-save");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));
        await using var hooked = await HookedAsync(() => EditAsync(world.A, post.Id, p => p.Title = "Saved meanwhile"));

        Assert.Equal(PostErrors.PostChanged, (await PublishWithAsync(hooked, world.A, post)).Error);
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id));
    }

    // A commit that landed and lost its answer, for the two moves that write no revision of their own: the retry says the
    // post was moved, and stages no second message.
    [Fact]
    public async Task A_retry_of_a_take_down_or_an_unchanged_republish_that_landed_says_it_moved_the_post()
    {
        var world = await _harness.SeedAsync("ppf-landed-down");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        // Each with a fault of its own, since a fault loses only the first commit it sees.
        var downFault = new LandedCommitFault();
        await using (var retrying = await TwoSiteHarness.CreateAsync(database, configure: downFault.Configure, domainServices: Services))
        await using (var scope = retrying.In(world.A.Id))
        {
            var down = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().UnpublishAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
                default));
            Assert.True(down.Changed);
            Assert.Equal(PostStatus.Unpublished, down.Current.Status);
        }

        var backFault = new LandedCommitFault();
        await using (var retrying = await TwoSiteHarness.CreateAsync(database, configure: backFault.Configure, domainServices: Services))
        await using (var scope = retrying.In(world.A.Id))
        {
            var back = Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post.Id, PostVersion.Write(await VersionAsync(world.A, post.Id))),
                default));
            Assert.True(back.Changed);
            Assert.Equal(PostStatus.Publishing, back.Current.Status);
        }

        Assert.Equal((2, 2), (downFault.Attempts, backFault.Attempts));
        Assert.Single(await RevisionsAsync(world.A, post.Id));

        // One message per move, no more: the clock stands still here, so they are counted rather than ordered.
        Assert.Equal(
            [PostPublishedMessage.OutboxType, PostPublishedMessage.OutboxType, PostUnpublishedMessage.OutboxType],
            (await MessagesAsync(post.Id)).Select(m => m.Type).Order(StringComparer.Ordinal));
    }

    // The post's own commit fails after Recipes' landed: the recipe's published revision stays, pinned by nothing, and the
    // next publish of the unchanged recipe reuses it rather than adding another.
    [Fact]
    public async Task A_publish_failing_after_its_recipes_froze_leaves_only_a_revision_the_next_one_reuses()
    {
        var world = await _harness.SeedAsync("ppf-half");
        _confirmed.Add(world.A.Owner);
        var recipe = await RecipeAsync(world.A);
        var post = await DraftAsync(world.A, p => p.SetBody(CardBody(recipe)));

        _failingSave.OnlyThePosts = true;
        _failingSave.Fail = true;
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => PublishAsync(world.A, world.A.Owner, post.Id));
        }
        finally
        {
            _failingSave.Fail = false;
            _failingSave.OnlyThePosts = false;
        }

        var left = Assert.Single(await RecipeRevisionsAsync(world.A, recipe));
        Assert.Empty(await RevisionsAsync(world.A, post.Id));
        Assert.Empty(await MessagesAsync(post.Id));

        var published = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        Assert.Equal(left.Id, Assert.Single(await RecipeRevisionsAsync(world.A, recipe)).Id);
        Assert.Equal(
            [new PublishedRecipe(recipe.Value, left.Id.Value)],
            Published(await RevisionsAsync(world.A, post.Id), published.Revision).Recipes);
    }

    // History over a real published revision (format 2): it is listed, compared by its words, and put back as a draft -
    // its words alone, the filing left as it stands.
    [Fact]
    public async Task A_published_revision_is_compared_and_restored_by_its_words()
    {
        var world = await _harness.SeedAsync("ppf-history");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var published = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));
        await EditAsync(world.A, post.Id, p => p.Title = "Rewritten");

        await using var scope = _harness.In(world.A.Id);
        var history = scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>();
        var listed = Succeeded(await history.ListAsync(world.A.Owner, world.A.Slug, new ListPostRevisionsRequest(post.Id), default));
        var compared = Succeeded(await history.CompareAsync(
            world.A.Owner,
            world.A.Slug,
            new ComparePostRevisionsRequest(post.Id, new PostRevisionId(published.Revision), null),
            default));
        var restored = Succeeded(await history.RestoreAsync(
            world.A.Owner,
            world.A.Slug,
            new RestorePostRevisionRequest(post.Id, new PostRevisionId(published.Revision), PostVersion.Write(await VersionAsync(world.A, post.Id))),
            default));

        Assert.Contains(listed.Items, i => i.Id == published.Revision && i.Kind == PostRevisionKind.Published);
        Assert.Contains(compared.Fields, f => f is { Field: PostField.Title, Changed: true, From: "Lemon tart", To: "Rewritten" });
        Assert.True(restored.Changed);
        Assert.Equal("Lemon tart", restored.Current.Title);
        var draft = (await RevisionsAsync(world.A, post.Id)).Single(r => r.Id.Value == restored.Revision);
        Assert.Equal((PostRevisionKind.Draft, PostSnapshotJson.CurrentVersion), (draft.Kind, draft.SnapshotVersion));
    }

    // "Never deletes published revisions": a published row is refused by the table's own trigger, changed or removed.
    [Fact]
    public async Task A_published_revision_is_never_changed_or_removed()
    {
        var world = await _harness.SeedAsync("ppf-immutable");
        _confirmed.Add(world.A.Owner);
        var post = await DraftAsync(world.A);
        var published = Succeeded(await PublishAsync(world.A, world.A.Owner, post.Id));

        await using var scope = _harness.In(world.A.Id);
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE [PostRevisions] SET [Number] = [Number] + 100 WHERE [Id] = {published.Revision}"));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [PostRevisions] WHERE [Id] = {published.Revision}"));
        Assert.Single(await RevisionsAsync(world.A, post.Id));
    }

    private async Task<TwoSiteHarness> HookedAsync(Func<Task> before) =>
        await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            Services(services);
            services.AddScoped<IRecipeRevisionsFacade>(provider =>
                new HookedRecipeRevisions(ActivatorUtilities.CreateInstance<RecipeRevisionsFacade>(provider), before));
        });

    private static async Task<Result<PostPublished>> PublishWithAsync(TwoSiteHarness harness, SeededSite site, Post post)
    {
        await using var scope = harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post.Id, PostVersion.Write(post.Version)), default);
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

    private static PublishedPostSnapshot Published(IReadOnlyList<PostRevision> revisions, Guid id)
    {
        var revision = revisions.Single(r => r.Id.Value == id);
        return PostSnapshotJson.ReadPublished(revision.SnapshotVersion, revision.Snapshot);
    }

    private static BlockDocument CardBody(RecipeId recipe) =>
        new([new ParagraphBlock([new TextRun("Here it is.", null, false, false)]), new RecipeCardBlock(recipe.Value)]);

    private async Task<Post> DraftAsync(SeededSite site, Action<Post>? shape = null, string slug = "lemon-tart")
    {
        _site = site.Id.Value;
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    private async Task<RecipeId> RecipeAsync(SeededSite site, bool archived = false)
    {
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(site.Id, db =>
        {
            rows = RecipeRows.Add(db);
            rows.Recipe.ArchivedAt = archived ? Start : null;
        });
        return rows.Recipe.Id;
    }

    private async Task<Result<PostPublished>> PublishAsync(SeededSite site, AccountId caller, PostId post, byte[]? version = null)
    {
        var sent = version ?? await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
    }

    private async Task<Result<PostUnpublished>> UnpublishAsync(SeededSite site, AccountId caller, PostId post, byte[]? version = null)
    {
        var sent = version ?? await VersionAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .UnpublishAsync(caller, site.Slug, new PostPublishingRequest(post, PostVersion.Write(sent)), default);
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

    private async Task<List<PostRevision>> RevisionsAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == post).OrderBy(r => r.Number).ToListAsync();
    }

    private async Task<List<RecipeRevision>> RecipeRevisionsAsync(SeededSite site, RecipeId recipe)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<RecipeRevision>()
            .AsNoTracking().Where(r => r.RecipeId == recipe).ToListAsync();
    }

    // The outbox rows any test staged about this post, oldest first. The table is an operator table with no site filter
    // (tenancy.md, "Written exceptions"), so each row's site is read from its own column.
    private async Task<List<OutboxMessage>> MessagesAsync(PostId post)
    {
        await using var scope = _harness.Scope();
        var id = post.Value.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type.StartsWith("posts.") && m.SiteId == _site)
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Type == PostUnpublishedMessage.OutboxType ? 0 : 1)];
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public volatile bool Fail;

        // Only a save that writes a post revision: the post's own commit, after Recipes' has landed.
        public volatile bool OnlyThePosts;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            Fail && (!OnlyThePosts || eventData.Context!.ChangeTracker.Entries<PostRevision>().Any(e => e.State == EntityState.Added))
                ? throw new DbUpdateException("The save failed (test).")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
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
}
