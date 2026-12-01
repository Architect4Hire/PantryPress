using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.6 (POST-003, POST-004, SITE-010; Template B): a site's posts through the facade, against the migrated database. An
// address a blogger chose is never moved and a derived one finds a free place; an Author reaches only their own posts; a
// save writes the working copy, the words it is filed under, and its history in one transaction; a stale read is refused
// rather than saved over; and deleting a post frees its address without losing a word of it. The two-site cases are
// PostsTwoSiteTests' and PostsApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostsFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: s => s.AddSingleton<IClock>(_clock));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_new_post_is_a_draft_with_the_words_it_was_made_with()
    {
        var world = await _harness.SeedAsync("pf-new");
        var category = await WordAsync(world.A, PostTermKind.Category, "Desserts");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");

        var made = Succeeded(await CreateAsync(
            world,
            world.A.Editor,
            PostRows.Content(canonicalUrl: "https://example.com/lemon-tart/", categoryIds: [category], tagIds: [tag])));

        Assert.Equal(
            ("Lemon tart", "lemon-tart", "Sharp and silky.", PostStatus.Draft, Start, Start),
            (made.Title, made.Slug, made.Excerpt, made.Status, made.CreatedAt, made.UpdatedAt));
        Assert.Equal("https://example.com/lemon-tart/", made.CanonicalUrl);
        Assert.Null(made.ScheduledAt);
        Assert.Null(made.FirstPublishedAt);
        Assert.Null(made.DeletedAt);
        Assert.NotEmpty(made.Version);
        Assert.Equal([("Desserts", "desserts")], made.Categories.Select(c => (c.Name, c.Slug)));
        Assert.Equal([("Citrus", "citrus")], made.Tags.Select(t => (t.Name, t.Slug)));

        // The row holds the canonical body, and the version answered is the one the row holds.
        var row = await RowAsync(world.A.Id, new PostId(made.Id));
        Assert.Equal(made.Version, PostVersion.Write(row.Version));
        Assert.Equal(PostStatus.Draft, row.Status);
        Assert.Contains("Zest first, then juice.", row.Body, StringComparison.Ordinal);

        // And its history starts with those words (POST-003).
        Assert.Equal(PostRevisionSaveOutcome.Created, made.Revision!.Outcome);
        Assert.Equal(1, made.Revision.Number);
        var revision = Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
        Assert.Equal((PostRevisionKind.Draft, 1, Start), (revision.Kind, revision.Number, revision.CreatedAt));
    }

    // The byline is who the post belongs to, so an Author's new post is their own without them saying so.
    [Fact]
    public async Task An_authors_new_post_is_their_own()
    {
        var world = await _harness.SeedAsync("pf-mine");

        var made = Succeeded(await CreateAsync(world, world.A.Author, PostRows.Content()));

        Assert.Equal(world.A.Author.Value, made.AuthorId);
    }

    [Fact]
    public async Task An_editor_gives_a_post_to_any_member_and_an_author_to_nobody()
    {
        var world = await _harness.SeedAsync("pf-byline");

        var given = Succeeded(await CreateAsync(
            world,
            world.A.Editor,
            PostRows.Content(authorId: world.A.Author.Value)));
        Assert.Equal(world.A.Author.Value, given.AuthorId);

        // A post somebody writes is theirs unless a byline was sent, whatever their role; clearing it is a save of its own.
        var own = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: "own-byline")));
        Assert.Equal(world.A.Owner.Value, own.AuthorId);

        var cleared = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(own.Id),
            new UpdatePostRequest(own.Version, PostRows.Content(slug: "own-byline"))));
        Assert.Null(cleared.AuthorId);

        var refused = await CreateAsync(
            world,
            world.A.Author,
            PostRows.Content(slug: "not-yours", authorId: world.A.Editor.Value));
        AssertField(refused, "authorId", PostMessages.AuthorNotYours);
    }

    // Unknown, suspended, and another site's member are one answer, so an id tells a caller nothing about whose it is.
    [Theory]
    [InlineData("stranger")]
    [InlineData("suspended")]
    [InlineData("other-site")]
    public async Task A_byline_naming_someone_who_does_not_write_here_is_refused(string who)
    {
        var world = await _harness.SeedAsync("pf-member");
        var author = who switch
        {
            "stranger" => world.Stranger,
            "suspended" => world.A.Suspended,
            _ => world.B.Author,
        };

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(authorId: author.Value));

        AssertField(refused, "authorId", PostMessages.UnknownAuthor);
        Assert.Empty(await RowsAsync(world.A.Id));
    }

    [Fact]
    public async Task A_title_becomes_the_address_when_none_was_sent()
    {
        var world = await _harness.SeedAsync("pf-derive");

        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Crème brûlée", slug: null)));

        Assert.Equal("creme-brulee", made.Slug);
    }

    // A derived address is one nobody chose, so a second post of the same title finds the next free one rather than
    // failing: "New post" has to work twice.
    [Fact]
    public async Task A_derived_address_counts_up_past_the_posts_that_hold_it()
    {
        var world = await _harness.SeedAsync("pf-derive-2");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: null)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: null)));

        var third = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: null)));

        Assert.Equal(["lemon-tart", "lemon-tart-2", "lemon-tart-3"], (await RowsAsync(world.A.Id)).Select(p => p.Slug).Order());
        Assert.Equal("lemon-tart-3", third.Slug);
    }

    // An address the blogger chose is never quietly changed: it is what their readers and search engines hold.
    [Fact]
    public async Task An_address_a_second_post_was_sent_to_is_refused()
    {
        var world = await _harness.SeedAsync("pf-taken");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart"));

        Assert.Equal("post-slug-taken", refused.Error!.Code);
        Assert.Equal(ErrorKind.Conflict, refused.Error.Kind);
        Assert.Single(await RowsAsync(world.A.Id));
    }

    [Fact]
    public async Task A_title_no_address_can_be_made_from_asks_for_one()
    {
        var world = await _harness.SeedAsync("pf-unreadable");

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(title: "デザート", slug: null));

        AssertField(refused, "slug", PostMessages.SlugUnreadable);
        Assert.Empty(await RowsAsync(world.A.Id));
    }

    [Fact]
    public async Task A_word_of_another_site_is_refused_at_its_place_in_the_list()
    {
        var world = await _harness.SeedAsync("pf-other-word");
        var theirs = await WordAsync(world.B, PostTermKind.Category, "Desserts");
        var ours = await WordAsync(world.A, PostTermKind.Category, "Breads");

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(categoryIds: [ours, theirs]));

        AssertField(refused, "categoryIds[1]", PostMessages.UnknownCategory);
        Assert.Empty(await RowsAsync(world.A.Id));
        Assert.Equal(0, await LinkCountAsync(world.A.Id));
    }

    // A tag's id is not a category's, even on the same site: each read names the kind.
    [Fact]
    public async Task A_tags_id_is_not_a_category()
    {
        var world = await _harness.SeedAsync("pf-kind");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(categoryIds: [tag]));

        AssertField(refused, "categoryIds[0]", PostMessages.UnknownCategory);
    }

    // A recipe card names a recipe by id, and the block reader checks only that it is an id (PP5.2): that the recipe is
    // this blog's own is checked here, where the save is made, so one site's post can never point at another's recipe
    // (RCP-009, content.md).
    [Fact]
    public async Task A_recipe_card_naming_a_recipe_of_another_site_is_refused()
    {
        var world = await _harness.SeedAsync("pf-card");
        var theirs = await RecipeAsync(world.B.Id);

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(body: PostRows.WithRecipeCard(theirs)));

        AssertField(refused, "body.doc.content[1].attrs.recipeId", PostMessages.UnknownRecipe);
        Assert.Empty(await RowsAsync(world.A.Id));
    }

    [Fact]
    public async Task A_recipe_card_naming_a_recipe_that_is_nobodys_is_refused()
    {
        var world = await _harness.SeedAsync("pf-card-none");

        var refused = await CreateAsync(world, world.A.Owner, PostRows.Content(body: PostRows.WithRecipeCard(Guid.NewGuid())));

        AssertField(refused, "body.doc.content[1].attrs.recipeId", PostMessages.UnknownRecipe);
    }

    [Fact]
    public async Task A_recipe_card_naming_the_blogs_own_recipe_is_saved()
    {
        var world = await _harness.SeedAsync("pf-card-own");
        var ours = await RecipeAsync(world.A.Id);

        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(body: PostRows.WithRecipeCard(ours))));

        Assert.Contains(ours.ToString("D"), made.Body.GetRawText(), StringComparison.OrdinalIgnoreCase);

        // And a save that moves the card to another site's recipe is refused, with the post left as it was.
        var theirs = await RecipeAsync(world.B.Id);
        var refused = await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(body: PostRows.WithRecipeCard(theirs))));

        AssertField(refused, "content.body.doc.content[1].attrs.recipeId", PostMessages.UnknownRecipe);
        Assert.Equal(made.Version, PostVersion.Write((await RowAsync(world.A.Id, new PostId(made.Id))).Version));
    }

    [Fact]
    public async Task A_post_reads_back_whole_with_its_words_in_the_order_they_were_chosen()
    {
        var world = await _harness.SeedAsync("pf-read");
        var first = await WordAsync(world.A, PostTermKind.Tag, "Zesty");
        var second = await WordAsync(world.A, PostTermKind.Tag, "Autumn");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [first, second])));

        var read = Succeeded(await GetAsync(world, world.A.Owner, new PostId(made.Id)));

        Assert.Equal(["Zesty", "Autumn"], read.Tags.Select(t => t.Name));
        Assert.Equal(made.Version, read.Version);
        Assert.Equal(made.Body.GetRawText(), read.Body.GetRawText());

        // A read writes no history, so it says nothing about any.
        Assert.Null(read.Revision);
    }

    [Fact]
    public async Task An_id_no_post_of_this_site_has_is_not_found()
    {
        var world = await _harness.SeedAsync("pf-missing");

        var refused = await GetAsync(world, world.A.Owner, new PostId(Guid.NewGuid()));

        Assert.Equal("post-not-found", refused.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, refused.Error.Kind);
    }

    // An Author sees only their own posts, so someone else's reads exactly like a post that never existed: a refusal
    // that said otherwise would tell them it is there.
    [Fact]
    public async Task Someone_elses_post_is_not_found_for_an_author()
    {
        var world = await _harness.SeedAsync("pf-not-mine");
        var theirs = Succeeded(await CreateAsync(world, world.A.Editor, PostRows.Content()));

        var read = await GetAsync(world, world.A.Author, new PostId(theirs.Id));
        var saved = await UpdateAsync(world, world.A.Author, new PostId(theirs.Id), new UpdatePostRequest(theirs.Version, PostRows.Content()));
        var deleted = await DeleteAsync(world, world.A.Author, new PostId(theirs.Id));
        var restored = await RestoreAsync(world, world.A.Author, new PostId(theirs.Id));

        Assert.Equal("post-not-found", read.Error!.Code);
        Assert.Equal("post-not-found", saved.Error!.Code);
        Assert.Equal("post-not-found", deleted.Error!.Code);
        Assert.Equal("post-not-found", restored.Error!.Code);
        Assert.Equal((await GetAsync(world, world.A.Author, new PostId(Guid.NewGuid()))).Error!.Code, read.Error.Code);
    }

    [Fact]
    public async Task A_save_writes_the_words_the_filing_and_a_version_of_its_own()
    {
        var world = await _harness.SeedAsync("pf-save");
        var category = await WordAsync(world.A, PostTermKind.Category, "Desserts");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        _clock.Now = Start.AddHours(1);

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(
                made.Version,
                PostRows.Content(title: "Lemon tart, twice", body: PostRows.Input("Zest, then juice."), categoryIds: [category]))));

        Assert.Equal("Lemon tart, twice", saved.Title);
        Assert.Equal(["Desserts"], saved.Categories.Select(c => c.Name));
        Assert.Equal(Start.AddHours(1), saved.UpdatedAt);
        Assert.NotEqual(made.Version, saved.Version);
        Assert.Equal(PostRevisionSaveOutcome.Created, saved.Revision!.Outcome);
        Assert.Equal(2, saved.Revision.Number);
        Assert.Equal(2, (await RevisionsAsync(world.A.Id, new PostId(made.Id))).Count);
    }

    // The words first, like a recipe's save: a save of what the post already holds writes nothing, whatever version it
    // sent, so a retry whose answer was lost is safe and an autosave with nothing new never moves the version.
    [Fact]
    public async Task A_save_of_what_the_post_already_holds_writes_nothing()
    {
        var world = await _harness.SeedAsync("pf-repeat");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [tag])));
        _clock.Now = Start.AddHours(1);

        // The post as it was read, which is what the editor sends back: its byline included, since a new post is the
        // caller's and a save with no byline is a byline cleared on purpose.
        var asRead = PostRows.Content(authorId: made.AuthorId, tagIds: [tag]);
        var again = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(PostVersion.Write([9, 9, 9, 9, 9, 9, 9, 9]), asRead)));

        Assert.Equal(made.Version, again.Version);
        Assert.Equal(Start, again.UpdatedAt);
        Assert.Equal(["Citrus"], again.Tags.Select(t => t.Name));
        Assert.Equal(world.A.Owner.Value, again.AuthorId);
        Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
    }

    // Only the words are the same: a byline or a filing that moved is a save, however identical the text.
    [Fact]
    public async Task A_save_that_moves_only_the_byline_or_the_filing_is_still_a_save()
    {
        var world = await _harness.SeedAsync("pf-not-repeat");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        var byline = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(authorId: world.A.Author.Value))));
        Assert.NotEqual(made.Version, byline.Version);
        Assert.Equal(world.A.Author.Value, byline.AuthorId);

        var filed = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(byline.Version, PostRows.Content(authorId: world.A.Author.Value, tagIds: [tag]))));
        Assert.NotEqual(byline.Version, filed.Version);
        Assert.Equal(["Citrus"], filed.Tags.Select(t => t.Name));
    }

    [Fact]
    public async Task A_stale_version_is_refused_and_nothing_is_saved()
    {
        var world = await _harness.SeedAsync("pf-stale");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Changed by someone else"))));

        var refused = await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Changed by me", excerpt: "Mine.")));

        Assert.Equal("post-changed", refused.Error!.Code);
        Assert.Equal(ErrorKind.Conflict, refused.Error.Kind);

        // Nothing the refused attempt touched was committed with it: the row is exactly as the other save left it.
        var row = await RowAsync(world.A.Id, new PostId(made.Id));
        Assert.Equal(("Changed by someone else", "Sharp and silky."), (row.Title, row.Excerpt));
    }

    // Saves close together leave one version in the history, and the working copy holds every word either way (POST-003).
    [Fact]
    public async Task Saves_close_together_belong_with_the_version_already_there()
    {
        var world = await _harness.SeedAsync("pf-coalesce");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        var version = made.Version;

        for (var minute = 1; minute <= 4; minute++)
        {
            _clock.Now = Start.AddMinutes(minute);
            var saved = Succeeded(await UpdateAsync(
                world,
                world.A.Owner,
                new PostId(made.Id),
                new UpdatePostRequest(version, PostRows.Content(body: PostRows.Input($"Draft {minute}.")))));
            Assert.Equal(PostRevisionSaveOutcome.Coalesced, saved.Revision!.Outcome);
            version = saved.Version;
        }

        Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
        Assert.Contains("Draft 4.", (await RowAsync(world.A.Id, new PostId(made.Id))).Body, StringComparison.Ordinal);

        // Past the window, the next save is kept as a version of its own.
        _clock.Now = Start.AddMinutes(10);
        var later = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(version, PostRows.Content(body: PostRows.Input("The next morning.")))));

        Assert.Equal(PostRevisionSaveOutcome.Created, later.Revision!.Outcome);
        Assert.Equal(2, (await RevisionsAsync(world.A.Id, new PostId(made.Id))).Count);
    }

    [Fact]
    public async Task A_save_refiles_the_post_adding_removing_and_reordering()
    {
        var world = await _harness.SeedAsync("pf-refile");
        var first = await WordAsync(world.A, PostTermKind.Tag, "Zesty");
        var second = await WordAsync(world.A, PostTermKind.Tag, "Autumn");
        var third = await WordAsync(world.A, PostTermKind.Tag, "Quick");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [first, second])));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(tagIds: [third, second]))));

        Assert.Equal(["Quick", "Autumn"], saved.Tags.Select(t => t.Name));
        Assert.Equal(2, await LinkCountAsync(world.A.Id));
        Assert.Equal(
            [(new PostTermId(third), 0), (new PostTermId(second), 1)],
            (await LinksAsync(world.A.Id)).OrderBy(l => l.Position).Select(l => (l.PostTermId, l.Position)));
    }

    [Fact]
    public async Task A_post_filed_under_nothing_comes_off_every_word()
    {
        var world = await _harness.SeedAsync("pf-unfile");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [tag])));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content())));

        Assert.Empty(saved.Tags);
        Assert.Equal(0, await LinkCountAsync(world.A.Id));
    }

    // An Author's save leaves the byline where it is; moving it is an editor's or the owner's.
    [Fact]
    public async Task An_author_saves_their_own_post_and_never_moves_its_byline()
    {
        var world = await _harness.SeedAsync("pf-author-save");
        var made = Succeeded(await CreateAsync(world, world.A.Author, PostRows.Content()));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Author,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Mine, improved"))));
        Assert.Equal(world.A.Author.Value, saved.AuthorId);

        var refused = await UpdateAsync(
            world,
            world.A.Author,
            new PostId(made.Id),
            new UpdatePostRequest(saved.Version, PostRows.Content(authorId: world.A.Editor.Value)));
        AssertField(refused, "content.authorId", PostMessages.AuthorNotYours);
    }

    // A member taken off the blog never blocks saving a post they wrote: only a byline that moves is asked about.
    [Fact]
    public async Task A_post_by_someone_no_longer_writing_here_still_saves()
    {
        var world = await _harness.SeedAsync("pf-gone-author");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(authorId: world.A.Author.Value)));
        await _harness.ChangeAsync(db => db.Set<Domain.Modules.Sites.SiteMember>()
            .Where(m => m.SiteId == world.A.Id && m.AccountId == world.A.Author)
            .ExecuteDelete());

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Still saves", authorId: world.A.Author.Value))));

        Assert.Equal(world.A.Author.Value, saved.AuthorId);
    }

    [Fact]
    public async Task A_save_keeps_the_address_the_post_has_when_none_is_sent()
    {
        var world = await _harness.SeedAsync("pf-keep-slug");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: "lemon-tart")));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "A quite different title", slug: null))));

        Assert.Equal("lemon-tart", saved.Slug);
    }

    [Fact]
    public async Task A_save_onto_another_posts_address_is_refused()
    {
        var world = await _harness.SeedAsync("pf-save-taken");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: "lemon-tart")));
        var mine = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Rhubarb", slug: "rhubarb")));

        var refused = await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(mine.Id),
            new UpdatePostRequest(mine.Version, PostRows.Content(title: "Rhubarb", slug: "lemon-tart")));

        Assert.Equal("post-slug-taken", refused.Error!.Code);
        Assert.Equal("rhubarb", (await RowAsync(world.A.Id, new PostId(mine.Id))).Slug);
    }

    // The post keeps its own address, so saving it to the address it already holds is no clash.
    [Fact]
    public async Task A_save_to_the_address_the_post_already_holds_is_no_clash()
    {
        var world = await _harness.SeedAsync("pf-own-slug");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Lemon tart again", slug: "lemon-tart"))));

        Assert.Equal("lemon-tart", saved.Slug);
    }

    // Where a post stands with its readers is publishing's alone (PP5.14, PP5.16): no save here moves it.
    [Fact]
    public async Task A_save_never_moves_where_the_post_stands()
    {
        var world = await _harness.SeedAsync("pf-status");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var saved = Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            post.Id,
            new UpdatePostRequest(await VersionAsync(world.A.Id, post.Id), PostRows.Content(slug: null))));

        Assert.Equal(PostStatus.Published, saved.Status);
        Assert.Equal(PostRows.Published, saved.FirstPublishedAt);
        Assert.Null(saved.ScheduledAt);
        Assert.Null(saved.DeletedAt);
    }

    [Fact]
    public async Task Deleting_a_draft_keeps_its_words_and_frees_its_address()
    {
        var world = await _harness.SeedAsync("pf-delete");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [tag])));
        _clock.Now = Start.AddHours(1);

        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        var row = await RowAsync(world.A.Id, new PostId(made.Id));
        Assert.Equal(Start.AddHours(1), row.DeletedAt);

        // Deleting is not an edit, so the post's place in the list stays where it was.
        Assert.Equal(Start, row.UpdatedAt);
        Assert.Equal(1, await LinkCountAsync(world.A.Id));
        Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));

        // And its address is free for another post, which is the whole point of the filtered index.
        var next = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart")));
        Assert.Equal("lemon-tart", next.Slug);
    }

    [Fact]
    public async Task Deleting_a_post_in_the_trash_changes_nothing()
    {
        var world = await _harness.SeedAsync("pf-delete-twice");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        var deletedAt = (await RowAsync(world.A.Id, new PostId(made.Id))).DeletedAt;
        _clock.Now = Start.AddHours(2);

        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        Assert.Equal(deletedAt, (await RowAsync(world.A.Id, new PostId(made.Id))).DeletedAt);
    }

    [Fact]
    public async Task A_post_readers_have_seen_is_unpublished_before_it_is_deleted()
    {
        var world = await _harness.SeedAsync("pf-delete-live");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var refused = await DeleteAsync(world, world.A.Owner, post.Id);

        Assert.Equal("post-not-draft", refused.Error!.Code);
        Assert.Equal(ErrorKind.Conflict, refused.Error.Kind);
        Assert.Null((await RowAsync(world.A.Id, post.Id)).DeletedAt);
    }

    [Fact]
    public async Task Nothing_in_the_trash_is_edited()
    {
        var world = await _harness.SeedAsync("pf-edit-trash");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        var refused = await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Edited in the trash")));

        Assert.Equal("post-deleted", refused.Error!.Code);
        Assert.Equal("Lemon tart", (await RowAsync(world.A.Id, new PostId(made.Id))).Title);

        // It still reads, with the day it was deleted on it, so the trash can be looked through.
        var read = Succeeded(await GetAsync(world, world.A.Owner, new PostId(made.Id)));
        Assert.NotNull(read.DeletedAt);
    }

    [Fact]
    public async Task A_post_comes_back_from_the_trash_with_its_words_and_its_filing()
    {
        var world = await _harness.SeedAsync("pf-restore");
        var tag = await WordAsync(world.A, PostTermKind.Tag, "Citrus");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(tagIds: [tag])));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id)));

        var read = Succeeded(await GetAsync(world, world.A.Owner, new PostId(made.Id)));
        Assert.Null(read.DeletedAt);
        Assert.Equal("lemon-tart", read.Slug);
        Assert.Equal(["Citrus"], read.Tags.Select(t => t.Name));
    }

    [Fact]
    public async Task Putting_back_a_post_that_is_not_in_the_trash_changes_nothing()
    {
        var world = await _harness.SeedAsync("pf-restore-live");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id)));

        Assert.Equal(made.Version, PostVersion.Write((await RowAsync(world.A.Id, new PostId(made.Id))).Version));
    }

    // Its address was released when it was deleted, so it has to be free before the post comes back.
    [Fact]
    public async Task A_post_whose_address_was_taken_cannot_come_back_until_it_is_moved()
    {
        var world = await _harness.SeedAsync("pf-restore-taken");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart")));

        var refused = await RestoreAsync(world, world.A.Owner, new PostId(made.Id));

        Assert.Equal("post-slug-taken", refused.Error!.Code);
        Assert.NotNull((await RowAsync(world.A.Id, new PostId(made.Id))).DeletedAt);
    }

    // PP5.21: the way out of a taken address from inside the trash - an address the caller sends, settled exactly as a
    // save settles one it is sent.
    [Fact]
    public async Task A_put_back_takes_the_address_it_is_sent()
    {
        var world = await _harness.SeedAsync("pf-back-sent");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart")));

        var back = Succeeded(await RestoreAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new RestorePostRequest("lemon-tart-again", null)));

        Assert.Equal("lemon-tart-again", back.Slug);
        Assert.Null(back.DeletedAt);
        Assert.Equal(("lemon-tart-again", null), ((await RowAsync(world.A.Id, new PostId(made.Id))).Slug, back.DeletedAt));
    }

    // Asked to settle one, the server counts up from the post's own address, so the post lands next door to where its
    // readers knew it rather than somewhere its title alone would suggest.
    [Fact]
    public async Task A_put_back_asked_for_a_new_address_counts_up_from_the_posts_own()
    {
        var world = await _harness.SeedAsync("pf-back-derived");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(slug: "best-lemon-tart")));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart", slug: "best-lemon-tart")));

        var back = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest(null, true)));

        Assert.Equal("best-lemon-tart-2", back.Slug);
        Assert.Null(back.DeletedAt);
    }

    // And when its own address is free, that is the address it settles on: a put-back that can go back where it was
    // always does, so asking for a new one is safe to send whatever the trash holds.
    [Fact]
    public async Task A_put_back_asked_for_a_new_address_goes_back_to_its_own_when_it_is_free()
    {
        var world = await _harness.SeedAsync("pf-back-free");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        var back = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest(null, true)));

        // Back where it was: nothing of the post changed, so nothing was kept and history stands where the save left it.
        Assert.Equal(("lemon-tart", (DateTimeOffset?)null, (PostRevisionSaveOutcome?)null), (back.Slug, back.DeletedAt, Revision(back)));
        Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
    }

    // A settled address passes over the ones the blog's redirects lead from (PP5.15), so a put-back never lands where
    // another post's readers are still being sent; one the caller sends is accepted there, exactly as a save's is.
    [Fact]
    public async Task A_settled_address_passes_over_one_a_redirect_leads_from_and_a_sent_one_does_not()
    {
        var world = await _harness.SeedAsync("pf-back-redirect");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        var other = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Rhubarb", slug: "rhubarb")));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(new PostRedirect
        {
            Id = new PostRedirectId(Guid.NewGuid()),
            FromSlug = "lemon-tart-2",
            PostId = new PostId(other.Id),
            CreatedAt = Start,
        }));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart")));

        var settled = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest(null, true)));
        Assert.Equal("lemon-tart-3", settled.Slug);

        // The same address, sent rather than settled, is the caller's own choice and is taken.
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        var sent = Succeeded(await RestoreAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new RestorePostRequest("lemon-tart-2", null)));
        Assert.Equal("lemon-tart-2", sent.Slug);
    }

    // An address the site has kept for its own pages since the post went to the trash is not one it can go back to, so a
    // put-back asked to settle one moves past it (POST-007).
    [Fact]
    public async Task A_put_back_never_settles_on_a_word_the_blog_keeps_for_itself()
    {
        var world = await _harness.SeedAsync("pf-back-reserved");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        // The list grows with each public route PP8 adds, so a post in the trash can hold a word the blog has since kept;
        // the address is written behind the facade, because no save would take one.
        await using (var scope = _harness.In(world.A.Id))
        {
            await Db(scope).Database.ExecuteSqlAsync($"UPDATE [Posts] SET [Slug] = 'search' WHERE [Id] = {made.Id}");
        }

        var back = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest(null, true)));

        Assert.Equal("search-2", back.Slug);
    }

    // An address another post holds is refused, sent or not: the post stays in the trash, and nothing of it moves.
    [Fact]
    public async Task A_put_back_refuses_an_address_another_post_holds()
    {
        var world = await _harness.SeedAsync("pf-back-taken");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Rhubarb", slug: "rhubarb")));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));

        var refused = await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest("rhubarb", null));

        Assert.Equal("post-slug-taken", refused.Error!.Code);
        var row = await RowAsync(world.A.Id, new PostId(made.Id));
        Assert.Equal(("lemon-tart", true), (row.Slug, row.DeletedAt is not null));
    }

    // The shape and the blog's own words are the save's rules, at the same field; and one address is settled, by the
    // caller or by the server, never both.
    [Fact]
    public async Task A_put_back_holds_a_sent_address_to_the_rules_a_save_holds_one_to()
    {
        var world = await _harness.SeedAsync("pf-back-shape");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        var post = new PostId(made.Id);

        AssertField(
            await RestoreAsync(world, world.A.Owner, post, new RestorePostRequest("Lemon Tart", null)),
            "slug",
            PostSlugs.InvalidMessage);
        AssertField(
            await RestoreAsync(world, world.A.Owner, post, new RestorePostRequest("search", null)),
            "slug",
            PostSlugs.ReservedMessage);
        AssertField(
            await RestoreAsync(world, world.A.Owner, post, new RestorePostRequest("lemon-pie", true)),
            "slug",
            PostMessages.PutBackAddressTwice);

        // None of them put the post back, and none of them moved a word of it.
        var row = await RowAsync(world.A.Id, post);
        Assert.Equal(("lemon-tart", true), (row.Slug, row.DeletedAt is not null));
    }

    // A put-back that lands somewhere new changed one of the post's words, so history keeps that change: a later compare
    // shows the move, and the revision holds the address the post now has. One that comes back where it was keeps nothing.
    [Fact]
    public async Task A_put_back_that_lands_somewhere_new_keeps_the_address_change_in_history()
    {
        var world = await _harness.SeedAsync("pf-back-history");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Another tart")));

        // Past the coalescing window, so the put-back's revision stands beside the one the post was made with.
        _clock.Now = Start.AddMinutes(10);
        var back = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), new RestorePostRequest(null, true)));

        Assert.Equal(PostRevisionSaveOutcome.Created, Revision(back));
        var revisions = await RevisionsAsync(world.A.Id, new PostId(made.Id));
        Assert.Equal(2, revisions.Count);
        Assert.Contains("lemon-tart-2", revisions[^1].Snapshot, StringComparison.Ordinal);
        Assert.Equal(PostRevisionKind.Draft, revisions[^1].Kind);
    }

    // A put-back is never a second way to move a live post's address: the post is not in the trash, so nothing changes,
    // whatever the body asks for, and a retry hears the same answer.
    [Fact]
    public async Task A_put_back_of_a_post_that_is_not_in_the_trash_changes_nothing_whatever_it_asks_for()
    {
        var world = await _harness.SeedAsync("pf-back-live");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        foreach (var request in new[] { new RestorePostRequest("rhubarb", null), new RestorePostRequest(null, true) })
        {
            var back = Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id), request));
            Assert.Equal((made.Version, "lemon-tart", (PostRevisionSaved?)null), (back.Version, back.Slug, back.Revision));
        }

        Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
    }

    [Fact]
    public async Task The_list_reads_most_recently_saved_first_a_page_at_a_time()
    {
        var world = await _harness.SeedAsync("pf-list");
        for (var i = 0; i < 5; i++)
        {
            _clock.Now = Start.AddMinutes(i);
            Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: $"Post {i}", slug: $"post-{i}")));
        }

        var first = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(2, null, null, null, null, null)));
        Assert.Equal(["post-4", "post-3"], first.Items.Select(p => p.Slug));
        Assert.NotNull(first.NextCursor);

        var second = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(2, first.NextCursor, null, null, null, null)));
        Assert.Equal(["post-2", "post-1"], second.Items.Select(p => p.Slug));

        var last = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(2, second.NextCursor, null, null, null, null)));
        Assert.Equal(["post-0"], last.Items.Select(p => p.Slug));
        Assert.Null(last.NextCursor);
    }

    [Fact]
    public async Task The_list_narrows_by_the_trash_the_status_the_author_and_the_title()
    {
        var world = await _harness.SeedAsync("pf-list-filter");
        var mine = Succeeded(await CreateAsync(world, world.A.Author, PostRows.Content(title: "Crème brûlée", slug: "creme")));
        var theirs = Succeeded(await CreateAsync(world, world.A.Editor, PostRows.Content(title: "Lemon tart", slug: "lemon")));
        var gone = Succeeded(await CreateAsync(world, world.A.Editor, PostRows.Content(title: "Old draft", slug: "old")));
        Succeeded(await DeleteAsync(world, world.A.Editor, new PostId(gone.Id)));
        var live = PostRows.NewPost(slug: "live");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(live));

        Assert.Equal(
            ["creme", "lemon", "live"],
            (Succeeded(await ListAsync(world, world.A.Owner, Query()))).Items.Select(p => p.Slug).Order());
        Assert.Equal(
            ["old"],
            (Succeeded(await ListAsync(world, world.A.Owner, Query(deleted: true)))).Items.Select(p => p.Slug));
        Assert.Equal(
            ["live"],
            (Succeeded(await ListAsync(world, world.A.Owner, Query(status: PostStatus.Published)))).Items.Select(p => p.Slug));
        Assert.Equal(
            ["creme"],
            (Succeeded(await ListAsync(world, world.A.Editor, Query(mine: false, search: "crème")))).Items.Select(p => p.Slug));

        // The search ignores case and accents, so "creme" finds "Crème".
        Assert.Equal(
            ["creme"],
            (Succeeded(await ListAsync(world, world.A.Owner, Query(search: "CREME")))).Items.Select(p => p.Slug));
        Assert.Equal(
            ["lemon"],
            (Succeeded(await ListAsync(world, world.A.Editor, Query(mine: true)))).Items.Select(p => p.Slug));
        Assert.Equal(mine.Id, Assert.Single(Succeeded(await ListAsync(world, world.A.Author, Query())).Items).Id);
        Assert.NotEqual(theirs.Id, mine.Id);

        static ListPostsQuery Query(bool? deleted = null, PostStatus? status = null, bool? mine = null, string? search = null) =>
            new(null, null, deleted, status, mine, search);
    }

    // An Author's list holds their own posts whatever they ask for, including the trash.
    [Fact]
    public async Task An_authors_list_holds_their_own_posts_alone()
    {
        var world = await _harness.SeedAsync("pf-list-author");
        var mine = Succeeded(await CreateAsync(world, world.A.Author, PostRows.Content(slug: "mine")));
        Succeeded(await CreateAsync(world, world.A.Editor, PostRows.Content(slug: "theirs")));
        Succeeded(await DeleteAsync(world, world.A.Author, new PostId(mine.Id)));

        Assert.Empty(Succeeded(await ListAsync(world, world.A.Author, new ListPostsQuery(null, null, null, null, null, null))).Items);
        Assert.Equal(
            ["mine"],
            Succeeded(await ListAsync(world, world.A.Author, new ListPostsQuery(null, null, true, null, null, null))).Items.Select(p => p.Slug));
    }

    // A search with a LIKE wildcard in it is a search for those characters, not for every title.
    [Fact]
    public async Task A_search_for_a_wildcard_finds_only_the_titles_holding_it()
    {
        var world = await _harness.SeedAsync("pf-list-wild");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "100% rye", slug: "rye")));
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content(title: "Lemon tart", slug: "lemon")));

        var found = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(null, null, null, null, null, "100%")));

        Assert.Equal(["rye"], found.Items.Select(p => p.Slug));
    }

    [Fact]
    public async Task The_default_page_is_the_contracts()
    {
        var world = await _harness.SeedAsync("pf-list-default");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));

        var page = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(null, null, null, null, null, null)));

        Assert.Single(page.Items);
        Assert.Null(page.NextCursor);
        Assert.Equal(50, PostLimits.DefaultPostPageSize);
    }

    [Fact]
    public async Task A_cursor_of_another_list_is_refused()
    {
        var world = await _harness.SeedAsync("pf-list-cursor");
        Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        var page = Succeeded(await ListAsync(world, world.A.Owner, new ListPostsQuery(null, null, null, null, null, null)));
        var cursor = PostListCursor.After(new PostListPosition(Start, new PostId(Guid.NewGuid())), PostListFilter.All);

        var refused = await ListAsync(world, world.A.Owner, new ListPostsQuery(null, cursor, true, null, null, null));

        Assert.Null(page.NextCursor);
        AssertField(refused, "cursor", PostMessages.StartAgain);

        // Every part of the filter tells one list from another, "mine" included, which is the leg that backs the claim
        // that nothing a client sends widens what it reaches.
        var mine = PostListCursor.After(
            new PostListPosition(Start, new PostId(Guid.NewGuid())),
            PostListFilter.From(new ListPostsQuery(null, null, null, null, true, null)));
        AssertField(
            await ListAsync(world, world.A.Owner, new ListPostsQuery(null, mine, null, null, false, null)),
            "cursor",
            PostMessages.StartAgain);
        AssertField(
            await ListAsync(world, world.A.Owner, new ListPostsQuery(null, cursor, null, null, true, null)),
            "cursor",
            PostMessages.StartAgain);
    }

    // Writing a post is neither an operator action nor a side effect that must survive a crash, so nothing is audited and
    // nothing is queued; the purge a published post owes is PP5.14's.
    [Fact]
    public async Task No_save_is_audited_or_queued()
    {
        var world = await _harness.SeedAsync("pf-quiet");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        Succeeded(await UpdateAsync(
            world,
            world.A.Owner,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Changed"))));
        Succeeded(await DeleteAsync(world, world.A.Owner, new PostId(made.Id)));
        Succeeded(await RestoreAsync(world, world.A.Owner, new PostId(made.Id)));

        await using var scope = _harness.Scope();
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        Guid?[] sites = [world.A.Id.Value, world.B.Id.Value];
        Assert.Equal(0, await db.Set<AuditEntry>().CountAsync(e => sites.Contains(e.SiteId)));
        Assert.Equal(0, await db.Set<OutboxMessage>().CountAsync(m => sites.Contains(m.SiteId)));
    }

    // A cancelled call leaves nothing: no row, and nothing staged that a later save in the same scope could carry out.
    [Fact]
    public async Task A_cancelled_call_leaves_nothing_staged_and_nothing_saved()
    {
        var world = await _harness.SeedAsync("pf-cancel");
        var made = Succeeded(await CreateAsync(world, world.A.Owner, PostRows.Content()));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.CreateAsync(
            world.A.Owner,
            world.A.Slug,
            PostRows.Content(title: "Rhubarb", slug: "rhubarb"),
            cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.UpdateAsync(
            world.A.Owner,
            world.A.Slug,
            new PostId(made.Id),
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Changed")),
            cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.DeleteAsync(
            world.A.Owner,
            world.A.Slug,
            new PostId(made.Id),
            cancelled.Token));

        var rows = await RowsAsync(world.A.Id);
        Assert.Equal(["Lemon tart"], rows.Select(p => p.Title));
        Assert.Null(Assert.Single(rows).DeletedAt);
        Assert.DoesNotContain(
            scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().ChangeTracker.Entries<Post>(),
            e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
    }

    // Every call reads site-owned rows, so with no site entered each throws rather than reaching another site's posts
    // (tenancy.md rule 2).
    [Fact]
    public async Task Every_call_with_no_site_throws()
    {
        var world = await _harness.SeedAsync("pf-nosite");
        await using var scope = _harness.Scope();
        var facade = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
        var id = new PostId(Guid.NewGuid());
        var version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

        await Assert.ThrowsAnyAsync<Exception>(() => facade.CreateAsync(world.A.Owner, world.A.Slug, PostRows.Content(), default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.GetAsync(world.A.Owner, world.A.Slug, id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.ListAsync(
            world.A.Owner,
            world.A.Slug,
            new ListPostsQuery(null, null, null, null, null, null),
            default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.UpdateAsync(
            world.A.Owner,
            world.A.Slug,
            id,
            new UpdatePostRequest(version, PostRows.Content()),
            default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.DeleteAsync(world.A.Owner, world.A.Slug, id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.RestoreAsync(world.A.Owner, world.A.Slug, id, null, default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.RestoreAsync(
            world.A.Owner,
            world.A.Slug,
            id,
            new RestorePostRequest(null, true),
            default));
    }

    // A caller who is no member of the site the route names is told the site is not there, not that the post is.
    [Fact]
    public async Task A_stranger_is_told_the_site_is_not_there()
    {
        var world = await _harness.SeedAsync("pf-stranger");

        var refused = await ListAsync(world, world.Stranger, new ListPostsQuery(null, null, null, null, null, null));

        Assert.Equal("site-not-found", refused.Error!.Code);
    }

    // The blogger's own wording, in the shapes a careless store would bend: whatever is stored comes back exactly, and
    // what the table would refuse is refused in plain language first.
    [Fact]
    public async Task The_wording_corpus_is_stored_exactly_or_refused_in_plain_language()
    {
        var world = await _harness.SeedAsync("pf-wording");
        var slug = 0;

        foreach (var word in RecipeSchemaTests.Wording)
        {
            var answer = await CreateAsync(
                world,
                world.A.Owner,
                PostRows.Content(title: word, slug: $"word-{slug++}", excerpt: word, seoTitle: null, metaDescription: null));
            if (string.IsNullOrWhiteSpace(word)
                || word.Length > PostLimits.MaxTitleLength
                || !BlockText.IsWellFormed(word))
            {
                Assert.False(answer.IsSuccess, word);
                continue;
            }

            var made = Succeeded(answer);
            Assert.Equal(word, made.Title);
            Assert.Equal(word, made.Excerpt);
            var row = await RowAsync(world.A.Id, new PostId(made.Id));
            Assert.Equal(word, row.Title);
            Assert.Equal(word, row.Excerpt);
        }
    }

    // A recipe of one site, as PP4.3's table holds one: enough of it for a card to name.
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

    private async Task<Guid> WordAsync(SeededSite site, PostTermKind kind, string name)
    {
        var term = new PostTerm
        {
            Id = new PostTermId(Guid.NewGuid()),
            Kind = kind,
            Name = name,
            Slug = name.ToLowerInvariant(),
            CreatedAt = Start,
            UpdatedAt = Start,
        };
        await _harness.ChangeAsync(site.Id, db => db.Add(term));
        return term.Id.Value;
    }

    private async Task<Result<PostDetail>> CreateAsync(TwoSiteWorld world, AccountId account, PostContent content)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).CreateAsync(account, world.A.Slug, content, CancellationToken.None);
    }

    private async Task<Result<PostDetail>> GetAsync(TwoSiteWorld world, AccountId account, PostId post)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).GetAsync(account, world.A.Slug, post, CancellationToken.None);
    }

    private async Task<Result<PostSummaryPage>> ListAsync(TwoSiteWorld world, AccountId account, ListPostsQuery query)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).ListAsync(account, world.A.Slug, query, CancellationToken.None);
    }

    private async Task<Result<PostDetail>> UpdateAsync(
        TwoSiteWorld world,
        AccountId account,
        PostId post,
        UpdatePostRequest request)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).UpdateAsync(account, world.A.Slug, post, request, CancellationToken.None);
    }

    private async Task<Result> DeleteAsync(TwoSiteWorld world, AccountId account, PostId post)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).DeleteAsync(account, world.A.Slug, post, CancellationToken.None);
    }

    private async Task<Result<PostDetail>> RestoreAsync(
        TwoSiteWorld world,
        AccountId account,
        PostId post,
        RestorePostRequest? request = null)
    {
        await using var scope = _harness.In(world.A.Id);
        return await Facade(scope).RestoreAsync(account, world.A.Slug, post, request, CancellationToken.None);
    }

    private async Task<Post> RowAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<string> VersionAsync(SiteId site, PostId post) => PostVersion.Write((await RowAsync(site, post)).Version);

    private async Task<IReadOnlyList<Post>> RowsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().OrderBy(p => p.Slug).ToListAsync();
    }

    private async Task<IReadOnlyList<PostRevision>> RevisionsAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostRevision>().AsNoTracking().Where(r => r.PostId == post).OrderBy(r => r.Number).ToListAsync();
    }

    private async Task<int> LinkCountAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTermLink>().CountAsync();
    }

    private async Task<IReadOnlyList<PostTermLink>> LinksAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTermLink>().AsNoTracking().ToListAsync();
    }

    private static IPostsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostsFacade>();

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private static PostRevisionSaveOutcome? Revision(PostDetail post) => post.Revision?.Outcome;

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {result.Error.Title}");
        return result.Value;
    }

    private static void Succeeded(Result result) =>
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {result.Error.Title}");

    private static void AssertField<T>(Result<T> result, string field, string message)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal("validation-failed", result.Error!.Code);
        Assert.Contains(message, result.Error.Fields[field]);
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }
}
