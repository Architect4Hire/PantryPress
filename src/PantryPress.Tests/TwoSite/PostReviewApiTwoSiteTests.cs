using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.17: the review workflow and the review policy over ApiService in the two-site world (tenancy.md, "Two-site test"),
// with the real account check. The other site's post is answered exactly as an unknown id on every review route, and so is
// the shared account's own post there; nobody outside a site reaches any of them; a policy set on one site binds that
// site's Authors alone, and is audited under that site; a twin post is submitted, approved, and returned on its own site
// alone; and the routes' policies keep Authors from approving or returning.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReviewApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private static readonly string[] ReviewRoutes = ["submit", "approve", "return"];

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_other_sites_post_is_answered_as_an_unknown_one_on_every_route()
    {
        var world = await _harness.SeedAsync("pra-other");
        await ConfirmAsync(world.A.Owner);
        await ConfirmAsync(world.B.Owner);
        var onB = await CreateAsync(world.B, world.B.Owner);
        var submitted = await ReadAsync<PostReviewed>(await SendAsync(_harness.ClientFor(world.B.Owner), Route(world.B.Slug, onB.Id, "submit"), onB.Version));
        using var client = _harness.ClientFor(world.A.Owner);

        foreach (var route in ReviewRoutes)
        {
            using var theirs = await SendAsync(client, Route(world.A.Slug, onB.Id, route), submitted.Current.Version);
            using var nobodys = await SendAsync(client, Route(world.A.Slug, Guid.NewGuid(), route), submitted.Current.Version);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        var row = await RowAsync(world.B, onB.Id);
        Assert.Equal((PostStatus.Draft, PostReviewState.Submitted), (row.Status, row.ReviewState));
    }

    // Where the role alone would let it through: the shared account is an Author on A and wrote a post on B.
    [Fact]
    public async Task The_shared_accounts_own_post_on_the_other_site_is_unknown_here()
    {
        var world = await _harness.SeedAsync("pra-own-other");
        await ConfirmAsync(world.Shared);
        var onB = await CreateAsync(world.B, world.Shared);
        using var shared = _harness.ClientFor(world.Shared);

        using var theirs = await SendAsync(shared, Route(world.A.Slug, onB.Id, "submit"), onB.Version);
        using var nobodys = await SendAsync(shared, Route(world.A.Slug, Guid.NewGuid(), "submit"), onB.Version);

        await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        Assert.Equal(PostReviewState.None, (await RowAsync(world.B, onB.Id)).ReviewState);
    }

    [Fact]
    public async Task Nobody_outside_the_site_reaches_any_route()
    {
        var world = await _harness.SeedAsync("pra-outside");
        var onA = await CreateAsync(world.A, world.A.Owner);

        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
        {
            foreach (var account in new[] { world.Stranger, world.SuspendedOnA, world.B.Owner })
            {
                using var client = _harness.ClientFor(account);
                foreach (var route in ReviewRoutes)
                {
                    using var onSite = await SendAsync(client, Route(world.A.Slug, onA.Id, route), onA.Version);
                    using var onNone = await SendAsync(client, Route("pra-nowhere", onA.Id, route), onA.Version);

                    await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
                }

                using var policyOnSite = await SetPolicyAsync(client, world.A.Slug, true);
                using var policyOnNone = await SetPolicyAsync(client, "pra-nowhere", true);
                await TwoSiteChecks.AssertIndistinguishableAsync(policyOnSite, policyOnNone, HttpStatusCode.NotFound, "site-not-found");
            }
        });

        Assert.Equal(PostReviewState.None, (await RowAsync(world.A, onA.Id)).ReviewState);
        Assert.False(await PolicyAsync(world.A));
    }

    // The routes' policies: an Author submits, but neither approves nor returns, nor sets the policy; an Editor reviews but
    // does not set the policy either.
    [Fact]
    public async Task Only_editors_and_owners_review_and_only_owners_set_the_policy()
    {
        var world = await _harness.SeedAsync("pra-roles");
        await ConfirmAsync(world.A.Author);
        await ConfirmAsync(world.A.Editor);
        var post = await CreateAsync(world.A, world.A.Author);
        using var author = _harness.ClientFor(world.A.Author);
        using var editor = _harness.ClientFor(world.A.Editor);
        var submitted = await ReadAsync<PostReviewed>(await SendAsync(author, Route(world.A.Slug, post.Id, "submit"), post.Version));

        foreach (var route in new[] { "approve", "return" })
        {
            using var refused = await SendAsync(author, Route(world.A.Slug, post.Id, route), submitted.Current.Version);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("site-role-required", await refused.CodeAsync());
        }

        foreach (var client in new[] { author, editor })
        {
            using var refused = await SetPolicyAsync(client, world.A.Slug, true);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("site-role-required", await refused.CodeAsync());
        }

        var returned = await ReadAsync<PostReviewed>(await SendAsync(editor, Route(world.A.Slug, post.Id, "return"), submitted.Current.Version, note: "Shorter, please."));
        Assert.Equal((PostReviewState.Returned, "Shorter, please."), (returned.Current.Review, returned.Current.ReviewNote));
    }

    // A policy set on A binds A's Authors alone: the shared account, an Author on A, is refused there; on B, where it is an
    // Owner of a blog that asks nothing, it publishes. The change is audited under A, and B's site says it asks nothing.
    [Fact]
    public async Task A_policy_binds_its_own_sites_authors_alone_and_is_audited_there()
    {
        var world = await _harness.SeedAsync("pra-policy");
        await ConfirmAsync(world.Shared);
        using var ownerOfA = _harness.ClientFor(world.A.Owner);
        using var shared = _harness.ClientFor(world.Shared);

        // A write to the tenant root: B's row, members, and hosts stay exactly as they were.
        SiteReviewPolicy set = null!;
        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.B.Id, async () =>
            set = await ReadAsync<SiteReviewPolicy>(await SetPolicyAsync(ownerOfA, world.A.Slug, true)));
        Assert.Equal((true, true), (set.ReviewRequired, set.Changed));

        var onA = await CreateAsync(world.A, world.Shared);
        var onB = await CreateAsync(world.B, world.Shared);
        using (var refused = await SendAsync(shared, Route(world.A.Slug, onA.Id, "publish"), onA.Version))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(PostErrors.ReviewRequired.Code, await refused.CodeAsync());
        }

        var published = await ReadAsync<PostPublished>(await SendAsync(shared, Route(world.B.Slug, onB.Id, "publish"), onB.Version));
        Assert.Equal(PostStatus.Publishing, published.Current.Status);

        Assert.True((await shared.GetFromJsonAsync<SiteDetail>($"/api/v1/sites/{world.A.Slug}", Web))!.ReviewRequired);
        Assert.False((await shared.GetFromJsonAsync<SiteDetail>($"/api/v1/sites/{world.B.Slug}", Web))!.ReviewRequired);
        Assert.False(await PolicyAsync(world.B));
        var entry = Assert.Single(await AuditAsync(world.A));
        Assert.Equal((world.A.Id.Value, "review:off->on"), (entry.SiteId, entry.Reason));
        Assert.Empty(await AuditAsync(world.B));
    }

    // The shared account owns B and is an Author on A: it sets B's policy and only B's, and A's is not its to set.
    [Fact]
    public async Task The_shared_account_sets_the_policy_of_the_site_it_owns_alone()
    {
        var world = await _harness.SeedAsync("pra-shared-policy");
        using var shared = _harness.ClientFor(world.Shared);

        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
        {
            using (var refused = await SetPolicyAsync(shared, world.A.Slug, true))
            {
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
                Assert.Equal("site-role-required", await refused.CodeAsync());
            }

            var set = await ReadAsync<SiteReviewPolicy>(await SetPolicyAsync(shared, world.B.Slug, true));
            Assert.True(set.Changed);
        });

        Assert.False(await PolicyAsync(world.A));
        Assert.True(await PolicyAsync(world.B));
        Assert.Empty(await AuditAsync(world.A));
        Assert.Single(await AuditAsync(world.B));
    }

    // Twins: the same id on both sites. A's is submitted, returned, submitted again, and approved; B's never moves.
    [Fact]
    public async Task A_twin_post_is_reviewed_on_its_own_site_alone()
    {
        var world = await _harness.SeedAsync("pra-twin");
        await ConfirmAsync(world.A.Author);
        await ConfirmAsync(world.A.Owner);
        var id = new PostId(Guid.NewGuid());
        foreach (var site in new[] { world.A, world.B })
        {
            var twin = PostRows.NewPost(id, "twin");
            twin.Status = PostStatus.Draft;
            twin.FirstPublishedAt = null;
            twin.AuthorAccountId = site.Author;
            await _harness.ChangeAsync(site.Id, db => db.Add(twin));
        }

        var before = await RowAsync(world.B, id.Value);
        using var author = _harness.ClientFor(world.A.Author);
        using var owner = _harness.ClientFor(world.A.Owner);
        var path = (string action) => Route(world.A.Slug, id.Value, action);

        var first = await ReadAsync<PostReviewed>(await SendAsync(author, path("submit"), VersionOf(await RowAsync(world.A, id.Value))));
        var back = await ReadAsync<PostReviewed>(await SendAsync(owner, path("return"), first.Current.Version, note: "Again"));
        var second = await ReadAsync<PostReviewed>(await SendAsync(author, path("submit"), back.Current.Version));
        var approved = await ReadAsync<PostPublished>(await SendAsync(owner, path("approve"), second.Current.Version));

        Assert.Equal((PostStatus.Publishing, PostReviewState.None), (approved.Current.Status, approved.Current.Review));
        var after = await RowAsync(world.B, id.Value);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal((PostStatus.Draft, PostReviewState.None), (after.Status, after.ReviewState));
    }

    // A reviewer's queue lists only its own site's posts waiting, never the twin site's.
    [Fact]
    public async Task The_review_queue_lists_its_own_sites_posts_alone()
    {
        var world = await _harness.SeedAsync("pra-queue");
        await ConfirmAsync(world.A.Owner);
        await ConfirmAsync(world.B.Owner);
        var onA = await CreateAsync(world.A, world.A.Owner);
        var onB = await CreateAsync(world.B, world.B.Owner);
        await ReadAsync<PostReviewed>(await SendAsync(_harness.ClientFor(world.A.Owner), Route(world.A.Slug, onA.Id, "submit"), onA.Version));
        await ReadAsync<PostReviewed>(await SendAsync(_harness.ClientFor(world.B.Owner), Route(world.B.Slug, onB.Id, "submit"), onB.Version));

        using var client = _harness.ClientFor(world.A.Owner);
        var page = (await client.GetFromJsonAsync<PostSummaryPage>($"/api/v1/sites/{world.A.Slug}/posts?review=submitted", Web))!;

        Assert.Equal([onA.Id], page.Items.Select(p => p.Id));
    }

    // The shared account's own post waiting on B never shows in its queue on A, where it is an Author.
    [Fact]
    public async Task The_shared_accounts_queue_here_holds_none_of_its_posts_there()
    {
        var world = await _harness.SeedAsync("pra-shared-queue");
        await ConfirmAsync(world.Shared);
        var onB = await CreateAsync(world.B, world.Shared);
        using var shared = _harness.ClientFor(world.Shared);
        await ReadAsync<PostReviewed>(await SendAsync(shared, Route(world.B.Slug, onB.Id, "submit"), onB.Version));

        var onA = (await shared.GetFromJsonAsync<PostSummaryPage>($"/api/v1/sites/{world.A.Slug}/posts?review=submitted", Web))!;
        var onBPage = (await shared.GetFromJsonAsync<PostSummaryPage>($"/api/v1/sites/{world.B.Slug}/posts?review=submitted", Web))!;

        Assert.Empty(onA.Items);
        Assert.Equal([onB.Id], onBPage.Items.Select(p => p.Id));
    }

    // A key replays an approval's answer; a keyless retry finds nothing waiting.
    [Fact]
    public async Task A_key_replays_an_approval_and_a_keyless_retry_finds_nothing_waiting()
    {
        var world = await _harness.SeedAsync("pra-replay");
        await ConfirmAsync(world.A.Owner);
        var post = await CreateAsync(world.A, world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);
        var submitted = await ReadAsync<PostReviewed>(await SendAsync(client, Route(world.A.Slug, post.Id, "submit"), post.Version));

        var key = Guid.NewGuid().ToString("N");
        var first = await ReadAsync<PostPublished>(await SendAsync(client, Route(world.A.Slug, post.Id, "approve"), submitted.Current.Version, key));
        using var replayed = await SendAsync(client, Route(world.A.Slug, post.Id, "approve"), submitted.Current.Version, key);
        using var keyless = await SendAsync(client, Route(world.A.Slug, post.Id, "approve"), submitted.Current.Version);

        Assert.True(replayed.Headers.TryGetValues(PantryPress.ApiService.Hosting.ApiIdempotency.ReplayedHeader, out var marks) && marks.Single() == "true");
        Assert.Equal(first.Revision, (await replayed.Content.ReadFromJsonAsync<PostPublished>(Web))!.Revision);
        Assert.Equal(HttpStatusCode.Conflict, keyless.StatusCode);
        Assert.Equal(PostErrors.PostNotSubmitted.Code, await keyless.CodeAsync());
    }

    // The review routes spend the publish routes' one allowance, across sites.
    [Fact]
    public async Task The_review_routes_share_the_publish_allowance_across_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostPublishesPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("pra-limits");
        using var owner = harness.ClientFor(world.Shared);

        using var first = await SendAsync(owner, Route(world.A.Slug, Guid.NewGuid(), "submit"), "AAAAAAAAAAE=");
        using var second = await SendAsync(owner, Route(world.B.Slug, Guid.NewGuid(), "approve"), "AAAAAAAAAAE=");
        using var third = await SendAsync(owner, Route(world.B.Slug, Guid.NewGuid(), "return"), "AAAAAAAAAAE=");

        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
    }

    private static string Route(string slug, Guid post, string action) => $"/api/v1/sites/{slug}/posts/{post:D}/{action}";

    private static string VersionOf(Post row) => Convert.ToBase64String(row.Version);

    // Every route reads its body as its own record; the return's note is ignored by the others' binder.
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string version, string? key = null, string? note = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new ReturnPostBody(version, note), options: Web),
        };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SetPolicyAsync(HttpClient client, string slug, bool required) =>
        client.PutAsJsonAsync($"/api/v1/sites/{slug}/review-policy", new SetReviewPolicyRequest(required), Web);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>(Web))!;
        }
    }

    private async Task<PostDetail> CreateAsync(SeededSite site, AccountId account)
    {
        using var client = _harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync($"/api/v1/sites/{site.Slug}/posts", PostRows.Content(), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<Post> RowAsync(SeededSite site, Guid post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == new PostId(post));
    }

    private async Task<bool> PolicyAsync(SeededSite site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database
            .SqlQuery<bool>($"SELECT [ReviewRequired] AS [Value] FROM [Sites] WHERE [Id] = {site.Id.Value}")
            .SingleAsync();
    }

    // The audit log is an operator table with no site filter, so each entry's site is its own column.
    private async Task<List<AuditEntry>> AuditAsync(SeededSite site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<AuditEntry>()
            .AsNoTracking()
            .Where(e => e.Action == SiteAudit.ReviewPolicyChanged && e.SiteId == site.Id.Value)
            .ToListAsync();
    }

    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"review-api-{account.Value:N}@example.com";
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
