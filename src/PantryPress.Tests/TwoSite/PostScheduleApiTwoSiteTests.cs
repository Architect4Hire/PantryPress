using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.16: setting a post for later and cancelling it over ApiService in the two-site world (tenancy.md, "Two-site test"),
// with the real account check. The other site's post is answered exactly as an unknown id on both routes, and so is the
// shared account's own post there; nobody outside a site reaches either; a twin post with the same id is set on its own
// site alone, in that site's zone, with its message carrying that site; and a schedule needs the caller's own confirmed
// address.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostScheduleApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    // The API runs on the real clock, so the time asked for is a month from now, at noon in the site's zone.
    private string _date = string.Empty;

    public async Task InitializeAsync()
    {
        _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);
        await using var scope = _harness.Scope();
        var now = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow;
        _date = PostScheduling.WriteDate(DateOnly.FromDateTime(now.UtcDateTime.AddDays(30)));
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_other_sites_post_is_answered_as_an_unknown_one_on_both_routes()
    {
        var world = await _harness.SeedAsync("psa-other");
        await ConfirmAsync(world.A.Owner);
        var onB = await CreateAsync(world.B, world.B.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        foreach (var route in new[] { "schedule", "unschedule" })
        {
            using var theirs = await SendAsync(client, Route(world.A.Slug, onB.Id, route), onB.Version);
            using var nobodys = await SendAsync(client, Route(world.A.Slug, Guid.NewGuid(), route), onB.Version);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.B, onB.Id)).Status);
        Assert.Empty(await DueMessagesAsync(onB.Id));
    }

    // Where the role alone would let it through: the shared account is an Author on A and wrote a post on B.
    [Fact]
    public async Task The_shared_accounts_own_post_on_the_other_site_is_unknown_here()
    {
        var world = await _harness.SeedAsync("psa-own-other");
        await ConfirmAsync(world.Shared);
        var onB = await CreateAsync(world.B, world.Shared);
        using var shared = _harness.ClientFor(world.Shared);

        foreach (var route in new[] { "schedule", "unschedule" })
        {
            using var theirs = await SendAsync(shared, Route(world.A.Slug, onB.Id, route), onB.Version);
            using var nobodys = await SendAsync(shared, Route(world.A.Slug, Guid.NewGuid(), route), onB.Version);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.B, onB.Id)).Status);
    }

    // Twins: the same id on both sites. A's is set for later in A's zone, with A's site on its message; B's twin is untouched.
    [Fact]
    public async Task A_twin_post_is_set_on_its_own_site_alone()
    {
        var world = await _harness.SeedAsync("psa-twin");
        await ConfirmAsync(world.A.Owner);
        var id = new PostId(Guid.NewGuid());
        foreach (var site in new[] { world.A, world.B })
        {
            var twin = PostRows.NewPost(id, "twin");
            twin.Status = PostStatus.Draft;
            twin.FirstPublishedAt = null;
            twin.AuthorAccountId = site.Owner;
            await _harness.ChangeAsync(site.Id, db => db.Add(twin));
        }

        var before = await RowAsync(world.B, id.Value);
        using var client = _harness.ClientFor(world.A.Owner);
        using var response = await SendAsync(client, Route(world.A.Slug, id.Value, "schedule"), VersionOf(await RowAsync(world.A, id.Value)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var wire = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Equal("scheduled", wire.RootElement.GetProperty("current").GetProperty("status").GetString());
            Assert.Equal("America/Chicago", wire.RootElement.GetProperty("timeZone").GetString());
        }

        var after = await RowAsync(world.B, id.Value);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(PostStatus.Draft, after.Status);
        Assert.Equal(world.A.Id.Value, Assert.Single(await DueMessagesAsync(id.Value)).SiteId);
    }

    // Each site's zone is its own: B in Kolkata, A in Chicago. The same local time on each twin is two different instants,
    // each read in the zone of the site the route named, each message filed under its own site.
    [Fact]
    public async Task Each_site_reads_the_time_in_its_own_zone()
    {
        var world = await _harness.SeedAsync("psa-zones");
        await ConfirmAsync(world.A.Owner);
        await ConfirmAsync(world.B.Owner);
        await SetZoneAsync(world.B, "Asia/Kolkata");
        var id = new PostId(Guid.NewGuid());
        foreach (var site in new[] { world.A, world.B })
        {
            var twin = PostRows.NewPost(id, "twin");
            twin.Status = PostStatus.Draft;
            twin.FirstPublishedAt = null;
            twin.AuthorAccountId = site.Owner;
            await _harness.ChangeAsync(site.Id, db => db.Add(twin));
        }

        using var onA = _harness.ClientFor(world.A.Owner);
        using var onB = _harness.ClientFor(world.B.Owner);
        var a = await ReadAsync<PostScheduled>(await SendAsync(onA, Route(world.A.Slug, id.Value, "schedule"), VersionOf(await RowAsync(world.A, id.Value))));
        var b = await ReadAsync<PostScheduled>(await SendAsync(onB, Route(world.B.Slug, id.Value, "schedule"), VersionOf(await RowAsync(world.B, id.Value))));

        Assert.Equal(("America/Chicago", "Asia/Kolkata"), (a.TimeZone, b.TimeZone));
        Assert.Equal(("12:00", "12:00"), (a.LocalTime, b.LocalTime));
        Assert.NotEqual(a.ScheduledAt, b.ScheduledAt);
        var messages = await DueMessagesAsync(id.Value);
        Assert.Equal(a.ScheduledAt, Assert.Single(messages, m => m.SiteId == world.A.Id.Value).AvailableAt);
        Assert.Equal(b.ScheduledAt, Assert.Single(messages, m => m.SiteId == world.B.Id.Value).AvailableAt);
    }

    // The problem a live post's schedule answers, as a caller reads it; and a key replays its own answer.
    [Fact]
    public async Task A_live_post_is_refused_plainly_and_a_key_replays_its_answer()
    {
        var world = await _harness.SeedAsync("psa-live");
        await ConfirmAsync(world.A.Owner);
        var live = PostRows.NewPost(slug: "live");
        live.AuthorAccountId = world.A.Owner;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(live));
        var draft = await CreateAsync(world.A, world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        using (var refused = await SendAsync(client, Route(world.A.Slug, live.Id.Value, "schedule"), VersionOf(await RowAsync(world.A, live.Id.Value))))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
            Assert.Equal(PostErrors.PostAlreadyLive.Code, await refused.CodeAsync());
        }

        var key = Guid.NewGuid().ToString("N");
        var first = await ReadAsync<PostScheduled>(await SendAsync(client, Route(world.A.Slug, draft.Id, "schedule"), draft.Version, key));
        using var replayed = await SendAsync(client, Route(world.A.Slug, draft.Id, "schedule"), draft.Version, key);

        Assert.True(replayed.Headers.TryGetValues(PantryPress.ApiService.Hosting.ApiIdempotency.ReplayedHeader, out var marks) && marks.Single() == "true");
        var replay = (await replayed.Content.ReadFromJsonAsync<PostScheduled>(Web))!;
        Assert.Equal((first.Changed, first.ScheduledAt, first.Current.Version), (replay.Changed, replay.ScheduledAt, replay.Current.Version));
        Assert.Single(await DueMessagesAsync(draft.Id));
    }

    [Fact]
    public async Task Nobody_outside_the_site_reaches_either_route()
    {
        var world = await _harness.SeedAsync("psa-outside");
        var onA = await CreateAsync(world.A, world.A.Owner);

        await TwoSiteChecks.AssertTenantRootUnchangedAsync(_harness.Services, world.A.Id, async () =>
        {
            foreach (var account in new[] { world.Stranger, world.SuspendedOnA, world.B.Owner })
            {
                using var client = _harness.ClientFor(account);
                foreach (var route in new[] { "schedule", "unschedule" })
                {
                    using var onSite = await SendAsync(client, Route(world.A.Slug, onA.Id, route), onA.Version);
                    using var onNone = await SendAsync(client, Route("psa-nowhere", onA.Id, route), onA.Version);

                    await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
                }
            }
        });

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, onA.Id)).Status);
    }

    // ACCT-001 through the real account check; a cancel needs no address, and a second one changes nothing.
    [Fact]
    public async Task A_schedule_needs_the_callers_confirmed_address_and_a_cancel_is_safe_to_repeat()
    {
        var world = await _harness.SeedAsync("psa-email");
        var post = await CreateAsync(world.A, world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);

        using (var refused = await SendAsync(client, Route(world.A.Slug, post.Id, "schedule"), post.Version))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(AccountErrors.EmailNotVerified.Code, await refused.CodeAsync());
        }

        await ConfirmAsync(world.A.Owner);
        var set = await ReadAsync<PostScheduled>(await SendAsync(client, Route(world.A.Slug, post.Id, "schedule"), post.Version));
        var cancelled = await ReadAsync<PostUnscheduled>(await SendAsync(client, Route(world.A.Slug, post.Id, "unschedule"), set.Current.Version));
        var again = await ReadAsync<PostUnscheduled>(await SendAsync(client, Route(world.A.Slug, post.Id, "unschedule"), set.Current.Version));

        Assert.True(cancelled.Changed);
        Assert.False(again.Changed);
        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, post.Id)).Status);
    }

    // Schedule and cancel spend the publish routes' one allowance, across sites: refused ones count, reads do not.
    [Fact]
    public async Task The_schedule_routes_share_the_publish_allowance_across_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostPublishesPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("psa-limits");
        using var owner = harness.ClientFor(world.Shared);
        using var create = await owner.PostAsJsonAsync($"/api/v1/sites/{world.A.Slug}/posts", PostRows.Content(), Web);
        var onA = (await create.Content.ReadFromJsonAsync<PostDetail>(Web))!;

        // Unconfirmed, so the schedule is refused - but it is still spent.
        using var first = await SendAsync(owner, Route(world.A.Slug, onA.Id, "schedule"), onA.Version);
        using var second = await SendAsync(owner, Route(world.B.Slug, Guid.NewGuid(), "publish"), onA.Version);
        using var third = await SendAsync(owner, Route(world.A.Slug, onA.Id, "unschedule"), onA.Version);
        using var read = await owner.GetAsync($"/api/v1/sites/{world.A.Slug}/posts/{onA.Id:D}");

        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private static string Route(string slug, Guid post, string action) => $"/api/v1/sites/{slug}/posts/{post:D}/{action}";

    private static string VersionOf(Post row) => Convert.ToBase64String(row.Version);

    // Every route reads its body as its own record; the schedule's extra fields are ignored by the cancel's binder.
    private async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string version, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new SchedulePostBody(version, _date, "12:00"), options: Web),
        };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private async Task SetZoneAsync(SeededSite site, string zone)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [Sites] SET [TimeZone] = @zone WHERE [Id] = @id",
            new Microsoft.Data.SqlClient.SqlParameter("@zone", zone),
            new Microsoft.Data.SqlClient.SqlParameter("@id", site.Id.Value));
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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

    private async Task<List<OutboxMessage>> DueMessagesAsync(Guid post)
    {
        await using var scope = _harness.Scope();
        var id = post.ToString("D");
        return [.. (await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
                .AsNoTracking()
                .Where(m => m.Type == PostScheduleDueMessage.OutboxType)
                .ToListAsync())
            .Where(m => m.Payload is not null && m.Payload.Contains(id, StringComparison.OrdinalIgnoreCase))];
    }

    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"schedule-api-{account.Value:N}@example.com";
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
