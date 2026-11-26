using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.3: a post is site-owned (PP-D06), in the two-site world (tenancy.md, "Two-site test"). The table owes the floor - the
// filter, the stamp, and the token hold through its set - and what its keys add: two sites may hold the very same post id
// and the very same slug, and a write on one never reaches the other's. No route or repository reads the table yet; the
// facade's and routes' two-site tests come with PP5.6.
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

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
