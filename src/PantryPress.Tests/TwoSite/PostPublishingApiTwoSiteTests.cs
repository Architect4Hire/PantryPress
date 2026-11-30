using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.ApiService.Hosting;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;
using PantryPress.Tests.Recipes;

namespace PantryPress.Tests.TwoSite;

// PP5.14: publishing and taking down over ApiService in the two-site world (tenancy.md, "Two-site test"), with the real
// account check behind them. The other site's post is answered exactly as an unknown id on both routes; nobody outside a
// site reaches either; a publish needs the caller's own confirmed address; its build message carries the site it was made
// on; a key replays only its own answer, and a retry without one changes nothing; a card naming the other site's recipe
// freezes none of it; and the routes share an allowance of their own.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostPublishingApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    // The API's own JSON: camel-case names and kebab-case enums.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_other_sites_post_is_answered_as_an_unknown_one_on_both_routes()
    {
        var world = await _harness.SeedAsync("ppa-other");
        await ConfirmAsync(world.A.Owner);
        var onB = await CreateAsync(_harness, world.B, world.B.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        foreach (var route in new[] { "publish", "unpublish" })
        {
            using var theirs = await SendAsync(client, Route(world.A.Slug, onB.Id, route), onB.Version);
            using var nobodys = await SendAsync(client, Route(world.A.Slug, Guid.NewGuid(), route), onB.Version);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.B.Id, onB.Id)).Status);
        Assert.Empty(await MessagesAsync(onB.Id));
    }

    // Where the role alone would let it through: the shared account is an Author on A and wrote a post on B, which an
    // Author reaches when it is their own - only the site filter tells it apart, and it answers as an unknown id.
    [Fact]
    public async Task The_shared_accounts_own_post_on_the_other_site_is_unknown_here()
    {
        var world = await _harness.SeedAsync("ppa-own-other");
        await ConfirmAsync(world.Shared);
        var onB = await CreateAsync(_harness, world.B, world.Shared);
        using var shared = _harness.ClientFor(world.Shared);

        foreach (var route in new[] { "publish", "unpublish" })
        {
            using var theirs = await SendAsync(shared, Route(world.A.Slug, onB.Id, route), onB.Version);
            using var nobodys = await SendAsync(shared, Route(world.A.Slug, Guid.NewGuid(), route), onB.Version);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        var row = await RowAsync(world.B.Id, onB.Id);
        Assert.Equal((onB.Version, PostStatus.Draft), (VersionOf(row), row.Status));
    }

    // Twins: B holds a post with A's exact id, published. Publishing and taking down A's moves A's alone - its revision,
    // its status, and its messages, each carrying A - and B's twin is left exactly as it was, with no message of its own.
    [Fact]
    public async Task A_twin_post_with_the_same_id_is_never_moved_through_the_other_site()
    {
        var world = await _harness.SeedAsync("ppa-twin");
        await ConfirmAsync(world.A.Owner);
        var id = new PostId(Guid.NewGuid());
        var ours = PostRows.NewPost(id, "twin");
        ours.Status = PostStatus.Draft;
        ours.FirstPublishedAt = null;
        ours.AuthorAccountId = world.A.Owner;
        var theirs = PostRows.NewPost(id, "twin");
        theirs.AuthorAccountId = world.B.Owner;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(ours));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(theirs));
        var before = await RowAsync(world.B.Id, id.Value);
        using var client = _harness.ClientFor(world.A.Owner);

        var published = await PublishedAsync(await SendAsync(client, Route(world.A.Slug, id.Value, "publish"), VersionOf(await RowAsync(world.A.Id, id.Value))));
        using var down = await SendAsync(client, Route(world.A.Slug, id.Value, "unpublish"), published.Current.Version);

        Assert.Equal(HttpStatusCode.OK, down.StatusCode);
        Assert.Single(await PublishedRevisionsAsync(world.A.Id, id.Value));
        Assert.Empty(await PublishedRevisionsAsync(world.B.Id, id.Value));
        var after = await RowAsync(world.B.Id, id.Value);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(PostStatus.Published, after.Status);
        Assert.Equal(
            [PostPublishedMessage.OutboxType, PostUnpublishedMessage.OutboxType],
            (await MessagesAsync(id.Value, world.A.Id.Value)).Select(m => m.Type));
        Assert.Empty(await MessagesAsync(id.Value, world.B.Id.Value));
    }

    // PP5.15, over the route: twins at one address on both sites, both published. A's moved and materially changed post
    // leaves A's redirect and A's date alone; B's twin gains neither. Then B's route, asked about an id only A holds, is
    // the unknown post, and A's redirect and date stay as they were.
    [Fact]
    public async Task A_moved_twin_leaves_its_redirect_and_date_on_its_own_site_alone()
    {
        var world = await _harness.SeedAsync("ppa-redirect");
        await ConfirmAsync(world.A.Owner);
        await ConfirmAsync(world.B.Owner);
        var id = new PostId(Guid.NewGuid());
        foreach (var site in new[] { world.A, world.B })
        {
            var twin = PostRows.NewPost(id, "twin-at");
            twin.Status = PostStatus.Draft;
            twin.FirstPublishedAt = null;
            twin.AuthorAccountId = site.Owner;
            await _harness.ChangeAsync(site.Id, db => db.Add(twin));
            using var publisher = _harness.ClientFor(site.Owner);
            await PublishedAsync(await SendAsync(publisher, Route(site.Slug, id.Value, "publish"), VersionOf(await RowAsync(site.Id, id.Value))));
        }

        await _harness.ChangeAsync(world.A.Id, db =>
        {
            var row = db.Set<Post>().Single(p => p.Id == id);
            row.Slug = "twin-moved";
            row.Title = "Twin, rewritten";
        });
        using var client = _harness.ClientFor(world.A.Owner);
        var moved = await PublishedAsync(await SendAsync(client, Route(world.A.Slug, id.Value, "publish"), VersionOf(await RowAsync(world.A.Id, id.Value))));

        Assert.NotNull(moved.Current.UpdatedOn);
        Assert.Equal([("twin-at", world.A.Id)], (await RedirectsAsync(world.A.Id)).Select(r => (r.FromSlug, r.SiteId)));
        Assert.Empty(await RedirectsAsync(world.B.Id));
        var twinOnB = await RowAsync(world.B.Id, id.Value);
        Assert.Equal(("twin-at", (DateTimeOffset?)null), (twinOnB.Slug, twinOnB.UpdatedOn));

        var onlyOnA = PostRows.NewPost(slug: "only-on-a");
        onlyOnA.Status = PostStatus.Draft;
        onlyOnA.FirstPublishedAt = null;
        onlyOnA.AuthorAccountId = world.A.Owner;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(onlyOnA));
        using var owner = _harness.ClientFor(world.B.Owner);
        using var theirs = await SendAsync(owner, Route(world.B.Slug, onlyOnA.Id.Value, "publish"), VersionOf(await RowAsync(world.A.Id, onlyOnA.Id.Value)));
        using var nobodys = await SendAsync(owner, Route(world.B.Slug, Guid.NewGuid(), "publish"), VersionOf(await RowAsync(world.A.Id, onlyOnA.Id.Value)));

        await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        Assert.Equal([("twin-at", world.A.Id)], (await RedirectsAsync(world.A.Id)).Select(r => (r.FromSlug, r.SiteId)));
        Assert.Equal(moved.Current.UpdatedOn, (await RowAsync(world.A.Id, id.Value)).UpdatedOn);
    }

    [Fact]
    public async Task Nobody_outside_the_site_reaches_either_route()
    {
        var world = await _harness.SeedAsync("ppa-outside");
        var onA = await CreateAsync(_harness, world.A, world.A.Owner);

        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
        {
            foreach (var account in new[] { world.Stranger, world.SuspendedOnA, world.B.Owner })
            {
                using var client = _harness.ClientFor(account);
                foreach (var route in new[] { "publish", "unpublish" })
                {
                    using var onSite = await SendAsync(client, Route(world.A.Slug, onA.Id, route), onA.Version);
                    using var onNone = await SendAsync(client, Route("ppa-nowhere", onA.Id, route), onA.Version);

                    await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
                }
            }
        });

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A.Id, onA.Id)).Status);
    }

    // ACCT-001 through the real account check, and the build's message carries the site the publish was made on.
    [Fact]
    public async Task A_publish_needs_the_callers_confirmed_address_and_owes_its_own_sites_build()
    {
        var world = await _harness.SeedAsync("ppa-email");
        var post = await CreateAsync(_harness, world.A, world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        using (var refused = await SendAsync(client, Route(world.A.Slug, post.Id, "publish"), post.Version))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(AccountErrors.EmailNotVerified.Code, await refused.CodeAsync());
        }

        await ConfirmAsync(world.A.Owner);
        using var published = await SendAsync(client, Route(world.A.Slug, post.Id, "publish"), post.Version);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        using (var wire = JsonDocument.Parse(await published.Content.ReadAsStringAsync()))
        {
            Assert.Equal("publishing", wire.RootElement.GetProperty("current").GetProperty("status").GetString());
            Assert.True(wire.RootElement.GetProperty("changed").GetBoolean());
        }

        var message = Assert.Single(await MessagesAsync(post.Id));
        Assert.Equal((PostPublishedMessage.OutboxType, world.A.Id.Value), (message.Type, message.SiteId));
    }

    // A key replays its own answer and nothing else: the same key again is the first answer, one revision and one message;
    // the same key sent for the other site's post is refused as a key already used for another request, and never answers
    // with this one's.
    [Fact]
    public async Task A_key_replays_only_its_own_answer()
    {
        var world = await _harness.SeedAsync("ppa-key");
        await ConfirmAsync(world.Shared);
        var onA = await CreateAsync(_harness, world.A, world.Shared);
        var onB = await CreateAsync(_harness, world.B, world.Shared);
        using var shared = _harness.ClientFor(world.Shared);
        var key = Guid.NewGuid().ToString("N");

        var first = await PublishedAsync(await SendAsync(shared, Route(world.A.Slug, onA.Id, "publish"), onA.Version, key));
        using var replayed = await SendAsync(shared, Route(world.A.Slug, onA.Id, "publish"), onA.Version, key);
        Assert.True(replayed.Headers.TryGetValues(ApiIdempotency.ReplayedHeader, out var marks) && marks.Single() == "true");
        var replay = (await replayed.Content.ReadFromJsonAsync<PostPublished>(Web))!;

        // A run of its own would have answered changed false, since the post is already published; only a replay says true.
        Assert.True(replay.Changed);
        using var reused = await SendAsync(shared, Route(world.B.Slug, onB.Id, "publish"), onB.Version, key);
        var reusedBody = await reused.Content.ReadAsStringAsync();
        var other = await PublishedAsync(await SendAsync(shared, Route(world.B.Slug, onB.Id, "publish"), onB.Version, Guid.NewGuid().ToString("N")));

        Assert.Equal((first.Revision, first.Current.Version), (replay.Revision, replay.Current.Version));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.DoesNotContain(onA.Id.ToString("D"), reusedBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(onB.Id, other.Current.Id);
        Assert.NotEqual(first.Revision, other.Revision);
        Assert.Single(await PublishedRevisionsAsync(world.A.Id, onA.Id));
        Assert.Single(await MessagesAsync(onA.Id));
        Assert.Equal(world.B.Id.Value, Assert.Single(await MessagesAsync(onB.Id)).SiteId);
    }

    // A retry whose answer was lost, sent without its key and with the version it read: nothing changes, and it says so.
    [Fact]
    public async Task A_retry_without_its_key_changes_nothing()
    {
        var world = await _harness.SeedAsync("ppa-retry");
        await ConfirmAsync(world.A.Owner);
        var post = await CreateAsync(_harness, world.A, world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        var first = await PublishedAsync(await SendAsync(client, Route(world.A.Slug, post.Id, "publish"), post.Version));
        var retry = await PublishedAsync(await SendAsync(client, Route(world.A.Slug, post.Id, "publish"), post.Version));
        using var down = await SendAsync(client, Route(world.A.Slug, post.Id, "unpublish"), first.Current.Version);
        using var downAgain = await SendAsync(client, Route(world.A.Slug, post.Id, "unpublish"), first.Current.Version);

        Assert.False(retry.Changed);
        Assert.Equal(first.Revision, retry.Revision);
        Assert.Equal(HttpStatusCode.OK, down.StatusCode);
        Assert.False((await downAgain.Content.ReadFromJsonAsync<PostUnpublished>(Web))!.Changed);
        Assert.Equal(
            [PostPublishedMessage.OutboxType, PostUnpublishedMessage.OutboxType],
            (await MessagesAsync(post.Id)).Select(m => m.Type));
    }

    // A card naming the other site's recipe - planted, since a save refuses one - is refused at the card, and not a word of
    // that recipe is frozen.
    [Fact]
    public async Task A_card_naming_the_other_sites_recipe_freezes_none_of_it()
    {
        var world = await _harness.SeedAsync("ppa-recipe");
        await ConfirmAsync(world.A.Owner);
        RecipeRowSet theirs = null!;
        await _harness.ChangeAsync(world.B.Id, db => theirs = RecipeRows.Add(db));
        var post = PostRows.NewPost(slug: "planted");
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = world.A.Owner;
        post.SetBody(new BlockDocument(
        [
            new ParagraphBlock([new TextRun("Here.", null, false, false)]),
            new RecipeCardBlock(theirs.Recipe.Id.Value),
        ]));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var version = VersionOf(await RowAsync(world.A.Id, post.Id.Value));
        using var client = _harness.ClientFor(world.A.Owner);

        var nothing = PostRows.NewPost(slug: "planted-nothing");
        nothing.Status = PostStatus.Draft;
        nothing.FirstPublishedAt = null;
        nothing.AuthorAccountId = world.A.Owner;
        nothing.SetBody(new BlockDocument(
        [
            new ParagraphBlock([new TextRun("Here.", null, false, false)]),
            new RecipeCardBlock(Guid.NewGuid()),
        ]));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(nothing));

        using var refused = await SendAsync(client, Route(world.A.Slug, post.Id.Value, "publish"), version);
        using var unknown = await SendAsync(client, Route(world.A.Slug, nothing.Id.Value, "publish"), VersionOf(await RowAsync(world.A.Id, nothing.Id.Value)));

        await TwoSiteChecks.AssertIndistinguishableAsync(refused, unknown, HttpStatusCode.BadRequest, "validation-failed");
        Assert.Contains("body.doc.content[1].attrs.recipeId", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await RecipeRevisionsAsync(world.B.Id, theirs.Recipe.Id));
        Assert.Empty(await PublishedRevisionsAsync(world.A.Id, post.Id.Value));
    }

    [Fact]
    public async Task The_routes_share_an_allowance_of_their_own_across_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostPublishesPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("ppa-limits");
        var onA = await CreateAsync(harness, world.A, world.Shared);
        var onB = await CreateAsync(harness, world.B, world.Shared);
        using var shared = harness.ClientFor(world.Shared);

        // Unconfirmed, so each is refused - but each is still spent.
        using var first = await SendAsync(shared, Route(world.A.Slug, onA.Id, "publish"), onA.Version);
        using var second = await SendAsync(shared, Route(world.B.Slug, onB.Id, "unpublish"), onB.Version);
        using var third = await SendAsync(shared, Route(world.A.Slug, onA.Id, "unpublish"), onA.Version);
        using var read = await shared.GetAsync($"/api/v1/sites/{world.A.Slug}/posts/{onA.Id:D}");

        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private static string Route(string slug, Guid post, string action) => $"/api/v1/sites/{slug}/posts/{post:D}/{action}";

    private static string VersionOf(Post row) => Convert.ToBase64String(row.Version);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string version, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new PostPublishingBody(version), options: Web),
        };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private static async Task<PostPublished> PublishedAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<PostPublished>(Web))!;
        }
    }

    private static async Task<PostDetail> CreateAsync(TwoSiteHarness harness, SeededSite site, AccountId account)
    {
        using var client = harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync($"/api/v1/sites/{site.Slug}/posts", PostRows.Content(), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<Post> RowAsync(Domain.Managers.Tenancy.SiteId site, Guid post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == new PostId(post));
    }

    private async Task<List<PostRevision>> PublishedRevisionsAsync(Domain.Managers.Tenancy.SiteId site, Guid post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().Where(r => r.PostId == new PostId(post) && r.Kind == PostRevisionKind.Published).ToListAsync();
    }

    private async Task<List<PostRedirect>> RedirectsAsync(Domain.Managers.Tenancy.SiteId site)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRedirect>()
            .AsNoTracking().OrderBy(r => r.FromSlug).ToListAsync();
    }

    private async Task<List<RecipeRevision>> RecipeRevisionsAsync(Domain.Managers.Tenancy.SiteId site, RecipeId recipe)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<RecipeRevision>()
            .AsNoTracking().Where(r => r.RecipeId == recipe).ToListAsync();
    }

    // The build messages about this post staged on one site, oldest first.
    private async Task<List<OutboxMessage>> MessagesAsync(Guid post, Guid site) =>
        [.. (await MessagesAsync(post)).Where(m => m.SiteId == site)];

    // The build messages about this post, oldest first; the outbox is an operator table, so each row's site is its column.
    private async Task<List<OutboxMessage>> MessagesAsync(Guid post)
    {
        await using var scope = _harness.Scope();
        var id = post.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type.StartsWith("posts."))
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.CreatedAt)];
    }

    // An account row for a seeded account, its address confirmed, as UnconfirmedSiteLimitTests makes one.
    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"publish-{account.Value:N}@example.com";
        await _harness.ChangeAsync(db => db.Add(new ApplicationUser
        {
            Id = account.Value,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString(),
        }));
    }
}
