using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.3: a post is site-owned (PP-D06), in the two-site world (tenancy.md, "Two-site test"). The table owes the floor - the
// filter, the stamp, and the token hold through its set - and what its keys add: two sites may hold the very same post id
// and the very same slug, and a write on one never reaches the other's. No route or repository reads the table yet; the
// facade's own read paths and refusals (PP5.6) are here too; the routes' are PostsApiTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_post_is_isolated()
    {
        var world = await _harness.SeedAsync("pst-iso");
        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<Post>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost();
                db.Add(post);
                return Task.FromResult(post);
            },
            set => set.SetProperty(p => p.Title, "Changed"),
            p => p.Title = "Changed");
    }

    // A slug is unique on its site, not across the platform: B may hold the slug A holds, and each site finds only its own
    // post by it (POST-007's /{slug}/ is the reader's host plus the slug).
    [Fact]
    public async Task Two_sites_may_hold_the_same_slug_and_each_finds_only_its_own()
    {
        var world = await _harness.SeedAsync("pst-same-slug");
        var a = PostRows.NewPost(slug: "lemon-tart");
        var b = PostRows.NewPost(slug: "lemon-tart");
        b.Title = "B's lemon tart";
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        await using (var scope = _harness.In(world.A.Id))
        {
            var found = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Slug == "lemon-tart");
            Assert.Equal((a.Id, world.A.Id, "Lemon tart"), (found.Id, found.SiteId, found.Title));
        }

        await using (var scope = _harness.In(world.B.Id))
        {
            var found = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Slug == "lemon-tart");
            Assert.Equal((b.Id, world.B.Id, "B's lemon tart"), (found.Id, found.SiteId, found.Title));
        }
    }

    // The key leads with the site, so two sites may hold a post under the very same id and slug. Deleting A's leaves B's
    // exactly as it was written.
    [Fact]
    public async Task Deleting_a_post_on_one_site_leaves_the_other_sites_post_with_the_same_id()
    {
        var world = await _harness.SeedAsync("pst-same-id");
        var id = new PostId(Guid.NewGuid());
        var b = PostRows.NewPost(id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(PostRows.NewPost(id)));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));

        await using (var scope = _harness.In(world.A.Id))
        {
            Assert.Equal(1, await Db(scope).Set<Post>().Where(p => p.Id == id).ExecuteDeleteAsync());
            Assert.False(await Db(scope).Set<Post>().AnyAsync(p => p.Id == id));
        }

        await using (var scope = _harness.In(world.B.Id))
        {
            var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == id);
            Assert.Equal((world.B.Id, b.Title, b.Slug, b.Body), (read.SiteId, read.Title, read.Slug, read.Body));
        }
    }

    // Working as B, a bulk change or delete by the slug both sites share reaches B's own post alone, and one by an id only A
    // has reaches nothing.
    [Fact]
    public async Task A_bulk_write_by_a_shared_slug_reaches_only_the_entered_site()
    {
        var world = await _harness.SeedAsync("pst-bulk");
        var a = PostRows.NewPost(slug: "shared");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(a));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(PostRows.NewPost(slug: "shared")));

        await using (var scope = _harness.In(world.B.Id))
        {
            var db = Db(scope);
            Assert.Equal(1, await db.Set<Post>().Where(p => p.Slug == "shared").ExecuteUpdateAsync(s => s.SetProperty(p => p.Title, "B's")));
            Assert.Equal(0, await db.Set<Post>().Where(p => p.Id == a.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Title, "B's")));
            Assert.Equal(0, await db.Set<Post>().Where(p => p.Id == a.Id).ExecuteDeleteAsync());
            Assert.Equal(1, await db.Set<Post>().Where(p => p.Slug == "shared").ExecuteDeleteAsync());
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == a.Id);
            Assert.Equal(("Lemon tart", "shared"), (read.Title, read.Slug));
        }
    }

    // PP5.6: every read the post routes make, each proved to answer about the entered site's post and never the other's.
    // The set checks above cannot see these: they are raw queries, projections, and joins of their own.
    [Fact]
    public async Task Every_read_a_post_route_makes_is_isolated()
    {
        var world = await _harness.SeedAsync("pst-reads");

        // The locked read, which every save decides by, and the unlocked one a read of a post uses.
        await AssertReadAsync(world, async (id, services) =>
            await services.GetRequiredService<PostRepository>().FindLockedAsync(id, default) is { } locked
                ? [Key(locked)]
                : []);
        await AssertReadAsync(world, async (id, services) =>
            await services.GetRequiredService<PostRepository>().FindAsync(id, default) is { } found
                ? [Key(found)]
                : []);

        // The list's page, by seek and from the start alike.
        await AssertReadAsync(world, async (_, services) =>
        {
            var page = await services.GetRequiredService<PostRepository>()
                .ListPageAsync(PostListFilter.All, null, null, 100, default);
            return [.. page.Select(ListedKey)];
        });
        await AssertReadAsync(world, async (_, services) =>
        {
            var page = await services.GetRequiredService<PostRepository>().ListPageAsync(
                PostListFilter.All,
                null,
                new PostListPosition(PostRows.Published.AddYears(1), new PostId(Guid.Empty)),
                100,
                default);
            return [.. page.Select(ListedKey)];
        });
    }

    // PP5's audit: each way of narrowing the list is its own read path - a LIKE under a collation, and equality on the status,
    // the review state, and the author - over the set and over the raw seek a cursor makes. B holds a look-alike post with
    // the same id, title, status, review, and author, so every filter, alone and together, with a cursor and without, finds
    // A's post and never B's.
    [Theory]
    [InlineData("lemon", null, null, false, false, false)]
    [InlineData("LEMON TART", null, null, false, false, true)]
    [InlineData(null, PostStatus.Published, null, false, false, false)]
    [InlineData(null, PostStatus.Published, null, false, false, true)]
    [InlineData(null, null, PostReviewState.Submitted, false, false, false)]
    [InlineData(null, null, PostReviewState.Submitted, false, false, true)]
    [InlineData(null, null, null, true, false, false)]
    [InlineData(null, null, null, true, false, true)]
    [InlineData(null, null, null, false, true, false)]
    [InlineData(null, null, null, false, true, true)]
    [InlineData("tart", PostStatus.Published, PostReviewState.Submitted, true, false, false)]
    [InlineData("tart", PostStatus.Published, PostReviewState.Submitted, true, false, true)]
    public async Task Each_list_filter_sees_only_the_entered_sites_posts(
        string? search,
        PostStatus? status,
        PostReviewState? review,
        bool onlyAuthor,
        bool deleted,
        bool withCursor)
    {
        var world = await _harness.SeedAsync("pst-filter");
        var id = new PostId(Guid.NewGuid());
        var author = new Domain.Modules.Accounts.Contracts.AccountId(Guid.NewGuid());
        await TwoSiteChecks.AssertReadPathIsolatedAsync<Post>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = deleted ? PostRows.NewDraft("pst-filter") : PostRows.NewPost(id, "pst-filter");
                post.AuthorAccountId = author;
                if (deleted)
                {
                    post.DeletedAt = PostRows.Published;
                }
                else
                {
                    post.ReviewState = PostReviewState.Submitted;
                    post.ReviewChangedAt = PostRows.Published;
                }

                db.Add(post);
                return Task.FromResult(post);
            },
            async services =>
            {
                var filter = PostListFilter.From(new ListPostsQuery(null, null, deleted, status, null, search, review));
                PostListPosition? after = withCursor
                    ? new(PostRows.Published.AddYears(1), new PostId(Guid.Empty))
                    : null;
                var page = await services.GetRequiredService<PostRepository>()
                    .ListPageAsync(filter, onlyAuthor ? author : null, after, 100, default);
                return [.. page.Select(ListedKey)];
            });
    }

    // An address is held per site, so B holding one never makes it taken for A, and the derived-address search answers
    // only about the entered site.
    [Fact]
    public async Task An_address_another_site_holds_is_free_here()
    {
        var world = await _harness.SeedAsync("pst-slug-free");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(PostRows.NewDraft("pst-held")));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(PostRows.NewDraft("pst-ours")));

        await using var scope = _harness.In(world.A.Id);
        var repository = scope.ServiceProvider.GetRequiredService<PostRepository>();

        // Both legs in one test: the site's own address is reported held, so a read that always answered "free" fails
        // here, and the other site's is free whatever that site holds.
        Assert.True(await repository.SlugHeldAsync("pst-ours", null, default));
        Assert.Equal(["pst-ours"], await repository.HeldSlugsAsync(["pst-ours", "pst-held"], default));
        Assert.False(await repository.SlugHeldAsync("pst-held", null, default));
        Assert.Empty(await repository.HeldSlugsAsync(["pst-held"], default));
    }

    // With no site entered every one of the reads a post route makes throws rather than answering about some site or
    // none - and an address read that answered "free" instead would let a save take an address another site holds
    // (tenancy.md rule 2: with no site, a site-owned query throws).
    [Fact]
    public async Task Every_read_a_post_route_makes_throws_with_no_site()
    {
        var world = await _harness.SeedAsync("pst-nosite");
        var post = PostRows.NewDraft("pst-nosite");
        var term = NewTerm("Nosite");
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(term);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id, Position = 0 });
        });

        await using var scope = _harness.Scope();
        var posts = scope.ServiceProvider.GetRequiredService<PostRepository>();
        var terms = scope.ServiceProvider.GetRequiredService<PostTermRepository>();
        var redirects = scope.ServiceProvider.GetRequiredService<PostRedirectRepository>();

        await Assert.ThrowsAnyAsync<Exception>(() => posts.FindLockedAsync(post.Id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => posts.FindAsync(post.Id, default));
        await Assert.ThrowsAnyAsync<Exception>(() => posts.SlugHeldAsync("pst-nosite", null, default));
        await Assert.ThrowsAnyAsync<Exception>(() => posts.HeldSlugsAsync(["pst-nosite"], default));
        await Assert.ThrowsAnyAsync<Exception>(() => posts.ListPageAsync(PostListFilter.All, null, null, 10, default));
        await Assert.ThrowsAnyAsync<Exception>(() => terms.HeldIdsAsync(PostTermKind.Category, [term.Id], default));
        await Assert.ThrowsAnyAsync<Exception>(() => terms.FiledUnderAsync(post.Id, PostTermKind.Category, default));
        await Assert.ThrowsAnyAsync<Exception>(() => terms.FilingAsync(post.Id, default));

        // The redirects a derived address and a put-back (PP5.21) pass over: with no site, an answer of "free" would
        // land a post where another site's readers are being sent.
        await Assert.ThrowsAnyAsync<Exception>(() => redirects.HeldFromSlugsAsync(["pst-nosite"], default));
        await Assert.ThrowsAnyAsync<Exception>(() => redirects.ForPostAsync(post.Id, default));
    }

    // The one question Posts asks Sites about somebody else (PP5.6): it takes no site, so it can only ever answer about
    // the site the request entered - and with none entered it throws rather than answering false, which would quietly
    // refuse a legitimate byline.
    [Fact]
    public async Task Asking_whether_an_account_writes_here_needs_a_site()
    {
        var world = await _harness.SeedAsync("pst-member");

        await using (var entered = _harness.In(world.A.Id))
        {
            var memberships = entered.ServiceProvider.GetRequiredService<ISiteMembershipFacade>();
            Assert.True(await memberships.IsActiveMemberAsync(world.A.Author, default));

            // A member of the other site, one suspended here, and an account that is nobody: one answer.
            Assert.False(await memberships.IsActiveMemberAsync(world.B.Author, default));
            Assert.False(await memberships.IsActiveMemberAsync(world.A.Suspended, default));
            Assert.False(await memberships.IsActiveMemberAsync(world.Stranger, default));
        }

        await using var none = _harness.Scope();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => none.ServiceProvider.GetRequiredService<ISiteMembershipFacade>()
                .IsActiveMemberAsync(world.A.Author, default));
    }

    // A post in B's trash is in nobody's list here, and a deleted post of A's own is only in A's trash.
    [Fact]
    public async Task The_trash_is_its_own_sites()
    {
        var world = await _harness.SeedAsync("pst-trash");
        var theirs = PostRows.NewDraft("pst-trash-b");
        theirs.DeletedAt = PostRows.Published;
        var ours = PostRows.NewDraft("pst-trash-a");
        ours.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.B.Id, db => db.Add(theirs));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(ours));

        await using var scope = _harness.In(world.A.Id);
        var repository = scope.ServiceProvider.GetRequiredService<PostRepository>();
        var deleted = PostListFilter.From(new ListPostsQuery(null, null, true, null, null, null));

        var page = await repository.ListPageAsync(deleted, null, null, 100, default);

        Assert.Contains(page, p => p.Id == ours.Id);
        Assert.DoesNotContain(page, p => p.Id == theirs.Id);
    }

    // The words a post is filed under are read through the join, keyed by site on both sides: a word of B's is never one
    // of A's post's, and an id of B's is never held here (PP5.5's rows, PP5.6's reads).
    [Fact]
    public async Task The_words_a_post_is_filed_under_are_its_own_sites()
    {
        var world = await _harness.SeedAsync("pst-filing");
        var post = PostRows.NewDraft("pst-filing");
        var ours = NewTerm("Ours");
        var theirs = NewTerm("Theirs");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(theirs));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(ours);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = ours.Id, Position = 0 });
        });

        await using var scope = _harness.In(world.A.Id);
        var repository = scope.ServiceProvider.GetRequiredService<PostTermRepository>();

        Assert.Equal(["Ours"], (await repository.FiledUnderAsync(post.Id, PostTermKind.Category, default)).Select(t => t.Name));
        Assert.Equal([ours.Id], await repository.HeldIdsAsync(PostTermKind.Category, [ours.Id, theirs.Id], default));
        Assert.Equal([ours.Id], (await repository.FilingAsync(post.Id, default)).Select(l => l.PostTermId));
    }

    // Twin ids on two sites: the same post id, filed under the same word id, and each site reads only its own rows.
    [Fact]
    public async Task Twin_ids_on_two_sites_are_read_apart()
    {
        var world = await _harness.SeedAsync("pst-twins");
        var id = new PostId(Guid.NewGuid());
        var term = new PostTermId(Guid.NewGuid());
        foreach (var site in new[] { world.A.Id, world.B.Id })
        {
            await _harness.ChangeAsync(site, db =>
            {
                var post = PostRows.NewDraft($"pst-twin-{site.Value:N}"[..20]);
                db.Add(new Post
                {
                    Id = id,
                    Title = site == world.A.Id ? "A's twin" : "B's twin",
                    Slug = $"pst-twin-{site.Value:N}"[..20],
                    CreatedAt = PostRows.Created,
                    UpdatedAt = PostRows.Created,
                });
                db.Add(new PostTerm
                {
                    Id = term,
                    Kind = PostTermKind.Category,
                    Name = "Twin",
                    Slug = "twin",
                    CreatedAt = PostRows.Created,
                    UpdatedAt = PostRows.Created,
                });
                db.Add(new PostTermLink { PostId = id, PostTermId = term, Position = 0 });
                _ = post;
            });
        }

        await using var scope = _harness.In(world.A.Id);
        var db = Db(scope);
        Assert.Equal("A's twin", (await db.Set<Post>().AsNoTracking().SingleAsync(p => p.Id == id)).Title);
        Assert.Equal(world.A.Id, (await db.Set<PostTermLink>().AsNoTracking().SingleAsync(l => l.PostId == id)).SiteId);
    }

    // The post's own key, as the two-site checks compare one: its site and its id, read from the row the path answered
    // with, so a path that answered about the other site's row would say so.
    private static object?[] Key(Post post) => [post.SiteId, post.Id];

    /// <inheritdoc cref="Key"/>
    private static object?[] ListedKey(PostListed post) => [post.SiteId, post.Id];

    // One post id on both sites, fresh for each read, so a read keyed by it has to be told apart by the site alone.
    private Task AssertReadAsync(
        TwoSiteWorld world,
        Func<PostId, IServiceProvider, Task<IReadOnlyCollection<object?[]>>> read)
    {
        var id = new PostId(Guid.NewGuid());
        return TwoSiteChecks.AssertReadPathIsolatedAsync<Post>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost(id, $"pst-read-{id.Value:N}"[..20]);
                db.Add(post);
                return Task.FromResult(post);
            },
            services => read(id, services));
    }

    private static PostTerm NewTerm(string name) => new()
    {
        Id = new PostTermId(Guid.NewGuid()),
        Kind = PostTermKind.Category,
        Name = name,
        Slug = name.ToLowerInvariant(),
        CreatedAt = PostRows.Created,
        UpdatedAt = PostRows.Created,
    };

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
