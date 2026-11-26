using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.5: a category, a tag, and how a post is filed under one are site-owned, in the two-site world (tenancy.md,
// "Two-site test"; the PP5.3 hand-off). They owe the floor - the filter, the stamp, and the tokens hold through each set -
// and their own paths owe the rest: every read sees only the entered site's words; B's post cannot be filed under A's
// category or tag, by id and past EF Core alike; two sites may hold the very same address and the very same ids and each
// finds only its own; and through the facade A's word is answered to B exactly as a word that never existed, with A's row
// untouched afterwards. The routes are PostTermsApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostTermsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int ForeignKeyViolation = 547;

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_term_is_isolated()
    {
        var world = await _harness.SeedAsync("ptt-iso");

        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<PostTerm>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var term = Term("Desserts", "desserts");
                db.Add(term);
                return Task.FromResult(term);
            },
            set => set.SetProperty(t => t.Name, "Changed"),
            t => t.Name = "Changed");
    }

    [Fact]
    public async Task A_filing_is_isolated()
    {
        var world = await _harness.SeedAsync("ptt-link-iso");

        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<PostTermLink>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewDraft($"filed-{Guid.NewGuid():N}");
                var term = Term("Desserts", $"desserts-{Guid.NewGuid():N}"[..40]);
                db.Add(post);
                db.Add(term);
                var link = new PostTermLink { PostId = post.Id, PostTermId = term.Id, Position = 0 };
                db.Add(link);
                return Task.FromResult(link);
            },
            set => set.SetProperty(l => l.Position, 7),
            l => l.Position = 7);
    }

    // Every read the repository makes, with both sites holding a word: working as A it reads A's and never B's.
    [Fact]
    public async Task Every_read_sees_only_the_entered_sites_words()
    {
        var world = await _harness.SeedAsync("ptt-reads");
        var ids = new List<PostTermId>();

        await TwoSiteChecks.AssertReadPathIsolatedAsync<PostTerm>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var term = Term("Desserts", "desserts");
                db.Add(term);
                ids.Add(term.Id);
                return Task.FromResult(term);
            },
            async services =>
            {
                var repository = services.GetRequiredService<PostTermRepository>();
                var keys = new List<object?[]>();
                foreach (var id in ids)
                {
                    if (await repository.FindAsync(PostTermKind.Category, id, CancellationToken.None) is { } found)
                    {
                        keys.Add([found.SiteId, found.Id]);
                    }

                    if (await repository.FindTrackedAsync(PostTermKind.Category, id, CancellationToken.None) is { } tracked)
                    {
                        keys.Add([tracked.SiteId, tracked.Id]);
                    }
                }

                foreach (var listed in await repository.ListPageAsync(PostTermKind.Category, null, 50, CancellationToken.None))
                {
                    keys.Add([listed.SiteId, listed.Id]);
                }

                // And the same page read from a cursor, whose position both sites' words share.
                var page = await repository.ListPageAsync(
                    PostTermKind.Category,
                    new PostTermPosition("Desserta", new PostTermId(Guid.Empty)),
                    50,
                    CancellationToken.None);
                foreach (var listed in page)
                {
                    keys.Add([listed.SiteId, listed.Id]);
                }

                return keys;
            });
    }

    // The reads that answer about an address rather than with a row: another site's word never makes an address look
    // taken, and never shows up as held in the starter offer.
    [Fact]
    public async Task Another_sites_address_is_never_taken_or_held_here()
    {
        var world = await _harness.SeedAsync("ptt-slugs");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(Term("Desserts", "dessert")));

        await using var scope = _harness.In(world.A.Id);
        var repository = scope.ServiceProvider.GetRequiredService<PostTermRepository>();

        Assert.False(await repository.SlugHeldAsync(PostTermKind.Category, "dessert", null, CancellationToken.None));
        Assert.Empty(await repository.HeldSlugsAsync(PostTermKind.Category, ["dessert", "winter"], CancellationToken.None));

        // And with A holding it too, only A's own row answers.
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Term("Puddings", "dessert")));
        Assert.True(await repository.SlugHeldAsync(PostTermKind.Category, "dessert", null, CancellationToken.None));
        Assert.Equal(["dessert"], await repository.HeldSlugsAsync(PostTermKind.Category, ["dessert", "winter"], CancellationToken.None));
    }

    // How many posts carry a word is counted on the entered site alone, so a removal on A never reports B's filings.
    [Fact]
    public async Task The_count_of_filed_posts_never_crosses_sites()
    {
        var world = await _harness.SeedAsync("ptt-count");
        var id = new PostTermId(Guid.NewGuid());
        await FileAsync(world.A.Id, id, 1);
        await FileAsync(world.B.Id, id, 3);

        await using var scope = _harness.In(world.A.Id);
        var count = await scope.ServiceProvider.GetRequiredService<PostTermRepository>()
            .CountPostsAsync(id, CancellationToken.None);

        Assert.Equal(1, count);
    }

    // The PP5.3 hand-off's own test: B's post cannot be filed under A's category or tag, by id. The key names both sides by
    // site, so the database itself refuses it - through EF Core, and past EF Core in raw SQL.
    [Fact]
    public async Task Bs_post_cannot_be_filed_under_As_category_or_tag()
    {
        var world = await _harness.SeedAsync("ptt-cross");
        var category = Term("Desserts", "desserts");
        var tag = Term("Quick", "quick", PostTermKind.Tag);
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(category, tag));
        var post = PostRows.NewDraft("filed");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(post));

        foreach (var term in new[] { category.Id, tag.Id })
        {
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
                world.B.Id,
                db => db.Add(new PostTermLink { PostId = post.Id, PostTermId = term })));
            Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(refused.InnerException).Number);

            await using var scope = _harness.Scope();
            var raw = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
                "INSERT INTO [PostTermLinks] ([SiteId], [PostId], [PostTermId], [Position]) VALUES (@site, @post, @term, 0)",
                new SqlParameter("@site", world.B.Id.Value),
                new SqlParameter("@post", post.Id.Value),
                new SqlParameter("@term", term.Value)));
            Assert.Equal(ForeignKeyViolation, raw.Number);
        }

        await using var read = _harness.In(world.B.Id);
        Assert.Empty(await Db(read).Set<PostTermLink>().ToListAsync());
    }

    // The other way round, too: A's post cannot be filed under B's word by naming A's site on the row.
    [Fact]
    public async Task A_filing_can_never_name_a_word_of_another_site()
    {
        var world = await _harness.SeedAsync("ptt-cross-back");
        var onB = Term("Desserts", "desserts");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(onB));
        var post = PostRows.NewDraft("filed");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(new PostTermLink { PostId = post.Id, PostTermId = onB.Id })));

        Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(refused.InnerException).Number);
    }

    // An address is unique on its site, not across the platform: B may hold the address A holds, and each site finds only
    // its own word by it.
    [Fact]
    public async Task Two_sites_may_hold_the_same_address_and_each_finds_only_its_own()
    {
        var world = await _harness.SeedAsync("ptt-same-slug");
        var a = Term("Desserts", "desserts");
        var b = Term("B's desserts", "desserts");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        await using (var scope = _harness.In(world.A.Id))
        {
            var found = await Db(scope).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Slug == "desserts");
            Assert.Equal((a.Id, world.A.Id, "Desserts"), (found.Id, found.SiteId, found.Name));
        }

        await using (var scope = _harness.In(world.B.Id))
        {
            var found = await Db(scope).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Slug == "desserts");
            Assert.Equal((b.Id, world.B.Id, "B's desserts"), (found.Id, found.SiteId, found.Name));
        }
    }

    // Through the facade: A's word is answered to B exactly as a word that never existed, on every call that names one,
    // and A's row is untouched afterwards.
    [Fact]
    public async Task As_word_is_answered_to_B_as_one_that_never_existed()
    {
        var world = await _harness.SeedAsync("ptt-facade");
        var onA = Term("Desserts", "desserts", PostTermKind.Category, "A's own.");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(onA));
        var unknown = new PostTermId(Guid.NewGuid());
        var version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

        await using (var scope = _harness.In(world.B.Id))
        {
            var facade = scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();
            foreach (var id in new[] { onA.Id, unknown })
            {
                Assert.Equal(PostErrors.CategoryNotFound, (await facade.GetAsync(PostTermKind.Category, id, default)).Error);
                Assert.Equal(
                    PostErrors.CategoryNotFound,
                    (await facade.UpdateAsync(PostTermKind.Category, id, new UpdatePostTermRequest(version, "Mine now", null, null), default)).Error);
                Assert.Equal(PostErrors.CategoryNotFound, (await facade.DeleteAsync(PostTermKind.Category, id, default)).Error);
                Assert.Equal(PostErrors.TagNotFound, (await facade.GetAsync(PostTermKind.Tag, id, default)).Error);
            }

            // B's list and its starter offer hold nothing of A's, so neither tells B that A's word is there.
            Assert.Empty((await facade.ListAsync(PostTermKind.Category, new ListPostTermsRequest(null, null), default)).Value!.Items);
            Assert.DoesNotContain(
                (await facade.GetCategorySuggestionsAsync(default)).Value!.Groups.SelectMany(g => g.Items),
                i => i.Held);
        }

        await using var read = _harness.In(world.A.Id);
        var still = await Db(read).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Id == onA.Id);
        Assert.Equal(
            ("Desserts", "desserts", "A's own.", Convert.ToHexString(onA.Version)),
            (still.Name, still.Slug, still.Description, Convert.ToHexString(still.Version)));
    }

    // Two sites holding the very same ids: a change through B's facade reaches B's own word alone, and A's twin is left
    // exactly as it was.
    [Fact]
    public async Task A_change_on_one_site_never_reaches_the_twin_with_the_same_id()
    {
        var world = await _harness.SeedAsync("ptt-twin");
        var id = new PostTermId(Guid.NewGuid());
        var a = Term("Desserts", "desserts", PostTermKind.Category, "A's own.", id);
        var b = Term("Desserts", "desserts", PostTermKind.Category, "B's own.", id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        await using (var scope = _harness.In(world.B.Id))
        {
            var facade = scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();
            var changed = await facade.UpdateAsync(
                PostTermKind.Category,
                id,
                new UpdatePostTermRequest(PostVersion.Write(b.Version), "B's puddings", null, null),
                default);
            Assert.True(changed.IsSuccess);
            Assert.Equal(0, (await facade.DeleteAsync(PostTermKind.Category, id, default)).Value!.PostsAffected);
        }

        await using var read = _harness.In(world.A.Id);
        var still = await Db(read).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Id == id);
        Assert.Equal(
            ("Desserts", "A's own.", Convert.ToHexString(a.Version)),
            (still.Name, still.Description, Convert.ToHexString(still.Version)));
    }

    // Adding the starter categories on one site adds them to that site alone, and asking on the other still has nothing
    // held.
    [Fact]
    public async Task The_starter_categories_are_added_to_the_entered_site_alone()
    {
        var world = await _harness.SeedAsync("ptt-starter");

        await using (var scope = _harness.In(world.B.Id))
        {
            var added = await scope.ServiceProvider.GetRequiredService<IPostTermsFacade>()
                .AddSuggestedCategoriesAsync(new AddSuggestedCategoriesRequest(["spring", "dessert"]), default);
            Assert.Equal(["dessert", "spring"], added.Value!.Added.Select(a => a.Slug).Order(StringComparer.Ordinal));
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            var facade = scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();
            Assert.Empty((await facade.ListAsync(PostTermKind.Category, new ListPostTermsRequest(null, null), default)).Value!.Items);
            Assert.DoesNotContain(
                (await facade.GetCategorySuggestionsAsync(default)).Value!.Groups.SelectMany(g => g.Items),
                i => i.Held);

            // So A may take the very same addresses, which is the point of a per-site offer.
            var added = await facade.AddSuggestedCategoriesAsync(new AddSuggestedCategoriesRequest(["spring", "dessert"]), default);
            Assert.Equal(["dessert", "spring"], added.Value!.Added.Select(a => a.Slug).Order(StringComparer.Ordinal));
        }
    }

    private async Task FileAsync(SiteId site, PostTermId term, int posts)
    {
        await _harness.ChangeAsync(site, db =>
        {
            db.Add(Term("Desserts", "desserts", PostTermKind.Category, null, term));
            foreach (var i in Enumerable.Range(0, posts))
            {
                var post = PostRows.NewDraft($"filed-{i}");
                db.Add(post);
                db.Add(new PostTermLink { PostId = post.Id, PostTermId = term, Position = i });
            }
        });
    }

    private static PostTerm Term(
        string name,
        string slug,
        PostTermKind kind = PostTermKind.Category,
        string? description = null,
        PostTermId? id = null) =>
        new()
        {
            Id = id ?? new PostTermId(Guid.NewGuid()),
            Kind = kind,
            Name = name,
            Slug = slug,
            Description = description,
            CreatedAt = PostRows.Created,
            UpdatedAt = PostRows.Created,
        };

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
