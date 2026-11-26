using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;
using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.5 (POST-004, Template B and C): a site's categories and tags through the facade, against the migrated database. An
// address is settled once and kept through a rename; a taken address is refused rather than quietly changed; a stale read
// is refused rather than saved over; a removal comes off the posts that carried it and says how many; and the starter
// offer adds what a site does not hold and nothing twice. The two-site cases are PostTermsTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostTermsFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: s => s.AddSingleton<IClock>(_clock));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(PostTermKind.Category)]
    [InlineData(PostTermKind.Tag)]
    public async Task A_new_word_takes_the_address_its_name_gives(PostTermKind kind)
    {
        var site = await SiteAsync("ptf-new");

        var made = Succeeded(await CreateAsync(site, kind, new CreatePostTermRequest("Crème brûlée", null, "Sweet things.")));

        Assert.Equal(
            (kind, "Crème brûlée", "creme-brulee", "Sweet things.", Start, Start),
            (made.Kind, made.Name, made.Slug, made.Description, made.CreatedAt, made.UpdatedAt));
        Assert.NotEmpty(made.Version);

        var row = await RowAsync(site, new PostTermId(made.Id));
        Assert.Equal(("Crème brûlée", "creme-brulee", kind), (row.Name, row.Slug, row.Kind));
        Assert.Equal(made.Version, PostVersion.Write(row.Version));
    }

    [Fact]
    public async Task An_address_sent_with_the_name_is_the_one_taken()
    {
        var site = await SiteAsync("ptf-chosen");

        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", "sweets", null)));

        Assert.Equal(("Desserts", "sweets"), (made.Name, made.Slug));
        Assert.Null(made.Description);
    }

    // A name with nothing a web address can hold is asked for an address rather than given one nobody meant, and nothing
    // is written.
    [Fact]
    public async Task A_name_no_address_can_be_made_from_asks_for_one()
    {
        var site = await SiteAsync("ptf-unreadable");

        var refused = await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("デザート", null, null));

        AssertField(refused, "slug", PostTermSlugs.UnreadableNameMessage);
        Assert.Empty(await RowsAsync(site));
    }

    [Theory]
    [InlineData(PostTermKind.Category, "category-slug-taken")]
    [InlineData(PostTermKind.Tag, "tag-slug-taken")]
    public async Task A_second_word_at_one_address_is_refused_by_its_kinds_own_code(PostTermKind kind, string code)
    {
        var site = await SiteAsync("ptf-taken");
        Succeeded(await CreateAsync(site, kind, new CreatePostTermRequest("Desserts", null, null)));

        var refused = await CreateAsync(site, kind, new CreatePostTermRequest("desserts", null, null));

        Assert.Equal(code, refused.Error!.Code);
        Assert.Equal(ErrorKind.Conflict, refused.Error!.Kind);
        Assert.Single(await RowsAsync(site));
    }

    // A category and a tag may share an address: their archives sit under different prefixes, because posts own /{slug}/.
    [Fact]
    public async Task A_category_and_a_tag_may_share_one_address()
    {
        var site = await SiteAsync("ptf-both");

        var category = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        var tag = Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Desserts", null, null)));

        Assert.Equal("desserts", category.Slug);
        Assert.Equal("desserts", tag.Slug);
        Assert.NotEqual(category.Id, tag.Id);
    }

    // A tag's id is no category's: one answer, so an id says nothing about the other kind either.
    [Fact]
    public async Task A_words_id_answers_only_about_its_own_kind()
    {
        var site = await SiteAsync("ptf-kinds");
        var tag = Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Quick", null, null)));

        var asCategory = await GetAsync(site, PostTermKind.Category, new PostTermId(tag.Id));

        Assert.Equal("category-not-found", asCategory.Error!.Code);
        Assert.Equal(tag.Id, Succeeded(await GetAsync(site, PostTermKind.Tag, new PostTermId(tag.Id))).Id);
    }

    [Fact]
    public async Task An_unknown_id_is_not_found()
    {
        var site = await SiteAsync("ptf-unknown");

        Assert.Equal("category-not-found", (await GetAsync(site, PostTermKind.Category, new PostTermId(Guid.NewGuid()))).Error!.Code);
        Assert.Equal("tag-not-found", (await GetAsync(site, PostTermKind.Tag, new PostTermId(Guid.NewGuid()))).Error!.Code);
    }

    // A rename keeps the address, so an archive's address does not change under the readers who have it.
    [Fact]
    public async Task A_rename_never_moves_the_address()
    {
        var site = await SiteAsync("ptf-rename");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Deserts", null, null)));
        _clock.Now = Start.AddDays(2);

        var renamed = Succeeded(await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Desserts", null, null)));

        Assert.Equal(("Desserts", "deserts", Start, _clock.Now), (renamed.Name, renamed.Slug, renamed.CreatedAt, renamed.UpdatedAt));
        Assert.NotEqual(made.Version, renamed.Version);
    }

    [Fact]
    public async Task An_address_moves_only_when_a_new_one_is_sent()
    {
        var site = await SiteAsync("ptf-move");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));

        var moved = Succeeded(await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Desserts", "sweets", "Cakes and pies.")));

        Assert.Equal(("sweets", "Cakes and pies."), (moved.Slug, moved.Description));
    }

    [Fact]
    public async Task A_change_onto_another_words_address_is_refused_and_saves_nothing()
    {
        var site = await SiteAsync("ptf-clash");
        var first = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        var second = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Breads", null, null)));

        var refused = await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(second.Id),
            new UpdatePostTermRequest(second.Version, "Breads", "desserts", null));

        Assert.Equal("category-slug-taken", refused.Error!.Code);
        var row = await RowAsync(site, new PostTermId(second.Id));
        Assert.Equal(("Breads", "breads"), (row.Name, row.Slug));
        Assert.Equal("desserts", (await RowAsync(site, new PostTermId(first.Id))).Slug);
    }

    // A word may keep its own address: a change that sends the address it already holds is not a clash with itself.
    [Fact]
    public async Task A_word_may_be_saved_at_the_address_it_already_holds()
    {
        var site = await SiteAsync("ptf-own");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));

        var saved = Succeeded(await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Puddings", "desserts", null)));

        Assert.Equal(("Puddings", "desserts"), (saved.Name, saved.Slug));
    }

    [Theory]
    [InlineData(PostTermKind.Category, "category-changed")]
    [InlineData(PostTermKind.Tag, "tag-changed")]
    public async Task A_stale_version_is_refused_rather_than_saved_over(PostTermKind kind, string code)
    {
        var site = await SiteAsync("ptf-stale");
        var made = Succeeded(await CreateAsync(site, kind, new CreatePostTermRequest("Desserts", null, null)));
        var changed = Succeeded(await UpdateAsync(site, kind, new PostTermId(made.Id), new UpdatePostTermRequest(made.Version, "Sweets", null, null)));

        var refused = await UpdateAsync(site, kind, new PostTermId(made.Id), new UpdatePostTermRequest(made.Version, "Cakes", null, null));

        Assert.Equal(code, refused.Error!.Code);
        Assert.Equal("Sweets", (await RowAsync(site, new PostTermId(made.Id))).Name);
        Assert.NotEqual(made.Version, changed.Version);
    }

    // A change holding exactly what the word already holds saves nothing, so the version and the time do not move.
    [Fact]
    public async Task A_change_that_is_no_change_saves_nothing()
    {
        var site = await SiteAsync("ptf-nochange");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, "Sweet.")));
        _clock.Now = Start.AddDays(1);

        var again = Succeeded(await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Desserts", "desserts", "Sweet.")));

        Assert.Equal(made.Version, again.Version);
        Assert.Equal(Start, again.UpdatedAt);
    }

    [Fact]
    public async Task A_change_to_an_unknown_word_is_not_found()
    {
        var site = await SiteAsync("ptf-gone");
        var version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

        var refused = await UpdateAsync(
            site,
            PostTermKind.Category,
            new PostTermId(Guid.NewGuid()),
            new UpdatePostTermRequest(version, "Desserts", null, null));

        Assert.Equal("category-not-found", refused.Error!.Code);
    }

    [Fact]
    public async Task Removing_a_word_takes_it_off_the_posts_that_carried_it_and_says_how_many()
    {
        var site = await SiteAsync("ptf-remove");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        var kept = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Breads", null, null)));
        var posts = await FilePostsAsync(site, new PostTermId(made.Id), 3);
        await FilePostsAsync(site, new PostTermId(kept.Id), 1);

        var removed = Succeeded(await DeleteAsync(site, PostTermKind.Category, new PostTermId(made.Id)));

        Assert.Equal(3, removed.PostsAffected);
        Assert.Equal([kept.Id], (await RowsAsync(site)).Select(t => t.Id.Value));
        Assert.Equal(1, await LinkCountAsync(site));

        // The posts themselves are untouched: only how they were filed is gone, and the other word's filing stands.
        Assert.Equal(posts.Count + 1, await PostCountAsync(site));
        var standing = await PostIdsAsync(site);
        Assert.All(posts, post => Assert.Contains(post, standing));
    }

    [Fact]
    public async Task Removing_a_word_that_carries_no_post_says_none()
    {
        var site = await SiteAsync("ptf-remove-none");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Quick", null, null)));

        Assert.Equal(0, Succeeded(await DeleteAsync(site, PostTermKind.Tag, new PostTermId(made.Id))).PostsAffected);
        Assert.Equal("tag-not-found", (await DeleteAsync(site, PostTermKind.Tag, new PostTermId(made.Id))).Error!.Code);
    }

    [Fact]
    public async Task The_list_is_by_name_and_pages_without_missing_or_repeating_a_word()
    {
        var site = await SiteAsync("ptf-list");
        string[] names = ["Breads", "apples", "Desserts", "Éclairs", "cakes", "Zucchini"];
        foreach (var name in names)
        {
            Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest(name, null, null)));
        }

        var first = Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(4, null)));
        Assert.Equal(["apples", "Breads", "cakes", "Desserts"], first.Items.Select(i => i.Name));
        Assert.NotNull(first.NextCursor);

        var second = Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(4, first.NextCursor)));
        Assert.Equal(["Éclairs", "Zucchini"], second.Items.Select(i => i.Name));
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task A_page_ends_exactly_when_the_words_run_out()
    {
        var site = await SiteAsync("ptf-page-end");
        Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Quick", null, null)));
        Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Slow", null, null)));

        var page = Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(2, null)));

        Assert.Equal(2, page.Items.Count);
        Assert.Null(page.NextCursor);
        Assert.Empty(Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(null, null))).Items);
    }

    // Two words a collation would call one name are still paged one by one, because the id breaks the tie.
    [Fact]
    public async Task Words_sharing_a_name_are_paged_one_by_one()
    {
        var site = await SiteAsync("ptf-same-name");
        var first = Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Quick", "quick", null)));
        var second = Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("quick", "quick-2", null)));

        var one = Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(1, null)));
        var two = Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(1, one.NextCursor)));

        Assert.Equal(
            new[] { first.Id, second.Id }.Order(),
            new[] { Assert.Single(one.Items).Id, Assert.Single(two.Items).Id }.Order());
        Assert.Null(two.NextCursor);
    }

    [Fact]
    public async Task The_list_keeps_the_kinds_apart()
    {
        var site = await SiteAsync("ptf-list-kinds");
        Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Quick", null, null)));

        Assert.Equal(["Desserts"], Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(null, null))).Items.Select(i => i.Name));
        Assert.Equal(["Quick"], Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(null, null))).Items.Select(i => i.Name));
    }

    [Fact]
    public async Task A_list_is_refused_a_size_or_cursor_it_never_gave()
    {
        var site = await SiteAsync("ptf-list-bad");

        AssertField(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(0, null)), "limit", PostTermMessages.PageSize);
        AssertField(
            await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(PostTermLimits.MaxPageSize + 1, null)),
            "limit",
            PostTermMessages.PageSize);
        AssertField(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(null, "nonsense")), "cursor", PostTermMessages.StartAgain);
    }

    // The offer is the recipe vocabulary's own words and the seasons, with held saying what this site has.
    [Fact]
    public async Task The_starter_offer_marks_what_the_site_already_holds()
    {
        var site = await SiteAsync("ptf-offer");
        Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Puddings", "dessert", null)));
        Succeeded(await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest("Winter", "winter", null)));

        var offer = Succeeded(await SuggestionsAsync(site));
        var items = offer.Groups.SelectMany(g => g.Items).ToList();

        Assert.Equal(
            Courses.All.Count + Cuisines.All.Count + Diets.All.Count + Seasons.All.Count,
            items.Count);

        // The category at that address is held; the tag at the same address is another kind, so the offer ignores it.
        Assert.Equal(["dessert"], items.Where(i => i.Held).Select(i => i.Slug));
    }

    [Fact]
    public async Task Adding_from_the_offer_adds_what_the_site_lacks_and_skips_what_it_holds()
    {
        var site = await SiteAsync("ptf-add");
        Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("My puddings", "dessert", null)));

        var added = Succeeded(await AddAsync(site, new AddSuggestedCategoriesRequest(["winter", "dessert", "breakfast"])));

        // In the offer's own order: the course, then the season, with the held one named back unchanged.
        Assert.Equal([("breakfast", "Breakfast"), ("winter", "Winter")], added.Added.Select(a => (a.Slug, a.Name)));
        Assert.Equal(["dessert"], added.AlreadyHeld);
        Assert.All(added.Added, a => Assert.Equal(PostTermKind.Category, a.Kind));
        Assert.All(added.Added, a => Assert.Null(a.Description));
        Assert.Equal("My puddings", (await RowsAsync(site)).Single(t => t.Slug == "dessert").Name);
    }

    // Asking again adds nothing the second time, so a double-clicked "Add these" leaves one of each.
    [Fact]
    public async Task Adding_from_the_offer_twice_adds_nothing_the_second_time()
    {
        var site = await SiteAsync("ptf-add-twice");
        var asked = new AddSuggestedCategoriesRequest(["spring", "summer"]);

        var first = Succeeded(await AddAsync(site, asked));
        var second = Succeeded(await AddAsync(site, asked));

        Assert.Equal(["spring", "summer"], first.Added.Select(a => a.Slug));
        Assert.Empty(second.Added);
        Assert.Equal(["spring", "summer"], second.AlreadyHeld);
        Assert.Equal(2, (await RowsAsync(site)).Count);
    }

    [Fact]
    public async Task An_address_that_is_not_in_the_offer_adds_nothing()
    {
        var site = await SiteAsync("ptf-add-unknown");

        AssertField(
            await AddAsync(site, new AddSuggestedCategoriesRequest(["spring", "my-own-shelf"])),
            "slugs",
            PostTermMessages.ChooseFromTheList);
        Assert.Empty(await RowsAsync(site));
    }

    [Fact]
    public async Task An_add_is_refused_an_empty_list_a_repeat_and_too_many()
    {
        var site = await SiteAsync("ptf-add-bad");

        AssertField(await AddAsync(site, new AddSuggestedCategoriesRequest([])), "slugs", PostTermMessages.ChooseACategory);
        AssertField(await AddAsync(site, new AddSuggestedCategoriesRequest(null)), "slugs", PostTermMessages.ChooseACategory);
        AssertField(
            await AddAsync(site, new AddSuggestedCategoriesRequest(["spring", "spring"])),
            "slugs",
            PostTermMessages.ChooseEachOnce);
        AssertField(
            await AddAsync(site, new AddSuggestedCategoriesRequest([.. Enumerable.Range(0, PostTermMessages.MaxSuggestionsAtOnce + 1).Select(i => $"shelf-{i}")])),
            "slugs",
            PostTermMessages.TooManyCategories);
        Assert.Empty(await RowsAsync(site));
    }

    // A list with no size asked for answers the default page and a cursor to carry on with.
    [Fact]
    public async Task A_list_with_no_size_answers_fifty_words_and_a_cursor()
    {
        var site = await SiteAsync("ptf-default-page");
        await _harness.ChangeAsync(site, db =>
        {
            foreach (var i in Enumerable.Range(0, PostTermLimits.DefaultPageSize + 1))
            {
                db.Add(new PostTerm
                {
                    Id = new PostTermId(Guid.NewGuid()),
                    Kind = PostTermKind.Tag,
                    Name = $"Tag {i:D3}",
                    Slug = $"tag-{i:D3}",
                    CreatedAt = PostRows.Created,
                    UpdatedAt = PostRows.Created,
                });
            }
        });

        var page = Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(null, null)));

        Assert.Equal(PostTermLimits.DefaultPageSize, page.Items.Count);
        Assert.NotNull(page.NextCursor);
        var last = Succeeded(await ListAsync(site, PostTermKind.Tag, new ListPostTermsRequest(null, page.NextCursor)));
        Assert.Equal("Tag 050", Assert.Single(last.Items).Name);
        Assert.Null(last.NextCursor);
    }

    // A cursor naming a position past the last word - the word it named was removed, or the list shrank - answers an empty
    // page rather than starting again or throwing.
    [Fact]
    public async Task A_cursor_past_the_last_word_is_an_empty_page()
    {
        var site = await SiteAsync("ptf-page-past");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        var page = Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(1, null)));
        Assert.Null(page.NextCursor);

        // A cursor made for a word that is then removed still only names a position.
        var cursor = PostTermCursor.After(new PostTermPosition(made.Name, new PostTermId(made.Id)));
        Succeeded(await DeleteAsync(site, PostTermKind.Category, new PostTermId(made.Id)));

        var after = Succeeded(await ListAsync(site, PostTermKind.Category, new ListPostTermsRequest(null, cursor)));
        Assert.Empty(after.Items);
        Assert.Null(after.NextCursor);
    }

    // A cancelled call leaves nothing: no row, and nothing staged that a later save in the same scope could carry out.
    [Fact]
    public async Task A_cancelled_call_leaves_nothing_staged_and_nothing_saved()
    {
        var site = await SiteAsync("ptf-cancel");
        var made = Succeeded(await CreateAsync(site, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await using var scope = _harness.In(site);
        var facade = scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.CreateAsync(
            PostTermKind.Category,
            new CreatePostTermRequest("Breads", null, null),
            cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.UpdateAsync(
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Puddings", null, null),
            cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.DeleteAsync(
            PostTermKind.Category,
            new PostTermId(made.Id),
            cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => facade.AddSuggestedCategoriesAsync(
            new AddSuggestedCategoriesRequest(["spring"]),
            cancelled.Token));

        var rows = await RowsAsync(site);
        Assert.Equal(["Desserts"], rows.Select(t => t.Name));
        Assert.Equal("desserts", Assert.Single(rows).Slug);

        // And nothing staged is left in the scope's context, which a later save there would otherwise carry out.
        Assert.DoesNotContain(
            Db(scope).ChangeTracker.Entries<PostTerm>(),
            e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
    }

    // Arranging a site's shelves is neither an operator action nor a side effect that must survive a crash, so nothing is
    // audited and nothing is queued (the facade says so; this holds it to it).
    [Fact]
    public async Task No_change_to_a_shelf_is_audited_or_queued()
    {
        var world = await _harness.SeedAsync("ptf-quiet");
        var made = Succeeded(await CreateAsync(world.A.Id, PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null)));
        Succeeded(await UpdateAsync(
            world.A.Id,
            PostTermKind.Category,
            new PostTermId(made.Id),
            new UpdatePostTermRequest(made.Version, "Puddings", null, null)));
        Succeeded(await AddAsync(world.A.Id, new AddSuggestedCategoriesRequest(["spring"])));
        Succeeded(await DeleteAsync(world.A.Id, PostTermKind.Category, new PostTermId(made.Id)));

        await using var scope = _harness.Scope();
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        Guid?[] sites = [world.A.Id.Value, world.B.Id.Value];
        Assert.Equal(0, await db.Set<AuditEntry>().CountAsync(e => sites.Contains(e.SiteId)));
        Assert.Equal(0, await db.Set<OutboxMessage>().CountAsync(m => sites.Contains(m.SiteId)));
    }

    // Every call reads site-owned rows, so with no site entered each throws rather than reaching another site's words
    // (tenancy.md rule 2).
    [Fact]
    public async Task Every_call_with_no_site_throws()
    {
        await _harness.SeedAsync("ptf-nosite");
        await using var scope = _harness.Scope();
        var facade = scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();
        var id = new PostTermId(Guid.NewGuid());
        var version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

        await Assert.ThrowsAnyAsync<Exception>(() => facade.ListAsync(PostTermKind.Category, new ListPostTermsRequest(null, null), default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.GetAsync(PostTermKind.Category, id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.CreateAsync(PostTermKind.Category, new CreatePostTermRequest("Desserts", null, null), default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.UpdateAsync(PostTermKind.Category, id, new UpdatePostTermRequest(version, "Desserts", null, null), default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.DeleteAsync(PostTermKind.Category, id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.GetCategorySuggestionsAsync(default));
        await Assert.ThrowsAnyAsync<Exception>(() => facade.AddSuggestedCategoriesAsync(new AddSuggestedCategoriesRequest(["spring"]), default));
    }

    // The blogger's own wording, in the shapes a careless store would bend: whatever is stored comes back exactly, and
    // what the table would refuse is refused in plain language first.
    [Fact]
    public async Task The_wording_corpus_is_stored_exactly_or_refused_in_plain_language()
    {
        var site = await SiteAsync("ptf-wording");
        var taken = new HashSet<string>(StringComparer.Ordinal);

        foreach (var word in RecipeSchemaTests.Wording)
        {
            var answer = await CreateAsync(site, PostTermKind.Tag, new CreatePostTermRequest(word, null, null));
            if (word.Length > PostTermLimits.MaxNameLength || !BlockText.IsWellFormed(word))
            {
                Assert.False(answer.IsSuccess, word);
                continue;
            }

            if (!PostTermSlugs.TryDerive(word, out var slug) || !taken.Add(slug))
            {
                Assert.False(answer.IsSuccess, word);
                continue;
            }

            var made = Succeeded(answer);
            Assert.Equal(word, made.Name);
            Assert.Equal(word, (await RowAsync(site, new PostTermId(made.Id))).Name);
        }
    }

    private async Task<SiteId> SiteAsync(string prefix) => (await _harness.SeedAsync(prefix)).A.Id;

    private async Task<Result<PostTermPage>> ListAsync(SiteId site, PostTermKind kind, ListPostTermsRequest request)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).ListAsync(kind, request, CancellationToken.None);
    }

    private async Task<Result<PostTermDetail>> GetAsync(SiteId site, PostTermKind kind, PostTermId term)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).GetAsync(kind, term, CancellationToken.None);
    }

    private async Task<Result<PostTermDetail>> CreateAsync(SiteId site, PostTermKind kind, CreatePostTermRequest request)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).CreateAsync(kind, request, CancellationToken.None);
    }

    private async Task<Result<PostTermDetail>> UpdateAsync(
        SiteId site,
        PostTermKind kind,
        PostTermId term,
        UpdatePostTermRequest request)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).UpdateAsync(kind, term, request, CancellationToken.None);
    }

    private async Task<Result<PostTermRemoved>> DeleteAsync(SiteId site, PostTermKind kind, PostTermId term)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).DeleteAsync(kind, term, CancellationToken.None);
    }

    private async Task<Result<PostCategorySuggestions>> SuggestionsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).GetCategorySuggestionsAsync(CancellationToken.None);
    }

    private async Task<Result<PostCategoriesAdded>> AddAsync(SiteId site, AddSuggestedCategoriesRequest request)
    {
        await using var scope = _harness.In(site);
        return await Facade(scope).AddSuggestedCategoriesAsync(request, CancellationToken.None);
    }

    // Posts filed under a word, as PP5.6's save will write them.
    private async Task<IReadOnlyList<PostId>> FilePostsAsync(SiteId site, PostTermId term, int count)
    {
        var posts = Enumerable.Range(0, count).Select(i => PostRows.NewDraft($"filed-{term.Value:N}-{i}")).ToList();
        await _harness.ChangeAsync(site, db =>
        {
            foreach (var (post, position) in posts.Select((p, i) => (p, i)))
            {
                db.Add(post);
                db.Add(new PostTermLink { PostId = post.Id, PostTermId = term, Position = position });
            }
        });
        return [.. posts.Select(p => p.Id)];
    }

    private async Task<PostTerm> RowAsync(SiteId site, PostTermId term)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Id == term);
    }

    private async Task<IReadOnlyList<PostTerm>> RowsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTerm>().AsNoTracking().OrderBy(t => t.Name).ToListAsync();
    }

    private async Task<int> LinkCountAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTermLink>().CountAsync();
    }

    private async Task<IReadOnlyList<PostId>> PostIdsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().Select(p => p.Id).ToListAsync();
    }

    private async Task<int> PostCountAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().CountAsync();
    }

    private static IPostTermsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {result.Error.Title}");
        return result.Value;
    }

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
