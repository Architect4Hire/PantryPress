using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.ApiService.Hosting;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.TwoSite;

// PP5.5: the category and tag routes over ApiService in the two-site world (tenancy.md, "Two-site test"). Both sites hold
// look-alike words. Site B's words are no word on site A's routes, answered exactly as an unknown id; nobody but A's
// active members reaches A's routes at all; an Author may read the lists but change nothing; the accounts that cross the
// sites carry each site's own role; and nothing done on one site changes a row of the other.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostTermsApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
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
    public async Task A_list_holds_only_the_sites_own_words()
    {
        var world = await _harness.SeedAsync("pta-list");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        var onB = await CreateAsync(world.B, world.B.Owner, "Desserts");
        using var shared = _harness.ClientFor(world.Shared);

        Assert.Equal([onA.Id], await ListIdsAsync(shared, world.A.Slug));
        Assert.Equal([onB.Id], await ListIdsAsync(shared, world.B.Slug));

        // A cursor from one site's list only positions the other's: it names no site, and reaches none.
        await CreateAsync(world.A, world.A.Owner, "Breads");
        using var firstA = await shared.GetAsync($"{Categories(world.A.Slug)}?limit=1");
        var cursor = (await firstA.Content.ReadFromJsonAsync<PostTermPage>(Web))!.NextCursor!;
        using var onBWithA = await shared.GetAsync($"{Categories(world.B.Slug)}?cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, onBWithA.StatusCode);
        Assert.All((await onBWithA.Content.ReadFromJsonAsync<PostTermPage>(Web))!.Items, i => Assert.Equal(onB.Id, i.Id));
    }

    // The other site's word is no word here: on every route, its id is answered exactly as an id nobody holds, and neither
    // site changes.
    [Fact]
    public async Task The_other_sites_word_is_answered_as_an_unknown_one()
    {
        var world = await _harness.SeedAsync("pta-other");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        var onB = await CreateAsync(world.B, world.B.Owner, "Desserts");
        var tagOnB = await CreateTagAsync(world.B, world.B.Owner, "Quick");
        var unknown = Guid.NewGuid();
        var before = await StateAsync(world);

        // Shared is an Owner on B and an Author on A; A's Owner belongs to A alone. An Author's refusal is the role's, so
        // only the Owner reaches the answers an id decides.
        using var client = _harness.ClientFor(world.A.Owner);
        foreach (var (kind, id, code) in new[]
        {
            ("categories", onB.Id, PostErrors.CategoryNotFound.Code),
            ("tags", tagOnB.Id, PostErrors.TagNotFound.Code),
        })
        {
            foreach (var (method, body) in Calls(onB))
            {
                using var other = await SendAsync(client, method, $"/api/v1/sites/{world.A.Slug}/{kind}/{id}", body);
                using var none = await SendAsync(client, method, $"/api/v1/sites/{world.A.Slug}/{kind}/{unknown}", body);
                await TwoSiteChecks.AssertIndistinguishableAsync(other, none, HttpStatusCode.NotFound, code);
            }
        }

        // And each kind's route answers about its own kind alone: A's own category id is no tag of A's.
        using var asTag = await client.GetAsync($"{Tags(world.A.Slug)}/{onA.Id}");
        using var noTag = await client.GetAsync($"{Tags(world.A.Slug)}/{unknown}");
        await TwoSiteChecks.AssertIndistinguishableAsync(asTag, noTag, HttpStatusCode.NotFound, PostErrors.TagNotFound.Code);

        Assert.Equal(before, await StateAsync(world));
    }

    // Anyone who is not an active member of A - a stranger, a suspended member, B's members, and the accounts suspended on
    // A or members of B alone - is answered on A's routes exactly as for a site that does not exist, for a good body and a
    // bad one alike, so not even a validation answer tells a real site from none.
    [Fact]
    public async Task Anyone_else_is_answered_as_for_no_site_and_nothing_changes()
    {
        var world = await _harness.SeedAsync("pta-refused");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        await CreateAsync(world.B, world.B.Owner, "Desserts");
        var missing = $"none-{Guid.NewGuid():N}"[..30];
        var before = await StateAsync(world);

        foreach (var account in new[] { world.A.Suspended, world.SuspendedOnA, world.Stranger, world.B.Owner, world.B.Author })
        {
            using var client = _harness.ClientFor(account);
            await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
            {
                foreach (var (method, path, body) in AllRoutes(onA).Concat(AllRoutes(onA, broken: true)))
                {
                    using var onReal = await SendAsync(client, method, $"/api/v1/sites/{world.A.Slug}{path}", body);
                    using var onNone = await SendAsync(client, method, $"/api/v1/sites/{missing}{path}", body);
                    await TwoSiteChecks.AssertIndistinguishableAsync(
                        onReal,
                        onNone,
                        HttpStatusCode.NotFound,
                        SiteErrors.SiteNotFound.Code);
                }
            });
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // An Author is a member: they read both lists, because the editor's sidebar offers the words, and change none of them.
    [Fact]
    public async Task An_author_reads_the_lists_and_changes_nothing()
    {
        var world = await _harness.SeedAsync("pta-author");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        var before = await StateAsync(world);
        using var author = _harness.ClientFor(world.A.Author);

        Assert.Equal([onA.Id], await ListIdsAsync(author, world.A.Slug));
        using var one = await author.GetAsync($"{Categories(world.A.Slug)}/{onA.Id}");
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);

        foreach (var (method, path, body) in AllRoutes(onA).Where(r => r.Method != HttpMethod.Get))
        {
            using var refused = await SendAsync(author, method, $"/api/v1/sites/{world.A.Slug}{path}", body);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("site-role-required", await refused.CodeAsync());
        }

        // The starter offer is an editor's too, since only an editor can act on it.
        using var offer = await author.GetAsync($"{Categories(world.A.Slug)}/suggestions");
        Assert.Equal(HttpStatusCode.Forbidden, offer.StatusCode);
        Assert.Equal(before, await StateAsync(world));
    }

    // The account that crosses the sites carries each site's role: an Author on A, it changes nothing of A's; an Owner on
    // B, it changes B's; and the change on B leaves every row of A as it was.
    [Fact]
    public async Task The_shared_account_carries_each_sites_own_role()
    {
        var world = await _harness.SeedAsync("pta-roles");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        var onB = await CreateAsync(world.B, world.B.Owner, "Desserts");
        using var shared = _harness.ClientFor(world.Shared);
        var stateOfA = await StateOfAsync(world.A.Id);

        using var refused = await shared.PutAsJsonAsync(
            $"{Categories(world.A.Slug)}/{onA.Id}",
            new UpdatePostTermRequest(onA.Version, "Mine now", null, null),
            Web);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("site-role-required", await refused.CodeAsync());

        using var allowed = await shared.PutAsJsonAsync(
            $"{Categories(world.B.Slug)}/{onB.Id}",
            new UpdatePostTermRequest(onB.Version, "Owner's edit", null, null),
            Web);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(stateOfA, await StateOfAsync(world.A.Id));
    }

    // Both sites may hold the very same address, and each route answers with its own site's word: the address a site holds
    // is never told by another site's.
    [Fact]
    public async Task Both_sites_may_hold_one_address_and_each_route_answers_with_its_own()
    {
        var world = await _harness.SeedAsync("pta-same-slug");
        var onA = await CreateAsync(world.A, world.A.Owner, "Desserts");
        var onB = await CreateAsync(world.B, world.B.Owner, "B's desserts", slug: "desserts");
        using var shared = _harness.ClientFor(world.Shared);

        Assert.Equal("desserts", onA.Slug);
        Assert.Equal("desserts", onB.Slug);
        Assert.Equal("Desserts", (await shared.GetFromJsonAsync<PostTermDetail>($"{Categories(world.A.Slug)}/{onA.Id}", Web))!.Name);
        Assert.Equal("B's desserts", (await shared.GetFromJsonAsync<PostTermDetail>($"{Categories(world.B.Slug)}/{onB.Id}", Web))!.Name);
    }

    // The starter offer is the same words for every site, and only held is the site's: a word A holds is never held on B.
    [Fact]
    public async Task The_starter_offer_says_held_about_the_route_s_site_alone()
    {
        var world = await _harness.SeedAsync("pta-offer");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var onB = _harness.ClientFor(world.B.Owner);

        using var added = await owner.PostAsJsonAsync(
            $"{Categories(world.A.Slug)}/suggestions",
            new AddSuggestedCategoriesRequest(["dessert"]),
            Web);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        var offerOnA = await owner.GetFromJsonAsync<PostCategorySuggestions>($"{Categories(world.A.Slug)}/suggestions", Web);
        var offerOnB = await onB.GetFromJsonAsync<PostCategorySuggestions>($"{Categories(world.B.Slug)}/suggestions", Web);

        Assert.Equal(["dessert"], offerOnA!.Groups.SelectMany(g => g.Items).Where(i => i.Held).Select(i => i.Slug));
        Assert.DoesNotContain(offerOnB!.Groups.SelectMany(g => g.Items), i => i.Held);
        Assert.Equal(
            offerOnA.Groups.SelectMany(g => g.Items).Select(i => (i.Slug, i.Name)),
            offerOnB.Groups.SelectMany(g => g.Items).Select(i => (i.Slug, i.Name)));
    }

    // A new word is answered at its own site's address, and the id in the Location is the site's own word.
    [Fact]
    public async Task A_new_word_is_created_at_its_own_sites_address()
    {
        var world = await _harness.SeedAsync("pta-created");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var response = await owner.PostAsJsonAsync(
            Tags(world.A.Slug),
            new CreatePostTermRequest("Quick dinners", null, null),
            Web);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var made = (await response.Content.ReadFromJsonAsync<PostTermDetail>(Web))!;
        Assert.Equal($"/api/v1/sites/{world.A.Slug}/tags/{made.Id:D}", response.Headers.Location!.OriginalString);
        Assert.Equal(("quick-dinners", PostTermKind.Tag), (made.Slug, made.Kind));
    }

    [Fact]
    public async Task A_word_is_written_on_the_wire_as_the_contract_says()
    {
        var world = await _harness.SeedAsync("pta-wire");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var response = await owner.PostAsJsonAsync(
            Categories(world.A.Slug),
            new CreatePostTermRequest("Desserts", null, "Sweet things."),
            Web);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal(
            ["id", "version", "kind", "name", "slug", "description", "createdAt", "updatedAt"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("category", root.GetProperty("kind").GetString());
        Assert.Equal(12, root.GetProperty("version").GetString()!.Length);

        using var removed = await owner.DeleteAsync($"{Categories(world.A.Slug)}/{root.GetProperty("id").GetGuid()}");
        using var removedBody = JsonDocument.Parse(await removed.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(["postsAffected"], removedBody.RootElement.EnumerateObject().Select(p => p.Name));
    }

    // An Editor changes the shelves, which is the direction the Author test cannot prove: every write of both kinds, and
    // the starter offer, answered as an Editor's own.
    [Fact]
    public async Task An_editor_changes_the_shelves()
    {
        var world = await _harness.SeedAsync("pta-editor");
        using var editor = _harness.ClientFor(world.A.Editor);

        using var made = await editor.PostAsJsonAsync(Categories(world.A.Slug), new CreatePostTermRequest("Desserts", null, null), Web);
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var category = (await made.Content.ReadFromJsonAsync<PostTermDetail>(Web))!;
        Assert.Equal($"/api/v1/sites/{world.A.Slug}/categories/{category.Id:D}", made.Headers.Location!.OriginalString);

        using var tagMade = await editor.PostAsJsonAsync(Tags(world.A.Slug), new CreatePostTermRequest("Quick", null, null), Web);
        Assert.Equal(HttpStatusCode.Created, tagMade.StatusCode);
        var tag = (await tagMade.Content.ReadFromJsonAsync<PostTermDetail>(Web))!;

        using var renamed = await editor.PutAsJsonAsync(
            $"{Categories(world.A.Slug)}/{category.Id}",
            new UpdatePostTermRequest(category.Version, "Puddings", null, null),
            Web);
        using var tagRenamed = await editor.PutAsJsonAsync(
            $"{Tags(world.A.Slug)}/{tag.Id}",
            new UpdatePostTermRequest(tag.Version, "Fast", null, null),
            Web);
        using var offer = await editor.GetAsync($"{Categories(world.A.Slug)}/suggestions");
        using var added = await editor.PostAsJsonAsync(
            $"{Categories(world.A.Slug)}/suggestions",
            new AddSuggestedCategoriesRequest(["spring"]),
            Web);
        using var removed = await editor.DeleteAsync($"{Categories(world.A.Slug)}/{category.Id}");
        using var tagRemoved = await editor.DeleteAsync($"{Tags(world.A.Slug)}/{tag.Id}");

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK],
            new[] { renamed.StatusCode, tagRenamed.StatusCode, offer.StatusCode, added.StatusCode, removed.StatusCode, tagRemoved.StatusCode });
    }

    // A write retried with its Idempotency-Key gets the first answer back; retried without one it is a second request, and
    // the address the first took is the answer.
    [Fact]
    public async Task A_create_is_retried_safely_with_its_key_only()
    {
        var world = await _harness.SeedAsync("pta-retry");
        using var owner = _harness.ClientFor(world.A.Owner);
        var body = new CreatePostTermRequest("Desserts", null, null);
        var key = Guid.NewGuid().ToString("N");

        using var first = await SendAsync(owner, HttpMethod.Post, Categories(world.A.Slug), body, key);
        using var keyed = await SendAsync(owner, HttpMethod.Post, Categories(world.A.Slug), body, key);
        using var bare = await SendAsync(owner, HttpMethod.Post, Categories(world.A.Slug), body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await keyed.Content.ReadAsStringAsync());
        Assert.Equal("true", keyed.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(HttpStatusCode.Conflict, bare.StatusCode);
        Assert.Equal(PostErrors.CategorySlugTaken.Code, await bare.CodeAsync());
        Assert.Single(await ListIdsAsync(owner, world.A.Slug));
    }

    // A removal retried with its key answers with its count again, rather than the 404 a second removal gets.
    [Fact]
    public async Task A_removal_retried_with_its_key_says_how_many_posts_again()
    {
        var world = await _harness.SeedAsync("pta-retry-remove");
        var made = await CreateAsync(world.A, world.A.Owner, "Desserts");
        using var owner = _harness.ClientFor(world.A.Owner);
        var key = Guid.NewGuid().ToString("N");
        var path = $"{Categories(world.A.Slug)}/{made.Id}";

        using var first = await SendAsync(owner, HttpMethod.Delete, path, null, key);
        using var keyed = await SendAsync(owner, HttpMethod.Delete, path, null, key);
        using var bare = await SendAsync(owner, HttpMethod.Delete, path, null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await keyed.Content.ReadAsStringAsync());
        Assert.Equal("true", keyed.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(HttpStatusCode.NotFound, bare.StatusCode);
        Assert.Equal(PostErrors.CategoryNotFound.Code, await bare.CodeAsync());
    }

    // One key is one caller's and one path's: the same key on the other site's route is a different request, never a
    // replay of this site's answer.
    [Fact]
    public async Task One_key_never_replays_the_other_sites_answer()
    {
        var world = await _harness.SeedAsync("pta-key-sites");
        using var shared = _harness.ClientFor(world.Shared);
        var key = Guid.NewGuid().ToString("N");

        // Shared is an Owner on B, so it may write there; on A it is an Author, so A's refusal is the role's.
        using var onB = await SendAsync(shared, HttpMethod.Post, Categories(world.B.Slug), new CreatePostTermRequest("Desserts", null, null), key);
        using var onA = await SendAsync(shared, HttpMethod.Post, Categories(world.A.Slug), new CreatePostTermRequest("Desserts", null, null), key);

        Assert.Equal(HttpStatusCode.Created, onB.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, onA.StatusCode);
        Assert.Equal("site-role-required", await onA.CodeAsync());
        Assert.False(onA.Headers.Contains("Idempotent-Replayed"));
        Assert.Empty(await ListIdsAsync(shared, world.A.Slug));
    }

    // Reading a list and changing a word have their own allowances, both the account's own across its sites; a request the
    // site policy refuses is not counted.
    [Fact]
    public async Task Each_allowance_is_one_bucket_per_account_across_its_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?>
            {
                ["RateLimits:PostTermChangesPerAccountPerMinute"] = "2",
                ["RateLimits:PostTermReadsPerAccountPerMinute"] = "2",
            });
        var world = await harness.SeedAsync("pta-limits");
        var missing = $"none-{Guid.NewGuid():N}"[..30];
        using var shared = harness.ClientFor(world.Shared);
        using var owner = harness.ClientFor(world.A.Owner);

        // Refused by the site policy, so not counted at all.
        using var refused = await shared.PostAsJsonAsync($"/api/v1/sites/{missing}/categories", new CreatePostTermRequest("No", null, null), Web);

        // Two changes on B, which Shared owns, spend that account's change allowance.
        using var onB = await shared.PostAsJsonAsync(Categories(world.B.Slug), new CreatePostTermRequest("Desserts", null, null), Web);
        using var tagOnB = await shared.PostAsJsonAsync(Tags(world.B.Slug), new CreatePostTermRequest("Quick", null, null), Web);
        using var third = await shared.PostAsJsonAsync(Categories(world.B.Slug), new CreatePostTermRequest("Breads", null, null), Web);

        // Reading has its own, so it is not spent by the changes - and the third read is refused on its own count.
        using var read = await shared.GetAsync(Categories(world.B.Slug));
        using var readAgain = await shared.GetAsync(Tags(world.B.Slug));
        using var readThird = await shared.GetAsync(Categories(world.A.Slug));

        // Another account's allowance is its own.
        using var otherAccount = await owner.PostAsJsonAsync(Categories(world.A.Slug), new CreatePostTermRequest("Desserts", null, null), Web);

        Assert.Equal(
            [
                HttpStatusCode.NotFound, HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.TooManyRequests,
                HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.Created,
            ],
            new[]
            {
                refused.StatusCode, onB.StatusCode, tagOnB.StatusCode, third.StatusCode,
                read.StatusCode, readAgain.StatusCode, readThird.StatusCode, otherAccount.StatusCode,
            });
        Assert.NotNull(third.Headers.RetryAfter);
        Assert.Equal("too-many-requests", await readThird.CodeAsync());
    }

    // The refusals a list and a write answer with, over the wire: a size or cursor the API never gave, and the conflict a
    // taken address is.
    [Fact]
    public async Task A_list_and_a_write_are_refused_over_the_wire_as_the_contract_says()
    {
        var world = await _harness.SeedAsync("pta-refusals");
        var made = await CreateAsync(world.A, world.A.Owner, "Desserts");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var tooMany = await owner.GetAsync($"{Categories(world.A.Slug)}?limit={PostTermLimits.MaxPageSize + 1}");
        using var notANumber = await owner.GetAsync($"{Categories(world.A.Slug)}?limit=abc");
        using var bentCursor = await owner.GetAsync($"{Categories(world.A.Slug)}?cursor=nonsense");
        using var taken = await owner.PostAsJsonAsync(Categories(world.A.Slug), new CreatePostTermRequest("Desserts", null, null), Web);
        using var stale = await owner.PutAsJsonAsync(
            $"{Categories(world.A.Slug)}/{made.Id}",
            new UpdatePostTermRequest("AQIDBAUGBwg=", "Puddings", null, null),
            Web);

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("validation-failed", await tooMany.CodeAsync());
        Assert.Equal(HttpStatusCode.BadRequest, notANumber.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, bentCursor.StatusCode);
        Assert.Equal("validation-failed", await bentCursor.CodeAsync());
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(PostErrors.CategorySlugTaken.Code, await taken.CodeAsync());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(PostErrors.CategoryChanged.Code, await stale.CodeAsync());
    }

    private static string Categories(string slug) => $"/api/v1/sites/{slug}/categories";

    private static string Tags(string slug) => $"/api/v1/sites/{slug}/tags";

    // Every call that names one word, with a body where one is sent.
    private static IEnumerable<(HttpMethod Method, object? Body)> Calls(PostTermDetail term) =>
    [
        (HttpMethod.Get, null),
        (HttpMethod.Put, new UpdatePostTermRequest(term.Version, "Mine now", null, null)),
        (HttpMethod.Delete, null),
    ];

    // Every route of both kinds, with a body a member would send - or, broken, one no route would take, so a refusal is
    // never the body's.
    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> AllRoutes(PostTermDetail term, bool broken = false)
    {
        var create = broken ? new CreatePostTermRequest(null, "NOT AN ADDRESS", null) : new CreatePostTermRequest("New", null, null);
        var change = broken
            ? new UpdatePostTermRequest(null, null, null, null)
            : new UpdatePostTermRequest(term.Version, "Mine now", null, null);
        var add = broken ? new AddSuggestedCategoriesRequest([]) : new AddSuggestedCategoriesRequest(["dessert"]);
        foreach (var kind in new[] { "categories", "tags" })
        {
            yield return (HttpMethod.Get, $"/{kind}", null);
            yield return (HttpMethod.Post, $"/{kind}", create);
            yield return (HttpMethod.Get, $"/{kind}/{term.Id}", null);
            yield return (HttpMethod.Put, $"/{kind}/{term.Id}", change);
            yield return (HttpMethod.Delete, $"/{kind}/{term.Id}", null);
        }

        yield return (HttpMethod.Get, "/categories/suggestions", null);
        yield return (HttpMethod.Post, "/categories/suggestions", add);
    }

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
            request.Headers.TryAddWithoutValidation(ApiIdempotency.KeyHeader, key);
        }

        return await client.SendAsync(request);
    }

    private async Task<PostTermDetail> CreateTagAsync(
        SeededSite site,
        PantryPress.Domain.Modules.Accounts.Contracts.AccountId owner,
        string name)
    {
        using var client = _harness.ClientFor(owner);
        using var response = await client.PostAsJsonAsync(Tags(site.Slug), new CreatePostTermRequest(name, null, null), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostTermDetail>(Web))!;
    }

    private async Task<PostTermDetail> CreateAsync(
        SeededSite site,
        PantryPress.Domain.Modules.Accounts.Contracts.AccountId owner,
        string name,
        string? slug = null)
    {
        using var client = _harness.ClientFor(owner);
        using var response = await client.PostAsJsonAsync(Categories(site.Slug), new CreatePostTermRequest(name, slug, null), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostTermDetail>(Web))!;
    }

    private async Task<IReadOnlyList<Guid>> ListIdsAsync(HttpClient client, string slug)
    {
        var page = await client.GetFromJsonAsync<PostTermPage>(Categories(slug), Web);
        return [.. page!.Items.Select(i => i.Id)];
    }

    private async Task<string> StateAsync(TwoSiteWorld world) =>
        await StateOfAsync(world.A.Id) + "\n" + await StateOfAsync(world.B.Id);

    private async Task<string> StateOfAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        var terms = await db.Set<PostTerm>().AsNoTracking().OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.Kind, t.Name, t.Slug, t.Description, t.Version, t.UpdatedAt }).ToListAsync();
        var links = await db.Set<PostTermLink>().AsNoTracking().OrderBy(l => l.PostId).ThenBy(l => l.PostTermId)
            .Select(l => new { l.PostId, l.PostTermId, l.Position }).ToListAsync();
        return JsonSerializer.Serialize(new { terms, links });
    }
}
