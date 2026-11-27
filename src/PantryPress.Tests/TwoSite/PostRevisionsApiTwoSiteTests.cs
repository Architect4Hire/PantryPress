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
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.12: the history routes over ApiService in the two-site world (tenancy.md, "Two-site test"). Both sites hold
// look-alike posts with history. Site B's post is no post on site A's routes and its versions are no versions of A's post,
// each answered exactly as an unknown id; an author reaches only their own post's history, answered exactly as a post that
// never existed; nobody outside a site reaches its history; a restore answers with a version the next save is read by, and
// its key replays only its own answer; and nothing done on one site changes a row of the other.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRevisionsApiTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    // The API's own JSON: camel-case names and kebab-case enums.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // The other site's post is no post here: on every history route its id is answered exactly as an id nobody holds -
    // asked with its own version and its own revision, so nothing but the site can refuse it - and neither site changes.
    [Fact]
    public async Task The_other_sites_post_is_answered_as_an_unknown_one_on_every_route()
    {
        var world = await _harness.SeedAsync("prh-other");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        var before = await StateAsync(world);

        using var client = _harness.ClientFor(world.A.Owner);
        foreach (var (method, path, body) in Routes(onB.Id, onB.Revision!.Id, onB.Version))
        {
            using var theirs = await SendAsync(client, method, Posts(world.A.Slug) + path, body);
            using var nobodys = await SendAsync(
                client,
                method,
                Posts(world.A.Slug) + path.Replace(onB.Id.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal),
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // A version of B's post is no version of A's own post: compared or restored there, it is answered exactly as a version
    // that never existed, and A's post is left alone.
    [Fact]
    public async Task The_other_sites_version_is_no_version_of_this_post()
    {
        var world = await _harness.SeedAsync("prh-version");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        var before = await StateAsync(world);

        using var client = _harness.ClientFor(world.A.Owner);
        foreach (var (method, path, body) in Routes(onA.Id, onB.Revision!.Id, onA.Version).Skip(1))
        {
            using var theirs = await SendAsync(client, method, Posts(world.A.Slug) + path, body);
            using var nobodys = await SendAsync(
                client,
                method,
                Posts(world.A.Slug) + path.Replace(onB.Revision.Id.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal),
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(
                theirs,
                nobodys,
                HttpStatusCode.NotFound,
                PostErrors.RevisionNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // SITE-010: an author reaches only their own post's history, and someone else's reads exactly like a post that never
    // existed, on every route.
    [Fact]
    public async Task Someone_elses_post_is_answered_as_one_that_never_existed()
    {
        var world = await _harness.SeedAsync("prh-author");
        var theirs = await CreateAsync(world.A, world.A.Editor, "lemon-tart");
        var own = await CreateAsync(world.A, world.A.Author, "mine");
        var before = await StateAsync(world);

        using var author = _harness.ClientFor(world.A.Author);
        foreach (var (method, path, body) in Routes(theirs.Id, theirs.Revision!.Id, theirs.Version))
        {
            using var someone = await SendAsync(author, method, Posts(world.A.Slug) + path, body);
            using var nobodys = await SendAsync(
                author,
                method,
                Posts(world.A.Slug) + path.Replace(theirs.Id.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal),
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(someone, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));

        // Their own post's history answers.
        using var history = await author.GetAsync($"{Posts(world.A.Slug)}/{own.Id:D}/revisions");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
    }

    // A caller who belongs to neither site, and one suspended on A, hear the same thing about A's history as about a site
    // that is not there at all.
    [Fact]
    public async Task Nobody_outside_the_site_reaches_its_history()
    {
        var world = await _harness.SeedAsync("prh-outside");
        var onA = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var before = await StateAsync(world);

        foreach (var account in new[] { world.Stranger, world.SuspendedOnA })
        {
            using var client = _harness.ClientFor(account);
            foreach (var (method, path, body) in Routes(onA.Id, onA.Revision!.Id, onA.Version))
            {
                using var onSite = await SendAsync(client, method, Posts(world.A.Slug) + path, body);
                using var onNone = await SendAsync(client, method, Posts("prh-nowhere") + path, body);

                await TwoSiteChecks.AssertIndistinguishableAsync(onSite, onNone, HttpStatusCode.NotFound, "site-not-found");
            }
        }

        Assert.Equal(before, await StateAsync(world));
    }

    // The whole round over HTTP: a restore answers with the post as it now stands, whose version the next save is read by
    // (PP5.6's hand-off), and with the version it kept, which puts the words back. The other site's twin never moves.
    [Fact]
    public async Task A_restore_answers_with_a_post_its_next_save_is_read_by()
    {
        var world = await _harness.SeedAsync("prh-round");
        var made = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var twin = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var edited = await SendAsync(
            owner,
            HttpMethod.Put,
            $"{Posts(world.A.Slug)}/{made.Id:D}",
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Lime tart", slug: "lemon-tart", authorId: made.AuthorId)));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var saved = (await edited.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        var twinBefore = await StateOfAsync(world.B.Id);

        using var restoring = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{made.Id:D}/revisions/{made.Revision!.Id:D}/restore",
            new RestorePostRevisionBody(saved.Version));

        Assert.Equal(HttpStatusCode.OK, restoring.StatusCode);
        var restored = (await restoring.Content.ReadFromJsonAsync<PostRevisionRestored>(Web))!;
        Assert.True(restored.Changed);
        Assert.Equal(("Lemon tart", made.Id), (restored.Current.Title, restored.Current.Id));
        Assert.NotEqual(saved.Version, restored.Current.Version);
        Assert.NotNull(restored.Kept);

        // The history lists what was kept and what was put back, newest first, with plain string ids.
        var page = (await owner.GetFromJsonAsync<PostRevisionPage>($"{Posts(world.A.Slug)}/{made.Id:D}/revisions", Web))!;
        Assert.Equal(restored.Revision, page.Items[0].Id);
        Assert.Contains(page.Items, item => item.Id == restored.Kept);

        // The next save sends the version the restore answered with, and is taken.
        using var next = await SendAsync(
            owner,
            HttpMethod.Put,
            $"{Posts(world.A.Slug)}/{made.Id:D}",
            new UpdatePostRequest(
                restored.Current.Version,
                PostRows.Content(title: "Lemon tart, again", slug: "lemon-tart", authorId: made.AuthorId)));
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);

        // Compared with the post as it stands, the kept version shows the title it held.
        var compared = (await owner.GetFromJsonAsync<PostRevisionComparison>(
            $"{Posts(world.A.Slug)}/{made.Id:D}/revisions/compare?from={restored.Kept:D}",
            Web))!;
        Assert.Contains(compared.Fields, f => f is { Field: PostField.Title, From: "Lime tart", To: "Lemon tart, again", Changed: true });
        Assert.Null(compared.To.Revision);

        Assert.Equal(twinBefore, await StateOfAsync(world.B.Id));
        Assert.Equal("lemon-tart", twin.Slug);
    }

    // A restore's key replays its own answer to its own caller, and never the other site's: the same key on A's twin
    // route is another request, refused as a key reused.
    [Fact]
    public async Task A_restores_key_replays_its_own_answer_and_never_the_other_sites()
    {
        var world = await _harness.SeedAsync("prh-key");
        var onB = await CreateAsync(world.B, world.B.Owner, "lemon-tart");
        var onA = await CreateAsync(world.A, world.Shared, "lemon-tart");
        var editedB = await EditAsync(world.B, world.B.Owner, onB, "Lime tart");
        using var shared = _harness.ClientFor(world.Shared);
        var key = Guid.NewGuid().ToString("N");

        using var first = await SendAsync(
            shared,
            HttpMethod.Post,
            $"{Posts(world.B.Slug)}/{onB.Id:D}/revisions/{onB.Revision!.Id:D}/restore",
            new RestorePostRevisionBody(editedB.Version),
            key);
        using var again = await SendAsync(
            shared,
            HttpMethod.Post,
            $"{Posts(world.B.Slug)}/{onB.Id:D}/revisions/{onB.Revision.Id:D}/restore",
            new RestorePostRevisionBody(editedB.Version),
            key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(again.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await again.Content.ReadAsStringAsync());

        var before = await StateOfAsync(world.A.Id);
        using var onASide = await SendAsync(
            shared,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{onA.Id:D}/revisions/{onA.Revision!.Id:D}/restore",
            new RestorePostRevisionBody(onA.Version),
            key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, onASide.StatusCode);
        Assert.Equal("idempotency-key-reused", await onASide.CodeAsync());
        Assert.Equal(before, await StateOfAsync(world.A.Id));
    }

    // Shared is an Author on A and an Owner on B: on A it is held to A's role, so an editor's post there is no post to it
    // on every route, answered exactly as an unknown one - while on B it reaches an editor's post as the Owner it is.
    [Fact]
    public async Task A_role_on_the_other_site_never_reaches_someone_elses_history_here()
    {
        var world = await _harness.SeedAsync("prh-roles");
        var onA = await CreateAsync(world.A, world.A.Editor, "lemon-tart");
        var onB = await CreateAsync(world.B, world.B.Editor, "lemon-tart");
        var before = await StateAsync(world);
        using var shared = _harness.ClientFor(world.Shared);

        foreach (var (method, path, body) in Routes(onA.Id, onA.Revision!.Id, onA.Version))
        {
            using var theirs = await SendAsync(shared, method, Posts(world.A.Slug) + path, body);
            using var nobodys = await SendAsync(
                shared,
                method,
                Posts(world.A.Slug) + path.Replace(onA.Id.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal),
                body);

            await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        }

        Assert.Equal(before, await StateAsync(world));

        foreach (var (method, path, body) in Routes(onB.Id, onB.Revision!.Id, onB.Version).Take(3))
        {
            using var reached = await SendAsync(shared, method, Posts(world.B.Slug) + path, body);
            Assert.Equal(HttpStatusCode.OK, reached.StatusCode);
        }
    }

    // A cursor holds a position in a history and nothing else: one from A's post, sent with B's, positions B's list and
    // shows nothing of A's.
    [Fact]
    public async Task A_cursor_from_one_sites_history_shows_nothing_of_it_on_the_other()
    {
        var world = await _harness.SeedAsync("prh-cursor");
        var onA = await CreateAsync(world.A, world.Shared, "lemon-tart");
        var onB = await CreateAsync(world.B, world.Shared, "lemon-tart");
        // Saves inside one window coalesce; a restore writes two versions, so A's history has more than one page.
        var edited = await EditAsync(world.A, world.Shared, onA, "Lime tart");
        using var shared = _harness.ClientFor(world.Shared);
        using var restored = await SendAsync(
            shared,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{onA.Id:D}/revisions/{onA.Revision!.Id:D}/restore",
            new RestorePostRevisionBody(edited.Version));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        var first = (await shared.GetFromJsonAsync<PostRevisionPage>(
            $"{Posts(world.A.Slug)}/{onA.Id:D}/revisions?limit=1",
            Web))!;
        var aIds = (await shared.GetFromJsonAsync<PostRevisionPage>($"{Posts(world.A.Slug)}/{onA.Id:D}/revisions", Web))!
            .Items.Select(i => i.Id).ToHashSet();
        Assert.NotNull(first.NextCursor);

        using var onBWithA = await shared.GetAsync(
            $"{Posts(world.B.Slug)}/{onB.Id:D}/revisions?cursor={Uri.EscapeDataString(first.NextCursor!)}");

        Assert.Equal(HttpStatusCode.OK, onBWithA.StatusCode);
        var page = (await onBWithA.Content.ReadFromJsonAsync<PostRevisionPage>(Web))!;
        Assert.All(page.Items, item => Assert.DoesNotContain(item.Id, aIds));
    }

    // What the binder and the validators refuse, over HTTP: a 400 that names the field the caller sent, and nothing moves.
    [Theory]
    [InlineData("GET", "/revisions?limit=0", null, "limit")]
    [InlineData("GET", "/revisions?limit=101", null, "limit")]
    [InlineData("GET", "/revisions?cursor=not-a-cursor", null, "cursor")]
    [InlineData("GET", "/revisions/compare?from=not-an-id", null, "from")]
    [InlineData("GET", "/revisions/compare?to=00000000-0000-0000-0000-000000000000", null, "to")]
    [InlineData("POST", "/revisions/00000000-0000-0000-0000-000000000000/restore", "AQIDBAUGBwg=", "revisionId")]
    [InlineData("POST", "/revisions/{revision}/restore", "", "version")]
    public async Task A_refusal_names_the_field_it_refused(string method, string path, string? version, string field)
    {
        var world = await _harness.SeedAsync("prh-400-" + Math.Abs(path.GetHashCode(StringComparison.Ordinal)) % 100_000);
        var post = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var before = await StateAsync(world);
        using var owner = _harness.ClientFor(world.A.Owner);

        using var refused = await SendAsync(
            owner,
            new HttpMethod(method),
            $"{Posts(world.A.Slug)}/{post.Id:D}" + path.Replace("{revision}", post.Revision!.Id.ToString("D"), StringComparison.Ordinal),
            version is null ? null : new RestorePostRevisionBody(version));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Contains(
            problem.RootElement.GetProperty("errors").EnumerateObject(),
            error => string.Equals(error.Name, field, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(before, await StateAsync(world));
    }

    // A restore is a save, and nothing in the trash is edited: 409 post-deleted over HTTP, with the post as it was.
    [Fact]
    public async Task A_restore_into_the_trash_is_refused()
    {
        var world = await _harness.SeedAsync("prh-trash");
        var post = await CreateAsync(world.A, world.A.Owner, "lemon-tart");
        var edited = await EditAsync(world.A, world.A.Owner, post, "Lime tart");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var deleted = await SendAsync(owner, HttpMethod.Delete, $"{Posts(world.A.Slug)}/{post.Id:D}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var trashed = (await owner.GetFromJsonAsync<PostDetail>($"{Posts(world.A.Slug)}/{post.Id:D}", Web))!;
        var before = await StateAsync(world);

        using var refused = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{Posts(world.A.Slug)}/{post.Id:D}/revisions/{post.Revision!.Id:D}/restore",
            new RestorePostRevisionBody(trashed.Version));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(PostErrors.PostDeleted.Code, await refused.CodeAsync());
        Assert.Equal(before, await StateAsync(world));
        Assert.Equal("Lime tart", edited.Title);
    }

    // A comparison has its own small allowance, the account's own across its sites, so the history list and the editor's
    // reads never spend it.
    [Fact]
    public async Task Comparisons_are_one_bucket_per_account_across_its_sites()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostComparesPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("prh-limits");
        using var shared = harness.ClientFor(world.Shared);
        var onB = await CreateWithAsync(harness, world.B, world.Shared, "lemon-tart");
        var onA = await CreateWithAsync(harness, world.A, world.Shared, "lemon-tart");

        for (var i = 0; i < 2; i++)
        {
            using var compared = await shared.GetAsync($"{Posts(world.B.Slug)}/{onB.Id:D}/revisions/compare?from={onB.Revision!.Id:D}");
            Assert.Equal(HttpStatusCode.OK, compared.StatusCode);
        }

        using var third = await shared.GetAsync($"{Posts(world.A.Slug)}/{onA.Id:D}/revisions/compare?from={onA.Revision!.Id:D}");
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);

        using var list = await shared.GetAsync($"{Posts(world.A.Slug)}/{onA.Id:D}/revisions");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Routes(Guid post, Guid revision, string version)
    {
        yield return (HttpMethod.Get, $"/{post:D}/revisions", null);
        yield return (HttpMethod.Get, $"/{post:D}/revisions/compare?from={revision:D}", null);
        yield return (HttpMethod.Get, $"/{post:D}/revisions/compare?to={revision:D}", null);
        yield return (HttpMethod.Post, $"/{post:D}/revisions/{revision:D}/restore", new RestorePostRevisionBody(version));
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

    private Task<PostDetail> CreateAsync(SeededSite site, AccountId account, string slug) =>
        CreateWithAsync(_harness, site, account, slug);

    private static async Task<PostDetail> CreateWithAsync(TwoSiteHarness harness, SeededSite site, AccountId account, string slug)
    {
        using var client = harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync(Posts(site.Slug), PostRows.Content(slug: slug), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<PostDetail> EditAsync(SeededSite site, AccountId account, PostDetail post, string title)
    {
        using var client = _harness.ClientFor(account);
        using var response = await SendAsync(
            client,
            HttpMethod.Put,
            $"{Posts(site.Slug)}/{post.Id:D}",
            new UpdatePostRequest(post.Version, PostRows.Content(title: title, slug: post.Slug, authorId: post.AuthorId)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<string> StateAsync(TwoSiteWorld world) =>
        await StateOfAsync(world.A.Id) + "\n" + await StateOfAsync(world.B.Id);

    private async Task<string> StateOfAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        var posts = await db.Set<Post>().AsNoTracking().OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Title, p.Slug, p.Body, p.Excerpt, p.DeletedAt, p.Version, p.UpdatedAt })
            .ToListAsync();
        var revisions = await db.Set<PostRevision>().AsNoTracking().OrderBy(r => r.PostId).ThenBy(r => r.Number)
            .Select(r => new { r.PostId, r.Number, r.Kind, r.ContentHash }).ToListAsync();
        return JsonSerializer.Serialize(new { posts, revisions });
    }
}
