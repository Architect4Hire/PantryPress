using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.15: a redirect is site-owned (tenancy.md, "Two-site test"). The floor - the filter, the stamp, and the tokens hold
// through each set - and its own paths: the repository's reads see only the entered site's redirects; B's redirect cannot
// name A's post, by id and past EF Core alike; two sites whose posts share an id and an old address each keep their own
// redirect when each moves; and A's redirect never changes which addresses B's derived ones pass over. Publishing on B
// writes nothing on A.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRedirectsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int ForeignKeyViolation = 547;

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            domainServices: services => services.AddSingleton<IAccountPublishingEligibility>(_confirmed));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_redirect_is_isolated()
    {
        var world = await _harness.SeedAsync("prt-iso");

        await TwoSiteChecks.AssertSiteOwnedIsolatedAsync<PostRedirect>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewDraft($"prt-{Guid.NewGuid():N}");
                db.Add(post);
                var redirect = Redirect(post.Id, "prt-old");
                db.Add(redirect);
                return Task.FromResult(redirect);
            },
            set => set.SetProperty(r => r.FromSlug, "prt-changed"),

            // Every property is set once, when the publish makes the row; a change is written through reflection, as a
            // caller passing off an edited row would.
            r => typeof(PostRedirect).GetProperty(nameof(PostRedirect.FromSlug))!.SetValue(r, "prt-changed"));
    }

    // Both reads the repository makes, with both sites holding a redirect: working as A it reads A's and never B's.
    [Fact]
    public async Task Every_read_sees_only_the_entered_sites_redirects()
    {
        var world = await _harness.SeedAsync("prt-reads");
        var posts = new List<PostId>();

        await TwoSiteChecks.AssertReadPathIsolatedAsync<PostRedirect>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewDraft($"prt-{Guid.NewGuid():N}");
                posts.Add(post.Id);
                db.Add(post);
                // A's row is made first, then B's: each leaves an address of its own, so a read that crossed sites shows.
                var redirect = Redirect(post.Id, posts.Count == 1 ? "prt-a-old" : "prt-b-old");
                db.Add(redirect);
                return Task.FromResult(redirect);
            },
            async provider =>
            {
                // Asked about both sites' posts, working as A: B's post's redirect is no redirect here.
                var repository = provider.GetRequiredService<PostRedirectRepository>();
                var found = new List<PostRedirect>();
                foreach (var post in posts)
                {
                    found.AddRange(await repository.ForPostAsync(post, default));
                }

                Assert.Equal(["prt-a-old"], await repository.HeldFromSlugsAsync(["prt-a-old", "prt-b-old", "prt-none"], default));
                return [.. found.Select(r => new object?[] { r.SiteId, r.Id })];
            });

        Assert.Equal(2, posts.Count);
    }

    // B cannot hang a redirect on A's post: refused by the composite key in the database, past EF Core's own checks.
    [Fact]
    public async Task A_redirect_cannot_name_another_sites_post()
    {
        var world = await _harness.SeedAsync("prt-fk");
        var post = PostRows.NewDraft("prt-fk");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.Scope();
        var error = await Assert.ThrowsAsync<SqlException>(() => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>()
            .Database.ExecuteSqlAsync(
                $"INSERT INTO [Redirects] ([Id], [SiteId], [FromSlug], [PostId], [CreatedAt]) VALUES ({Guid.NewGuid()}, {world.B.Id.Value}, {"prt-fk-old"}, {post.Id.Value}, {PostRows.Published})"));

        Assert.Equal(ForeignKeyViolation, error.Number);
        Assert.Contains("FK_Redirects_Posts_SiteId_PostId", error.Message, StringComparison.Ordinal);
    }

    // Twins: the same post id at the same address on both sites. B's move leaves B's redirect and touches nothing of A's;
    // A's move afterwards leaves A's own, each under its own site.
    [Fact]
    public async Task Twin_posts_moved_on_each_site_each_keep_their_own_redirect()
    {
        var world = await _harness.SeedAsync("prt-twins");
        _confirmed.Add(world.A.Owner);
        _confirmed.Add(world.B.Owner);
        var id = new PostId(Guid.NewGuid());
        await TwinAsync(world.A, id);
        await TwinAsync(world.B, id);
        Succeeded(await PublishAsync(world.A, id));
        Succeeded(await PublishAsync(world.B, id));

        await _harness.ChangeAsync(world.B.Id, db => db.Set<Post>().Single(p => p.Id == id).Slug = "prt-twin-b-new");
        Succeeded(await PublishAsync(world.B, id));

        Assert.Empty(await RedirectsAsync(world.A));
        Assert.Equal(
            [("prt-twin", id, world.B.Id)],
            (await RedirectsAsync(world.B)).Select(r => (r.FromSlug, r.PostId, r.SiteId)));
        Assert.Equal("prt-twin", (await PostAsync(world.A, id)).Slug);

        await _harness.ChangeAsync(world.A.Id, db => db.Set<Post>().Single(p => p.Id == id).Slug = "prt-twin-a-new");
        Succeeded(await PublishAsync(world.A, id));

        Assert.Equal([("prt-twin", world.A.Id)], (await RedirectsAsync(world.A)).Select(r => (r.FromSlug, r.SiteId)));
        Assert.Equal([("prt-twin", world.B.Id)], (await RedirectsAsync(world.B)).Select(r => (r.FromSlug, r.SiteId)));
    }

    // The removal path across sites: A's twin leaves x (a redirect from x on A); B's twin goes to x and back, which makes and
    // then takes away B's own redirect from x. A's redirect from x is never touched.
    [Fact]
    public async Task A_twin_taking_back_an_address_on_B_leaves_As_redirect_from_it()
    {
        var world = await _harness.SeedAsync("prt-back");
        _confirmed.Add(world.A.Owner);
        _confirmed.Add(world.B.Owner);
        var id = new PostId(Guid.NewGuid());
        await TwinAsync(world.A, id);
        await TwinAsync(world.B, id);
        Succeeded(await PublishAsync(world.A, id));
        await MoveAndPublishAsync(world.A, id, "prt-twin-y");

        Succeeded(await PublishAsync(world.B, id));
        await MoveAndPublishAsync(world.B, id, "prt-twin-y");
        await MoveAndPublishAsync(world.B, id, "prt-twin");
        await MoveAndPublishAsync(world.B, id, "prt-twin-y");
        var before = Assert.Single(await RedirectsAsync(world.A));

        await MoveAndPublishAsync(world.B, id, "prt-twin");

        var after = Assert.Single(await RedirectsAsync(world.A));
        Assert.Equal(
            (before.Id, "prt-twin", id, world.A.Id),
            (after.Id, after.FromSlug, after.PostId, after.SiteId));
        Assert.Equal(
            [("prt-twin-y", world.B.Id)],
            (await RedirectsAsync(world.B)).Select(r => (r.FromSlug, r.SiteId)));
    }

    // A derived address passes over the entered site's redirects alone: A's redirect from an address leaves it free on B.
    [Fact]
    public async Task Another_sites_redirect_never_moves_a_derived_address()
    {
        var world = await _harness.SeedAsync("prt-derive");
        var post = PostRows.NewDraft("prt-derive-moved");
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(Redirect(post.Id, "prt-derive-tart"));
        });

        var onB = Succeeded(await CreateAsync(world.B, PostRows.Content(title: "Prt derive tart", slug: null)));
        var onA = Succeeded(await CreateAsync(world.A, PostRows.Content(title: "Prt derive tart", slug: null)));

        Assert.Equal(("prt-derive-tart", "prt-derive-tart-2"), (onB.Slug, onA.Slug));
    }

    private static PostRedirect Redirect(PostId post, string from) => new()
    {
        Id = new PostRedirectId(Guid.NewGuid()),
        FromSlug = from,
        PostId = post,
        CreatedAt = PostRows.Published,
    };

    private async Task TwinAsync(SeededSite site, PostId id)
    {
        var post = PostRows.NewPost(id, slug: "prt-twin");
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
    }

    private async Task MoveAndPublishAsync(SeededSite site, PostId post, string slug)
    {
        await _harness.ChangeAsync(site.Id, db => db.Set<Post>().Single(p => p.Id == post).Slug = slug);
        Succeeded(await PublishAsync(site, post));
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<Result<PostPublished>> PublishAsync(SeededSite site, PostId post)
    {
        var version = (await PostAsync(site, post)).Version;
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, PostVersion.Write(version)), default);
    }

    private async Task<Result<PostDetail>> CreateAsync(SeededSite site, PostContent content)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().CreateAsync(site.Owner, site.Slug, content, default);
    }

    private async Task<Post> PostAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<List<PostRedirect>> RedirectsAsync(SeededSite site)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRedirect>()
            .AsNoTracking().OrderBy(r => r.FromSlug).ToListAsync();
    }
}
