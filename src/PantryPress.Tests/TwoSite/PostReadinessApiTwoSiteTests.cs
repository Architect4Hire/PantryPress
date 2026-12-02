using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;
using PantryPress.Tests.Recipes;

namespace PantryPress.Tests.TwoSite;

// PP5.13: the readiness route over ApiService in the two-site world (tenancy.md, "Two-site test"), with the real account
// check behind it. The other site's post is answered exactly as an unknown id; an author reaches only their own post's
// readiness; each site's answer names only its own recipe; ACCT-001 is decided by the caller's own confirmed address; the
// wire carries kebab-case codes; and the route's allowance is the account's across sites, apart from the post reads.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReadinessApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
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
    public async Task The_other_sites_post_is_answered_as_an_unknown_one()
    {
        var world = await _harness.SeedAsync("pra-other");
        var onB = await CreateAsync(_harness, world.B, world.B.Owner, PostRows.Content());
        using var client = _harness.ClientFor(world.A.Owner);

        using var theirs = await client.GetAsync(Readiness(world.A.Slug, onB.Id));
        using var nobodys = await client.GetAsync(Readiness(world.A.Slug, Guid.NewGuid()));

        await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
    }

    // The shared account is an Author on A: the editor's post there is no post to them, answered as an unknown id, while
    // their own is answered. On B, where they are the Owner, they reach B's post.
    [Fact]
    public async Task An_author_reaches_only_their_own_posts_readiness()
    {
        var world = await _harness.SeedAsync("pra-author");
        var editors = await CreateAsync(_harness, world.A, world.A.Editor, PostRows.Content(slug: "editors"));
        var own = await CreateAsync(_harness, world.A, world.Shared, PostRows.Content(slug: "own"));
        var onB = await CreateAsync(_harness, world.B, world.B.Editor, PostRows.Content(slug: "editors"));
        using var shared = _harness.ClientFor(world.Shared);

        using var theirs = await shared.GetAsync(Readiness(world.A.Slug, editors.Id));
        using var nobodys = await shared.GetAsync(Readiness(world.A.Slug, Guid.NewGuid()));
        await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);

        Assert.Equal(own.Id, (await ReadAsync(shared, world.A.Slug, own.Id)).PostId);
        Assert.Equal(onB.Id, (await ReadAsync(shared, world.B.Slug, onB.Id)).PostId);
    }

    [Fact]
    public async Task Each_sites_answer_names_only_its_own_recipe()
    {
        var world = await _harness.SeedAsync("pra-recipes");
        RecipeRowSet ours = null!;
        RecipeRowSet theirs = null!;
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            ours = RecipeRows.Add(db);
            ours.Recipe.Title = "Ours";
            ours.Recipe.Summary = null;
            ours.Recipe.VideoUrl = null;
        });
        await _harness.ChangeAsync(world.B.Id, db =>
        {
            theirs = RecipeRows.Add(db);
            theirs.Recipe.Title = "Theirs";
            theirs.Recipe.Summary = null;
            theirs.Recipe.VideoUrl = null;
        });
        var onA = await CreateAsync(_harness, world.A, world.A.Owner, PostRows.Content(body: PostRows.WithRecipeCard(ours.Recipe.Id.Value)));
        var onB = await CreateAsync(_harness, world.B, world.B.Owner, PostRows.Content(body: PostRows.WithRecipeCard(theirs.Recipe.Id.Value)));

        foreach (var (site, owner, post, recipe, other) in new[]
        {
            (world.A, world.A.Owner, onA, ours, theirs),
            (world.B, world.B.Owner, onB, theirs, ours),
        })
        {
            using var client = _harness.ClientFor(owner);
            using var response = await client.GetAsync(Readiness(site.Slug, post.Id));
            var text = await response.Content.ReadAsStringAsync();
            var readiness = JsonSerializer.Deserialize<PostReadiness>(text, Web)!;

            var gap = Assert.Single(readiness.Items, i => i.Code == PostReadinessCode.RecipeSearchGap);
            Assert.Equal((recipe.Recipe.Id.Value, RecipeJsonLdIssue.DescriptionMissing), (gap.RecipeId!.Value, gap.RecipeIssue!.Value));
            Assert.DoesNotContain(other.Recipe.Id.Value.ToString("D"), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(other.Recipe.Title, text, StringComparison.Ordinal);
        }
    }

    // ACCT-001 through the real account check: the seeded accounts have no confirmed address, so publishing is blocked
    // for them, and once the caller's own address is confirmed it is not - whatever anyone else's is.
    [Fact]
    public async Task The_callers_own_confirmed_address_decides_the_blocking_item()
    {
        var world = await _harness.SeedAsync("pra-email");
        var post = await CreateAsync(_harness, world.A, world.A.Owner, PostRows.Content());
        using var owner = _harness.ClientFor(world.A.Owner);
        using var editor = _harness.ClientFor(world.A.Editor);

        using var before = await owner.GetAsync(Readiness(world.A.Slug, post.Id));
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        using (var wire = JsonDocument.Parse(await before.Content.ReadAsStringAsync()))
        {
            Assert.False(wire.RootElement.GetProperty("ready").GetBoolean());

            // The post has no featured image either (PP6.1b), a warning that comes after the blocking item.
            var items = wire.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(["email-not-verified", "featured-image-missing"], items.Select(i => i.GetProperty("code").GetString()));
            var item = items[0];
            Assert.Equal("email-not-verified", item.GetProperty("code").GetString());
            Assert.Equal("blocking", item.GetProperty("severity").GetString());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("path").ValueKind);
            Assert.Equal(JsonValueKind.Null, item.GetProperty("recipeId").ValueKind);
            Assert.Equal(JsonValueKind.Null, item.GetProperty("recipeIssue").ValueKind);
        }

        await ConfirmAsync(world.A.Owner);

        var ready = await ReadAsync(owner, world.A.Slug, post.Id);
        Assert.True(ready.Ready);
        Assert.Equal([PostReadinessCode.FeaturedImageMissing], ready.Items.Select(i => i.Code));
        Assert.Equal(post.Version, ready.Version);
        Assert.False((await ReadAsync(editor, world.A.Slug, post.Id)).Ready);
    }

    [Fact]
    public async Task A_post_in_the_trash_is_put_back_first()
    {
        var world = await _harness.SeedAsync("pra-trash");
        var post = await CreateAsync(_harness, world.A, world.A.Owner, PostRows.Content());
        using var client = _harness.ClientFor(world.A.Owner);
        using (var deleted = await client.DeleteAsync($"{Posts(world.A.Slug)}/{post.Id:D}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var response = await client.GetAsync(Readiness(world.A.Slug, post.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(PostErrors.PostDeleted.Code, await response.CodeAsync());
    }

    // The allowance is the account's across its sites, and it is the readiness check's own: spending it leaves the post
    // reads the editor needs.
    [Fact]
    public async Task The_readiness_allowance_is_the_accounts_across_sites_and_its_own()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostReadinessChecksPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("pra-limits");
        var onB = await CreateAsync(harness, world.B, world.Shared, PostRows.Content());
        var onA = await CreateAsync(harness, world.A, world.Shared, PostRows.Content());
        using var shared = harness.ClientFor(world.Shared);

        for (var i = 0; i < 2; i++)
        {
            using var checkedB = await shared.GetAsync(Readiness(world.B.Slug, onB.Id));
            Assert.Equal(HttpStatusCode.OK, checkedB.StatusCode);
        }

        using var third = await shared.GetAsync(Readiness(world.A.Slug, onA.Id));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);

        using var read = await shared.GetAsync($"{Posts(world.A.Slug)}/{onA.Id:D}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    // Nobody outside site A - a stranger, a member suspended on A (an Editor on B), and B's own Owner and Author - hears
    // anything about A's post that tells A from a site that is not there, and the tenant root is left as it was.
    [Fact]
    public async Task Nobody_outside_the_site_hears_its_posts_readiness()
    {
        var world = await _harness.SeedAsync("pra-outside");
        var onA = await CreateAsync(_harness, world.A, world.A.Owner, PostRows.Content());

        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
        {
            foreach (var account in new[] { world.Stranger, world.SuspendedOnA, world.B.Owner, world.B.Author })
            {
                using var client = _harness.ClientFor(account);
                using var onSite = await client.GetAsync(Readiness(world.A.Slug, onA.Id));
                using var onNone = await client.GetAsync(Readiness("pra-nowhere", onA.Id));

                await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
            }
        });
    }

    // The trash is told apart from an unknown post only to a caller who reaches the post: B's post in the trash is no post
    // on A, and someone else's post in A's trash is no post to an Author there.
    [Fact]
    public async Task A_post_in_the_trash_is_unknown_to_whoever_cannot_reach_it()
    {
        var world = await _harness.SeedAsync("pra-trash-hidden");
        var onB = await CreateAsync(_harness, world.B, world.B.Owner, PostRows.Content());
        var editors = await CreateAsync(_harness, world.A, world.A.Editor, PostRows.Content(slug: "editors"));
        foreach (var (site, owner, post) in new[] { (world.B, world.B.Owner, onB), (world.A, world.A.Owner, editors) })
        {
            using var client = _harness.ClientFor(owner);
            using var deleted = await client.DeleteAsync($"{Posts(site.Slug)}/{post.Id:D}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        foreach (var (account, post) in new[] { (world.A.Owner, onB.Id), (world.Shared, editors.Id) })
        {
            using var client = _harness.ClientFor(account);
            using var trashed = await client.GetAsync(Readiness(world.A.Slug, post));
            using var unknown = await client.GetAsync(Readiness(world.A.Slug, Guid.NewGuid()));

            await TwoSiteChecks.AssertIndistinguishableAsync(trashed, unknown, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }
    }

    // An answer names the version it checked, so one about words since changed is told from a fresh one.
    [Fact]
    public async Task A_check_after_a_save_names_the_new_version_and_the_new_words()
    {
        var world = await _harness.SeedAsync("pra-saved");
        var post = await CreateAsync(_harness, world.A, world.A.Owner, PostRows.Content());
        using var client = _harness.ClientFor(world.A.Owner);
        var first = await ReadAsync(client, world.A.Slug, post.Id);

        using var saved = await client.PutAsJsonAsync(
            $"{Posts(world.A.Slug)}/{post.Id:D}",
            new UpdatePostRequest(post.Version, PostRows.Content(title: "Lemon tart by [[you]]", slug: post.Slug, authorId: post.AuthorId)),
            Web);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var second = await ReadAsync(client, world.A.Slug, post.Id);

        Assert.Equal(post.Version, first.Version);
        Assert.NotEqual(first.Version, second.Version);
        Assert.DoesNotContain(first.Items, i => i.Code == PostReadinessCode.PlaceholderLeft);
        Assert.Contains(second.Items, i => i is { Code: PostReadinessCode.PlaceholderLeft, Path: "title" });
    }

    // What the site policy refuses, and the post reads, never spend the readiness allowance.
    [Fact]
    public async Task Refused_requests_and_post_reads_never_spend_the_readiness_allowance()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostReadinessChecksPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("pra-unspent");
        var onA = await CreateAsync(harness, world.A, world.Shared, PostRows.Content());
        using var shared = harness.ClientFor(world.Shared);

        for (var i = 0; i < 3; i++)
        {
            using var nowhere = await shared.GetAsync(Readiness("pra-nowhere", onA.Id));
            Assert.Equal(HttpStatusCode.NotFound, nowhere.StatusCode);
            using var read = await shared.GetAsync($"{Posts(world.A.Slug)}/{onA.Id:D}");
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            using var checkedA = await shared.GetAsync(Readiness(world.A.Slug, onA.Id));
            Assert.Equal(HttpStatusCode.OK, checkedA.StatusCode);
        }

        using var third = await shared.GetAsync(Readiness(world.A.Slug, onA.Id));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    private static string Posts(string slug) => $"/api/v1/sites/{slug}/posts";

    private static string Readiness(string slug, Guid post) => $"{Posts(slug)}/{post:D}/readiness";

    private static async Task<PostReadiness> ReadAsync(HttpClient client, string slug, Guid post)
    {
        using var response = await client.GetAsync(Readiness(slug, post));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostReadiness>(Web))!;
    }

    private static async Task<PostDetail> CreateAsync(TwoSiteHarness harness, SeededSite site, AccountId account, PostContent content)
    {
        using var client = harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync(Posts(site.Slug), content, Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    // An account row for a seeded account, its address confirmed, as UnconfirmedSiteLimitTests makes one.
    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"ready-{account.Value:N}@example.com";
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
