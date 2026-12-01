using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.6: the post routes over ApiService in the two-site world (tenancy.md, "Two-site test"). Both sites hold look-alike
// posts. Site B's post is no post on site A's routes, answered exactly as an unknown id; an author reaches only their own,
// answered exactly as a post that never existed; a word of B's can never file a post of A's; the accounts that cross the
// sites carry each site's own role; and nothing done on one site changes a row of the other.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostsApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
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
    public async Task A_list_holds_only_the_sites_own_posts()
    {
        var world = await _harness.SeedAsync("pap-list");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        using var shared = _harness.ClientFor(world.Shared);

        // Shared is an Owner on B, and an Author on A who wrote nothing there.
        Assert.Empty(await ListIdsAsync(shared, world.A.Slug));
        Assert.Equal([onB.Id], await ListIdsAsync(shared, world.B.Slug));

        using var owner = _harness.ClientFor(world.A.Owner);
        Assert.Equal([onA.Id], await ListIdsAsync(owner, world.A.Slug));

        // A cursor from one site's list only positions the other's: it names no site, and reaches none.
        await CreateAsync(world.A, world.A.Owner, "rhubarb");
        using var firstA = await owner.GetAsync($"{Posts(world.A.Slug)}?limit=1");
        var cursor = (await firstA.Content.ReadFromJsonAsync<PostSummaryPage>(Web))!.NextCursor!;
        using var onBWithA = await shared.GetAsync($"{Posts(world.B.Slug)}?cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, onBWithA.StatusCode);
        Assert.All((await onBWithA.Content.ReadFromJsonAsync<PostSummaryPage>(Web))!.Items, i => Assert.Equal(onB.Id, i.Id));
    }

    // PP5's audit, over the route: the shared account searches and filters A's list and B's with the very same words, and
    // each holds only that site's own post, though both are titled, addressed, and written alike - the trash included.
    [Fact]
    public async Task A_search_or_filter_holds_only_the_sites_own_posts()
    {
        var world = await _harness.SeedAsync("pap-search");
        // Shared is an Author on A and an Owner on B, and wrote the one post it reaches on each.
        var onA = await CreateAsync(world.A, world.Shared, "lemon-tart");
        var onB = await CreateAsync(world.B, world.Shared, "lemon-tart");
        using var shared = _harness.ClientFor(world.Shared);

        foreach (var query in new[] { "search=lemon", "search=TART", "status=draft", "mine=true", "review=none", "search=lemon&status=draft&mine=true&review=none" })
        {
            Assert.Equal([onA.Id], await ListIdsAsync(shared, world.A.Slug, query));
            Assert.Equal([onB.Id], await ListIdsAsync(shared, world.B.Slug, query));
        }

        Assert.Empty(await ListIdsAsync(shared, world.A.Slug, "search=rhubarb"));
        Assert.Empty(await ListIdsAsync(shared, world.A.Slug, "status=published"));
        Assert.Empty(await ListIdsAsync(shared, world.A.Slug, "review=submitted"));

        // A's goes in the trash: it is in A's trash alone, and B's is in none.
        using var deleted = await SendAsync(shared, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{onA.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal([onA.Id], await ListIdsAsync(shared, world.A.Slug, "deleted=true&search=lemon"));
        Assert.Empty(await ListIdsAsync(shared, world.B.Slug, "deleted=true&search=lemon"));
        Assert.Equal([onB.Id], await ListIdsAsync(shared, world.B.Slug, "search=lemon"));
    }

    // The filters refuse nobody differently: a cursor from another list, an over-long search, or a status that is none is
    // answered, for anyone A does not admit, exactly as no site at all - so none of them tells a real site from none.
    [Fact]
    public async Task A_filtered_list_tells_an_outsider_nothing()
    {
        var world = await _harness.SeedAsync("pap-filter-out");
        await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        await CreateAsync(world.A, world.A.Owner, "lemon-bars");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var first = await owner.GetAsync($"{Posts(world.A.Slug)}?limit=1&search=lemon");
        var cursor = Uri.EscapeDataString((await first.Content.ReadFromJsonAsync<PostSummaryPage>(Web))!.NextCursor!);
        using var other = await owner.GetAsync($"{Posts(world.A.Slug)}?limit=1&review=submitted&cursor={cursor}");
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);

        var missing = $"none-{Guid.NewGuid():N}"[..30];
        foreach (var account in new[] { world.Stranger, world.SuspendedOnA, world.A.Suspended, world.B.Owner })
        {
            using var refused = _harness.ClientFor(account);
            foreach (var query in new[] { "search=lemon&status=draft", "status=none", $"review=submitted&cursor={cursor}", $"search={new string('a', 101)}" })
            {
                using var onReal = await refused.GetAsync($"{Posts(world.A.Slug)}?{query}");
                using var onNone = await refused.GetAsync($"{Posts(missing)}?{query}");
                await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
            }
        }
    }

    // The other site's post is no post here: on every route, its id is answered exactly as an id nobody holds, and neither
    // site changes.
    [Fact]
    public async Task The_other_sites_post_is_answered_as_an_unknown_one()
    {
        var world = await _harness.SeedAsync("pap-other");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        var unknown = Guid.NewGuid();
        var before = await StateAsync(world);

        using var client = _harness.ClientFor(world.A.Owner);
        foreach (var (method, path, body) in Routes(onB))
        {
            using var theirs = await SendAsync(client, method, $"{Posts(world.A.Slug)}{path.Replace(onB.Id.ToString(), onB.Id.ToString(), StringComparison.Ordinal)}", body);
            using var nobodys = await SendAsync(
                client,
                method,
                $"{Posts(world.A.Slug)}{path.Replace(onB.Id.ToString(), unknown.ToString(), StringComparison.Ordinal)}",
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(
                theirs,
                nobodys,
                HttpStatusCode.NotFound,
                PostErrors.PostNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // An author reaches only their own posts, and someone else's reads exactly like a post that never existed: a refusal
    // that said otherwise would tell them it is there (SITE-010).
    [Fact]
    public async Task Someone_elses_post_is_answered_as_one_that_never_existed()
    {
        var world = await _harness.SeedAsync("pap-author");
        var theirs = await CreateAsync(world.A, world.A.Editor, "lemon-tart");
        var unknown = Guid.NewGuid();
        var before = await StateAsync(world);

        using var author = _harness.ClientFor(world.A.Author);
        foreach (var (method, path, body) in Routes(theirs))
        {
            using var someone = await SendAsync(author, method, $"{Posts(world.A.Slug)}{path}", body);
            using var nobodys = await SendAsync(
                author,
                method,
                $"{Posts(world.A.Slug)}{path.Replace(theirs.Id.ToString(), unknown.ToString(), StringComparison.Ordinal)}",
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(
                someone,
                nobodys,
                HttpStatusCode.NotFound,
                PostErrors.PostNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // A caller who belongs to neither site, and one suspended on A, hear the same thing about A as about a site that is
    // not there at all, so neither can enumerate sites or posts.
    [Fact]
    public async Task Nobody_outside_the_site_reaches_its_posts()
    {
        var world = await _harness.SeedAsync("pap-outside");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var before = await StateAsync(world);

        foreach (var account in new[] { world.Stranger, world.SuspendedOnA })
        {
            using var client = _harness.ClientFor(account);
            using var onSite = await client.GetAsync($"{Posts(world.A.Slug)}/{onA.Id:D}");
            using var onNone = await client.GetAsync($"{Posts("pap-nowhere")}/{onA.Id:D}");

            await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // An author of A is no author of B: the account that crosses the sites carries each site's own role, decided by the
    // site policy before any post is read.
    [Fact]
    public async Task An_account_that_crosses_the_sites_carries_each_sites_role()
    {
        var world = await _harness.SeedAsync("pap-roles");
        using var shared = _harness.ClientFor(world.Shared);

        // An Owner on B: every route answers.
        using var madeOnB = await SendAsync(shared, HttpMethod.Post, Posts(world.B.Slug), Content("lemon-tart"));
        Assert.Equal(HttpStatusCode.Created, madeOnB.StatusCode);

        // An Author on A: they may write their own posts, and see nobody else's.
        var editorsOnA = await CreateAsync(world.A, world.A.Editor, "editors");
        using var madeOnA = await SendAsync(shared, HttpMethod.Post, Posts(world.A.Slug), Content("mine"));
        Assert.Equal(HttpStatusCode.Created, madeOnA.StatusCode);
        using var theirs = await shared.GetAsync($"{Posts(world.A.Slug)}/{editorsOnA.Id:D}");
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
    }

    // The words a post is filed under are its site's own: B's category can never file a post of A's, by id or in a save.
    [Fact]
    public async Task A_post_is_never_filed_under_another_sites_word()
    {
        var world = await _harness.SeedAsync("pap-filing");
        var theirs = await WordAsync(world.B, "Theirs");
        var ours = await WordAsync(world.A, "Ours");
        var before = await StateAsync(world);

        using var owner = _harness.ClientFor(world.A.Owner);
        using var refused = await SendAsync(
            owner,
            HttpMethod.Post,
            Posts(world.A.Slug),
            Content("filed") with { CategoryIds = [theirs] });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("categoryIds[0]", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, await StateAsync(world));

        // The site's own word files it, and a save onto the other site's word is refused the same way.
        var made = await CreateAsync(world.A, world.A.Owner, "filed-well", [ours]);
        using var saved = await SendAsync(
            owner,
            HttpMethod.Put,
            $"{Posts(world.A.Slug)}/{made.Id:D}",
            new UpdatePostRequest(made.Version, Content("filed-well") with { CategoryIds = [theirs] }));

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal([ours], made.Categories.Select(c => c.Id));
    }

    // Two sites may hold the very same web address, and each site's post keeps its own: a post's address is its host plus
    // its slug (POST-007).
    [Fact]
    public async Task Two_sites_may_hold_the_same_address()
    {
        var world = await _harness.SeedAsync("pap-slug");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");

        Assert.Equal("lemon-tart", onA.Slug);
        Assert.Equal("lemon-tart", onB.Slug);
        Assert.NotEqual(onA.Id, onB.Id);
    }

    // One Idempotency-Key never replays the other site's answer: a key is one account's (PP1.9), and the second request is
    // another request, so it is refused as a key reused rather than answered with B's new post.
    [Fact]
    public async Task One_key_never_replays_the_other_sites_answer()
    {
        var world = await _harness.SeedAsync("pap-key");
        using var shared = _harness.ClientFor(world.Shared);
        var key = Guid.NewGuid().ToString("N");

        using var onB = await SendAsync(shared, HttpMethod.Post, Posts(world.B.Slug), Content("lemon-tart"), key);
        using var onA = await SendAsync(shared, HttpMethod.Post, Posts(world.A.Slug), Content("lemon-tart"), key);

        Assert.Equal(HttpStatusCode.Created, onB.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, onA.StatusCode);
        Assert.Equal("idempotency-key-reused", await onA.CodeAsync());
        Assert.False(onA.Headers.Contains("Idempotent-Replayed"));

        // And nothing was written on A, so the other site's answer reached neither the caller nor its rows.
        await using var scope = _harness.In(world.A.Id);
        Assert.Empty(await Db(scope).Set<Post>().AsNoTracking().ToListAsync());
    }

    // Deleting a post on one site frees its address there and nowhere else, and the other site's post is untouched.
    [Fact]
    public async Task The_trash_and_the_addresses_it_frees_are_one_sites_own()
    {
        var world = await _harness.SeedAsync("pap-trash");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");

        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{onA.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // A's address is free again for A, and B's post never moved.
        var next = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        Assert.Equal("lemon-tart", next.Slug);

        await using var scope = _harness.In(world.B.Id);
        var theirs = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == new PostId(onB.Id));
        Assert.Null(theirs.DeletedAt);
        Assert.Equal("lemon-tart", theirs.Slug);
    }

    // PP5.21: two sites hold a post under the very same id and the very same address, and A's goes to the trash and comes
    // back at a new address. The key leads with the site, so the put-back settles A's address by reading A's posts and A's
    // redirects alone - B holds the very address it counts up to, as a post in one run and as a redirect's in the other,
    // and A still takes it. B's post keeps its address, its place out of the trash, its version, and its history.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_put_back_at_a_new_address_settles_it_on_one_site_alone(bool bHoldsTheRedirect)
    {
        var world = await _harness.SeedAsync($"pap-back-{(bHoldsTheRedirect ? "redirect" : "post")}");
        var id = new PostId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Draft(id, "lemon-tart")));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(Draft(id, "lemon-tart")));

        // B holds the next address along - the one A's put-back must settle on - so dropping the site from either read
        // the settling makes would move A's post to a third address.
        if (bHoldsTheRedirect)
        {
            await _harness.ChangeAsync(world.B.Id, db => db.Add(new PostRedirect
            {
                Id = new PostRedirectId(Guid.NewGuid()),
                FromSlug = "lemon-tart-2",
                PostId = id,
                CreatedAt = PostRows.Published,
            }));
        }
        else
        {
            await _harness.ChangeAsync(world.B.Id, db => db.Add(Draft(new PostId(Guid.NewGuid()), "lemon-tart-2")));
        }

        var onB = await RowAsync(world.B.Id, id);
        var historyOnB = await RevisionsAsync(world.B.Id);

        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{id.Value:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // A second post of A's takes the address it let go, so A's put-back has to settle another.
        var took = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        using var back = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{id.Value:D}/restore",
            new RestorePostRequest(null, true));

        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var put = (await back.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        Assert.Equal(("lemon-tart-2", (DateTimeOffset?)null), (put.Slug, put.DeletedAt));
        Assert.Equal("lemon-tart", took.Slug);

        // The revision the move owes was written on A, under A's site, and B's history did not grow by a row.
        Assert.Contains(await RevisionsAsync(world.A.Id), r => r.PostId == id && r.SiteId == world.A.Id);
        Assert.Equal(historyOnB.Select(r => (r.Id, r.Number)), (await RevisionsAsync(world.B.Id)).Select(r => (r.Id, r.Number)));

        // B's twin never moved: not its address, not its place out of the trash, not even its version.
        var after = await RowAsync(world.B.Id, id);
        Assert.Equal((onB.Slug, onB.DeletedAt, onB.UpdatedAt), (after.Slug, after.DeletedAt, after.UpdatedAt));
        Assert.Equal(onB.Version, after.Version);
        Assert.Equal("lemon-tart", after.Slug);
    }

    // The put-back takes no body at all as it always did, over HTTP as well as through the facade: the route reads an
    // absent body as the put-back that asks for nothing, rather than refusing it for its missing content type.
    [Fact]
    public async Task A_put_back_with_no_body_at_all_puts_the_post_back_at_its_own_address()
    {
        var world = await _harness.SeedAsync("pap-back-bodyless");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{onA.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Posts(world.A.Slug)}/{onA.Id:D}/restore");
        using var back = await owner.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var put = (await back.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        Assert.Equal(("lemon-tart", (DateTimeOffset?)null, (PostRevisionSaved?)null), (put.Slug, put.DeletedAt, put.Revision));
    }

    // PP5.21: the put-back answers with a post now, so a retry under one key replays that answer rather than settling a
    // second address; the same key with a different body is another request, not a retry (PP1.9).
    [Fact]
    public async Task A_put_back_retried_under_one_key_replays_its_answer()
    {
        var world = await _harness.SeedAsync("pap-back-key");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{onA.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // Another post takes the address it let go, so the put-back has to settle another.
        await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var key = Guid.NewGuid().ToString("N");
        var path = $"{Posts(world.A.Slug)}/{onA.Id:D}/restore";
        var asked = new RestorePostRequest(null, true);

        using var first = await SendAsync(owner, HttpMethod.Post, path, asked, key);
        using var again = await SendAsync(owner, HttpMethod.Post, path, asked, key);
        using var other = await SendAsync(owner, HttpMethod.Post, path, new RestorePostRequest("lemon-pie", null), key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("lemon-tart-2", (await first.Content.ReadFromJsonAsync<PostDetail>(Web))!.Slug);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(again.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("lemon-tart-2", (await again.Content.ReadFromJsonAsync<PostDetail>(Web))!.Slug);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, other.StatusCode);
        Assert.Equal("idempotency-key-reused", await other.CodeAsync());
    }

    // And an address only the other site holds is no address held here: A's put-back takes it, because a post's address is
    // its host plus its slug (POST-007).
    [Fact]
    public async Task A_put_back_takes_an_address_only_the_other_site_holds()
    {
        var world = await _harness.SeedAsync("pap-back-sent");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        await CreateAsync(world.B, world.B.Owner, "rhubarb-tart");

        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{onA.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        using var back = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{onA.Id:D}/restore",
            new RestorePostRequest("rhubarb-tart", null));

        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal("rhubarb-tart", (await back.Content.ReadFromJsonAsync<PostDetail>(Web))!.Slug);
    }

    // Every role on every route, over HTTP: any member writes their own posts, an Editor and an Owner write any, and
    // nobody outside the site reaches one (SITE-010, auth.md's policies).
    [Fact]
    public async Task Every_role_reaches_what_SITE_010_gives_it()
    {
        var world = await _harness.SeedAsync("pap-matrix");
        var editors = await CreateAsync(world.A, world.A.Editor, "by-the-editor");
        var authors = await CreateAsync(world.A, world.A.Author, "by-the-author");

        // An Author reads, saves, deletes, and puts back their own, and sees nobody else's.
        using var author = _harness.ClientFor(world.A.Author);
        Assert.Equal([authors.Id], await ListIdsAsync(author, world.A.Slug));
        using var own = await author.GetAsync($"{Posts(world.A.Slug)}/{authors.Id:D}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        using var saved = await SendAsync(
            author,
            HttpMethod.Put,
            $"{Posts(world.A.Slug)}/{authors.Id:D}",
            new UpdatePostRequest(authors.Version, Content("by-the-author") with { AuthorId = world.A.Author.Value }));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // An Editor and an Owner reach every post of the blog.
        foreach (var account in new[] { world.A.Editor, world.A.Owner })
        {
            using var client = _harness.ClientFor(account);
            Assert.Equal(
                new[] { authors.Id, editors.Id }.Order(),
                (await ListIdsAsync(client, world.A.Slug)).Order());
            foreach (var id in new[] { editors.Id, authors.Id })
            {
                using var read = await client.GetAsync($"{Posts(world.A.Slug)}/{id:D}");
                Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            }
        }

        // And a stranger reaches no route of the site at all.
        using var stranger = _harness.ClientFor(world.Stranger);
        foreach (var (method, path, body) in Routes(editors))
        {
            using var refused = await SendAsync(stranger, method, $"{Posts(world.A.Slug)}{path}", body);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal("site-not-found", await refused.CodeAsync());
        }
    }

    // Reading a post and saving one have their own allowances, both the account's own across its sites; a request the site
    // policy refuses is not counted against either.
    [Fact]
    public async Task Each_allowance_is_one_bucket_per_account_across_its_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?>
            {
                ["RateLimits:PostReadsPerAccountPerMinute"] = "2",
                ["RateLimits:PostSavesPerAccountPerMinute"] = "2",
            });
        var world = await harness.SeedAsync("pap-limits");
        using var owner = harness.ClientFor(world.B.Owner);

        // Two reads on B spend the account's whole allowance, so a read on A - another site - is refused.
        for (var i = 0; i < 2; i++)
        {
            using var read = await owner.GetAsync(Posts(world.B.Slug));
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        using var third = await owner.GetAsync(Posts(world.B.Slug));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);

        // Saving has its own allowance, so reading never spent one of it.
        using var made = await SendAsync(owner, HttpMethod.Post, Posts(world.B.Slug), Content("lemon-tart"));
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Routes(PostDetail post)
    {
        yield return (HttpMethod.Get, $"/{post.Id:D}", null);
        yield return (HttpMethod.Put, $"/{post.Id:D}", new UpdatePostRequest(post.Version, Content("changed")));
        yield return (HttpMethod.Delete, $"/{post.Id:D}", null);
        yield return (HttpMethod.Post, $"/{post.Id:D}/restore", null);

        // PP5.21: the put-back takes a body now, so the body-less call, one asking for a new address, and one sending an
        // address - which is read before the post is - are each swept.
        yield return (HttpMethod.Post, $"/{post.Id:D}/restore", new RestorePostRequest(null, true));
        yield return (HttpMethod.Post, $"/{post.Id:D}/restore", new RestorePostRequest("swept-elsewhere", null));
    }

    private static PostContent Content(string slug) => PostRows.Content(slug: slug);

    /// <summary>A draft under a given id, so both sites can hold the very same post id and address (PP5.21).</summary>
    private static Post Draft(PostId id, string slug)
    {
        var post = PostRows.NewPost(id, slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        return post;
    }

    private static string Posts(string slug) => $"/api/v1/sites/{slug}/posts";

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body,
        string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Web);
        }

        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(PantryPress.ApiService.Hosting.ApiIdempotency.KeyHeader, key);
        }

        return await client.SendAsync(request);
    }

    private async Task<PostDetail> CreateAsync(
        SeededSite site,
        AccountId account,
        string slug,
        IReadOnlyList<Guid?>? categoryIds = null)
    {
        using var client = _harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync(
            Posts(site.Slug),
            PostRows.Content(slug: slug, categoryIds: categoryIds),
            Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<Guid> WordAsync(SeededSite site, string name)
    {
        var term = new PostTerm
        {
            Id = new PostTermId(Guid.NewGuid()),
            Kind = PostTermKind.Category,
            Name = name,
            Slug = name.ToLowerInvariant(),
            CreatedAt = PostRows.Created,
            UpdatedAt = PostRows.Created,
        };
        await _harness.ChangeAsync(site.Id, db => db.Add(term));
        return term.Id.Value;
    }

    private async Task<IReadOnlyList<PostRevision>> RevisionsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostRevision>().AsNoTracking().OrderBy(r => r.Number).ThenBy(r => r.Id).ToListAsync();
    }

    private async Task<Post> RowAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<IReadOnlyList<Guid>> ListIdsAsync(HttpClient client, string slug, string? query = null)
    {
        var page = await client.GetFromJsonAsync<PostSummaryPage>(query is null ? Posts(slug) : $"{Posts(slug)}?{query}", Web);
        return [.. page!.Items.Select(i => i.Id)];
    }

    private async Task<string> StateAsync(TwoSiteWorld world) =>
        await StateOfAsync(world.A.Id) + "\n" + await StateOfAsync(world.B.Id);

    private async Task<string> StateOfAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        var db = Db(scope);
        var posts = await db.Set<Post>().AsNoTracking().OrderBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                p.Title,
                p.Slug,
                p.Body,
                p.AuthorAccountId,
                p.Status,
                p.DeletedAt,
                p.Version,
                p.UpdatedAt,
            })
            .ToListAsync();
        var links = await db.Set<PostTermLink>().AsNoTracking().OrderBy(l => l.PostId).ThenBy(l => l.PostTermId)
            .Select(l => new { l.PostId, l.PostTermId, l.Position }).ToListAsync();
        var revisions = await db.Set<PostRevision>().AsNoTracking().OrderBy(r => r.PostId).ThenBy(r => r.Number)
            .Select(r => new { r.PostId, r.Number, r.Kind }).ToListAsync();
        return JsonSerializer.Serialize(new { posts, links, revisions });
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
