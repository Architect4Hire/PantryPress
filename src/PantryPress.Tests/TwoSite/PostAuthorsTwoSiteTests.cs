using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// Inside the namespace, so the types win over the PantryPress.Tests.Site namespace (the public site host's tests).
using PantryPress.Domain.Modules.Sites;

// PP5.19 (POST-004, SITE-010): who a site's posts may be by, and whose name is on them, over ApiService in the two-site
// world (tenancy.md, "Two-site test"). An Owner or Editor is offered the named site's active members and no one else's; an
// Author themself alone; nobody outside the site anything. What is said of each is an id and a name. A post is named by its
// own author whether or not they still write for the blog, and one site's people are never on the other's.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostAuthorsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_owner_and_an_editor_are_offered_exactly_their_sites_active_members()
    {
        var world = await _harness.SeedAsync("pau-list");
        await NameEveryoneAsync(world);

        foreach (var (site, callers, expected) in new[]
        {
            (world.A, new[] { world.A.Owner, world.A.Editor }, new[] { world.A.Owner, world.A.Editor, world.A.Author, world.Shared }),
            (world.B, [world.B.Owner, world.B.Editor, world.Shared, world.SuspendedOnA],
                [world.B.Owner, world.B.Editor, world.B.Author, world.Shared, world.SuspendedOnA]),
        })
        {
            foreach (var caller in callers)
            {
                using var client = _harness.ClientFor(caller);
                var offered = await AllAsync(client, site.Slug);

                Assert.Equal(
                    expected.Select(e => (e.Value, (string?)NameOf(e))).OrderBy(e => e.Value),
                    offered.Select(o => (o.Id, o.Name)).OrderBy(o => o.Id));
            }
        }
    }

    // Whatever an Author asks for, they are offered themself: the shared account, an Author on A and an Owner on B, above all.
    [Fact]
    public async Task An_author_is_offered_themself_alone()
    {
        var world = await _harness.SeedAsync("pau-author");
        await NameEveryoneAsync(world);
        var lowest = PostAuthorCursor.After(new AccountId(Guid.Parse("00000000-0000-0000-0000-000000000001")));

        foreach (var author in new[] { world.A.Author, world.Shared })
        {
            using var client = _harness.ClientFor(author);
            foreach (var query in new[] { string.Empty, "?limit=100", $"?cursor={lowest}", $"?siteId={world.B.Id.Value}&role=owner&mine=false" })
            {
                var page = await PageAsync(client, world.A.Slug, query);
                Assert.Equal([new PostAuthor(author.Value, NameOf(author))], page.Items);
                Assert.Null(page.NextCursor);
            }
        }

        using var shared = _harness.ClientFor(world.Shared);
        Assert.Equal(5, (await AllAsync(shared, world.B.Slug)).Count);
    }

    // Suspended here, a stranger, and the other site's owner: each is answered as if the site were not there, whatever they
    // send with it.
    [Fact]
    public async Task Nobody_outside_the_site_is_offered_anyone()
    {
        var world = await _harness.SeedAsync("pau-out");
        await NameEveryoneAsync(world);
        using var owner = _harness.ClientFor(world.A.Owner);
        var cursor = (await PageAsync(owner, world.A.Slug, "?limit=1")).NextCursor!;

        foreach (var account in new[] { world.A.Suspended, world.SuspendedOnA, world.Stranger, world.B.Owner, world.B.Author })
        {
            using var client = _harness.ClientFor(account);
            foreach (var query in new[] { string.Empty, $"?cursor={cursor}", "?limit=0", "?cursor=cGll" })
            {
                using var onReal = await client.GetAsync(Authors(world.A.Slug) + query);
                using var onNone = await client.GetAsync(Authors("pau-nowhere") + query);
                await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
            }
        }
    }

    // An id and a name, and no address, role, standing, or date anywhere in the answer, the cursor included.
    [Fact]
    public async Task What_is_said_of_each_is_an_id_and_a_name()
    {
        var world = await _harness.SeedAsync("pau-said");
        await NameEveryoneAsync(world);
        using var editor = _harness.ClientFor(world.A.Editor);

        var body = await editor.GetStringAsync(Authors(world.A.Slug) + "?limit=2");

        using var answer = JsonDocument.Parse(body);
        Assert.Equal(["items", "nextCursor"], answer.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(
            answer.RootElement.GetProperty("items").EnumerateArray(),
            item => Assert.Equal(["id", "name"], item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.DoesNotContain("@", body, StringComparison.Ordinal);

        // The cursor is the last one's id, which the page already said.
        Assert.True(PostAuthorCursor.TryRead(answer.RootElement.GetProperty("nextCursor").GetString(), out var last));
        Assert.Equal(last.Value, answer.RootElement.GetProperty("items")[1].GetProperty("id").GetGuid());
    }

    // The member list, with its addresses and roles, is still the Owner's alone, and no Editor or Author reaches it here.
    [Fact]
    public async Task The_member_list_stays_the_owners()
    {
        var world = await _harness.SeedAsync("pau-members");
        foreach (var account in new[] { world.A.Editor, world.A.Author, world.Shared })
        {
            using var client = _harness.ClientFor(account);
            using var refused = await client.GetAsync($"/api/v1/sites/{world.A.Slug}/members");
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(SiteErrors.SiteRoleRequired.Code, await refused.CodeAsync());
        }
    }

    [Fact]
    public async Task Pages_cover_every_active_member_once_and_a_cursor_grants_nothing_on_another_site()
    {
        var world = await _harness.SeedAsync("pau-page");
        using var aOwner = _harness.ClientFor(world.A.Owner);
        using var bOwner = _harness.ClientFor(world.B.Owner);
        var everyone = new[] { world.A.Owner, world.A.Editor, world.A.Author, world.Shared }.Select(a => a.Value).Order().ToList();

        foreach (var limit in new[] { 1, 2, 3, 4, 100 })
        {
            var seen = new List<Guid>();
            string? cursor = null;
            do
            {
                var page = await PageAsync(aOwner, world.A.Slug, $"?limit={limit}{(cursor is null ? string.Empty : $"&cursor={cursor}")}");
                Assert.InRange(page.Items.Count, 1, limit);
                seen.AddRange(page.Items.Select(i => i.Id));
                cursor = page.NextCursor;
            }
            while (cursor is not null);

            Assert.Equal(everyone, seen.Order());
        }

        // A cursor is a position, never a site: each one B's list gives continues A's among A's own, exactly where that id
        // falls in A's order, whose members only the raw statement's own site condition keeps apart.
        var inOrder = (await AllAsync(aOwner, world.A.Slug)).Select(i => i.Id).ToList();
        var bInOrder = (await AllAsync(bOwner, world.B.Slug)).Select(i => i.Id).ToList();
        foreach (var position in bInOrder)
        {
            var cursor = PostAuthorCursor.After(new AccountId(position));
            var sql = new System.Data.SqlTypes.SqlGuid(position);
            Assert.Equal(
                inOrder.Where(id => new System.Data.SqlTypes.SqlGuid(id).CompareTo(sql) > 0),
                (await PageAsync(aOwner, world.A.Slug, $"?cursor={cursor}")).Items.Select(i => i.Id));
        }

        // And the lowest position there is passes every member of every site: A's own come back, all of them, and no other.
        var lowest = PostAuthorCursor.After(new AccountId(Guid.Parse("01000000-0000-0000-0000-000000000000")));
        Assert.Equal(everyone, (await PageAsync(aOwner, world.A.Slug, $"?cursor={lowest}")).Items.Select(i => i.Id).Order());
    }

    [Theory]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=101", "limit")]
    [InlineData("limit=many", "limit")]
    [InlineData("cursor=cGll", "cursor")]
    [InlineData("cursor=AAAAAAAAAAAAAAAAAAAAAA", "cursor")]
    public async Task A_bad_page_names_its_parameter(string query, string field)
    {
        var world = await _harness.SeedAsync("pau-query");
        foreach (var caller in new[] { world.A.Owner, world.A.Author })
        {
            using var client = _harness.ClientFor(caller);
            using var refused = await client.GetAsync($"{Authors(world.A.Slug)}?{query}");

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(field, out _), problem.RootElement.GetRawText());
        }
    }

    // Who is offered is who a save accepts: someone suspended or removed since is neither, and someone let back in is both.
    [Fact]
    public async Task Who_is_offered_is_who_a_save_accepts()
    {
        var world = await _harness.SeedAsync("pau-agree");
        using var owner = _harness.ClientFor(world.A.Owner);
        await ChangeMemberAsync(world.A.Id, world.A.Editor, m => m.Status = SiteMemberStatus.Suspended);
        await ChangeMemberAsync(world.A.Id, world.A.Suspended, m => m.Status = SiteMemberStatus.Active);
        await RemoveMemberAsync(world.A.Id, world.Shared);

        var offered = (await AllAsync(owner, world.A.Slug)).Select(o => o.Id).ToList();

        Assert.Equal(new[] { world.A.Owner.Value, world.A.Author.Value, world.A.Suspended.Value }.Order(), offered.Order());
        foreach (var account in new[] { world.A.Owner, world.A.Author, world.A.Editor, world.A.Suspended, world.Shared, world.SuspendedOnA, world.B.Owner, world.Stranger })
        {
            using var saved = await owner.PostAsJsonAsync(
                Posts(world.A.Slug),
                PostRows.Content(slug: $"by-{account.Value:N}", authorId: account.Value),
                Web);
            Assert.Equal(
                offered.Contains(account.Value) ? HttpStatusCode.Created : HttpStatusCode.BadRequest,
                saved.StatusCode);
        }
    }

    // The same on a save that moves a byline: nobody who does not write for this blog can be named on a post, so no save
    // answers with the name of an account its caller has no claim to. One answer for all of them, an unknown id's.
    [Fact]
    public async Task A_byline_moves_to_nobody_who_does_not_write_here()
    {
        var world = await _harness.SeedAsync("pau-move");
        await NameEveryoneAsync(world);
        var post = await CreateAsync(world.A, world.A.Author, "lemon-tart");
        using var owner = _harness.ClientFor(world.A.Owner);
        var route = $"{Posts(world.A.Slug)}/{post.Id:D}";

        var answers = new List<string>();
        foreach (var account in new[] { world.B.Owner, world.B.Author, world.SuspendedOnA, world.A.Suspended, world.Stranger, TwoSiteHarness.NewAccount() })
        {
            using var refused = await owner.PutAsJsonAsync(
                route,
                new UpdatePostRequest(post.Version, PostRows.Content(title: "Theirs now", authorId: account.Value)),
                Web);

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var body = await refused.Content.ReadAsStringAsync();
            Assert.DoesNotContain(NameOf(account), body, StringComparison.Ordinal);
            using var problem = JsonDocument.Parse(body);
            answers.Add(problem.RootElement.GetProperty("errors").GetRawText());
        }

        Assert.Contains("content.authorId", Assert.Single(answers.Distinct()), StringComparison.Ordinal);
        var read = await GetAsync(owner, world.A, post.Id);
        Assert.Equal((post.Version, "Lemon tart", NameOf(world.A.Author)), (read.Version, read.Title, read.AuthorName));

        // Someone who does write here takes it, and is named by the save that gave it to them.
        using var moved = await owner.PutAsJsonAsync(
            route,
            new UpdatePostRequest(post.Version, PostRows.Content(authorId: world.A.Editor.Value)),
            Web);
        Assert.Equal(NameOf(world.A.Editor), (await moved.Content.ReadFromJsonAsync<PostDetail>(Web))!.AuthorName);
    }

    // The contract under the route: it names no site, so it answers for the entered one alone, throws with none, and a
    // deleted site has nobody.
    [Fact]
    public async Task The_members_contract_answers_for_the_entered_site_alone()
    {
        var world = await _harness.SeedAsync("pau-contract");

        await using (var none = _harness.Scope())
        {
            var members = none.ServiceProvider.GetRequiredService<ISiteActiveMembers>();
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => members.ListForEnteredSiteAsync(null, 100, CancellationToken.None));
        }

        Assert.Equal(
            new[] { world.A.Owner, world.A.Editor, world.A.Author, world.Shared }.OrderBy(a => a.Value),
            (await EnteredAsync(world.A.Id)).OrderBy(a => a.Value));
        Assert.Equal(
            new[] { world.B.Owner, world.B.Editor, world.B.Author, world.Shared, world.SuspendedOnA }.OrderBy(a => a.Value),
            (await EnteredAsync(world.B.Id)).OrderBy(a => a.Value));

        await _harness.ChangeAsync(db => db.Set<Site>().Single(s => s.Id == world.A.Id).Status = SiteStatus.Deleted);
        Assert.Empty(await EnteredAsync(world.A.Id));
        Assert.Empty(await EnteredAsync(world.A.Id, new AccountId(Guid.Parse("01000000-0000-0000-0000-000000000000"))));
        Assert.Equal(5, (await EnteredAsync(world.B.Id)).Count);

        // And its own Owner is answered as if it had never been there.
        using var owner = _harness.ClientFor(world.A.Owner);
        using var onDeleted = await owner.GetAsync(Authors(world.A.Slug));
        using var onNone = await owner.GetAsync(Authors("pau-nowhere"));
        await TwoSiteChecks.AssertIndistinguishableAsync(onDeleted, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
    }

    // The facade re-checks what the route's policy decided: another site's slug in a scope that entered this one is a bug.
    [Fact]
    public async Task A_slug_that_is_not_the_entered_site_throws()
    {
        var world = await _harness.SeedAsync("pau-slug");
        await using var scope = _harness.In(world.A.Id);
        var authors = scope.ServiceProvider.GetRequiredService<IPostAuthorsFacade>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            authors.ListAsync(world.Shared, world.B.Slug, new ListPostAuthorsQuery(null, null), CancellationToken.None));
        var stranger = await authors.ListAsync(world.Stranger, world.A.Slug, new ListPostAuthorsQuery(null, null), CancellationToken.None);
        Assert.Equal(SiteErrors.SiteNotFound, stranger.Error);
    }

    // Both sites' posts look alike; each is named by its own author, and the shared account by one name on both.
    [Fact]
    public async Task A_post_is_named_by_its_own_author_on_its_own_site()
    {
        var world = await _harness.SeedAsync("pau-post");
        await NameEveryoneAsync(world);
        var byAuthorOnA = await CreateAsync(world.A, world.A.Author, "by-the-author");
        var bySharedOnA = await CreateAsync(world.A, world.Shared, "by-shared");
        var byOwnerOnB = await CreateAsync(world.B, world.B.Owner, "by-the-author");
        var bySharedOnB = await CreateAsync(world.B, world.Shared, "by-shared");

        Assert.Equal(NameOf(world.A.Author), byAuthorOnA.AuthorName);
        Assert.Equal(
            new[] { (byAuthorOnA.Id, NameOf(world.A.Author)), (bySharedOnA.Id, NameOf(world.Shared)) }.OrderBy(p => p.Id),
            (await ListAsync(world.A.Owner, world.A.Slug)).Select(p => (p.Id, p.AuthorName!)).OrderBy(p => p.Id));
        Assert.Equal(
            new[] { (byOwnerOnB.Id, NameOf(world.B.Owner)), (bySharedOnB.Id, NameOf(world.Shared)) }.OrderBy(p => p.Id),
            (await ListAsync(world.B.Owner, world.B.Slug)).Select(p => (p.Id, p.AuthorName!)).OrderBy(p => p.Id));

        // An Author's list holds their own posts, so nobody else's name; and another site's post has no name to give here.
        var authors = Assert.Single(await ListAsync(world.A.Author, world.A.Slug));
        Assert.Equal((byAuthorOnA.Id, NameOf(world.A.Author)), (authors.Id, authors.AuthorName));

        // The account that is an Author here and an Owner there is held to this site's role: their own post, and no other.
        var shareds = Assert.Single(await ListAsync(world.Shared, world.A.Slug));
        Assert.Equal((bySharedOnA.Id, NameOf(world.Shared)), (shareds.Id, shareds.AuthorName));
        using var shared = _harness.ClientFor(world.Shared);
        using var anothers = await shared.GetAsync($"{Posts(world.A.Slug)}/{byAuthorOnA.Id:D}");
        using var unknown = await shared.GetAsync($"{Posts(world.A.Slug)}/{Guid.NewGuid():D}");
        await TwoSiteChecks.AssertIndistinguishableAsync(anothers, unknown, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
        using var owner = _harness.ClientFor(world.A.Owner);
        using var theirs = await owner.GetAsync($"{Posts(world.A.Slug)}/{byOwnerOnB.Id:D}");
        using var nobodys = await owner.GetAsync($"{Posts(world.A.Slug)}/{Guid.NewGuid():D}");
        await TwoSiteChecks.AssertIndistinguishableAsync(theirs, nobodys, HttpStatusCode.NotFound, PostErrors.PostNotFound.Code);
    }

    // A post by someone who has left, or is suspended, still names them, though they are no longer offered. It is their name
    // now, whatever it was when they wrote it.
    [Fact]
    public async Task A_post_by_someone_who_has_left_still_names_them()
    {
        var world = await _harness.SeedAsync("pau-left");
        await NameEveryoneAsync(world);
        var removed = await CreateAsync(world.A, world.A.Author, "by-removed");
        var suspended = await CreateAsync(world.A, world.A.Editor, "by-suspended");

        await RemoveMemberAsync(world.A.Id, world.A.Author);
        await ChangeMemberAsync(world.A.Id, world.A.Editor, m => m.Status = SiteMemberStatus.Suspended);

        using var owner = _harness.ClientFor(world.A.Owner);
        Assert.DoesNotContain(await AllAsync(owner, world.A.Slug), o => o.Id == world.A.Author.Value || o.Id == world.A.Editor.Value);
        Assert.Equal(NameOf(world.A.Author), (await GetAsync(owner, world.A, removed.Id)).AuthorName);
        Assert.Equal(NameOf(world.A.Editor), (await GetAsync(owner, world.A, suspended.Id)).AuthorName);

        // Neither asks any more: each is answered as if the site were not there.
        foreach (var gone in new[] { world.A.Author, world.A.Editor })
        {
            using var client = _harness.ClientFor(gone);
            using var onReal = await client.GetAsync(Authors(world.A.Slug));
            using var onNone = await client.GetAsync(Authors("pau-nowhere"));
            await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
        }

        using (var left = _harness.ClientFor(world.A.Author))
        using (var renamed = await left.PutAsJsonAsync("/api/v1/account/profile", new SetAccountProfileRequest("A new name"), Web))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        Assert.Equal("A new name", (await GetAsync(owner, world.A, removed.Id)).AuthorName);
        Assert.Contains(await ListAsync(world.A.Owner, world.A.Slug), p => p.Id == removed.Id && p.AuthorName == "A new name");
    }

    // No name set, no account behind the id, and no byline at all: each is no name, and never an address or an id in its place.
    [Fact]
    public async Task A_post_with_nobody_to_name_names_nobody()
    {
        var world = await _harness.SeedAsync("pau-none");
        await AddAccountAsync(world.A.Owner, null);
        var nameless = await CreateAsync(world.A, world.A.Owner, "nameless");
        var closed = await CreateAsync(world.A, world.A.Editor, "closed");
        var bylineless = await CreateAsync(world.A, world.A.Owner, "no-byline");
        using var owner = _harness.ClientFor(world.A.Owner);
        using var cleared = await owner.PutAsJsonAsync(
            $"{Posts(world.A.Slug)}/{bylineless.Id:D}",
            new UpdatePostRequest(bylineless.Version, PostRows.Content(slug: "no-byline")),
            Web);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null((await cleared.Content.ReadFromJsonAsync<PostDetail>(Web))!.AuthorId);

        foreach (var (post, author) in new[] { (nameless, (Guid?)world.A.Owner.Value), (closed, world.A.Editor.Value), (bylineless, null) })
        {
            var read = await GetAsync(owner, world.A, post.Id);
            Assert.Equal((author, (string?)null), (read.AuthorId, read.AuthorName));
        }

        Assert.All(await ListAsync(world.A.Owner, world.A.Slug), p => Assert.Null(p.AuthorName));
        Assert.All(await AllAsync(owner, world.A.Slug), o => Assert.Null(o.Name));
    }

    // Every answer that carries the post says whose it is, so none drops a name the screen already shows; and the name is in
    // no revision, draft or published, which are kept for good (PP5.3's hand-off).
    [Fact]
    public async Task Every_answer_with_the_post_names_its_author_and_no_revision_does()
    {
        var world = await _harness.SeedAsync("pau-answers");
        await NameEveryoneAsync(world);
        var name = NameOf(world.A.Author);
        var made = await CreateAsync(world.A, world.A.Author, "lemon-tart");
        Assert.Equal(name, made.AuthorName);
        using var owner = _harness.ClientFor(world.A.Owner);
        var route = $"{Posts(world.A.Slug)}/{made.Id:D}";

        using var put = await owner.PutAsJsonAsync(
            route,
            new UpdatePostRequest(made.Version, PostRows.Content(title: "Lemon tart, again", authorId: world.A.Author.Value)),
            Web);
        var saved = (await put.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        Assert.Equal(name, saved.AuthorName);

        var version = saved.Version;
        version = await NamedAsync<PostReviewed>("submit", new { version }, r => r.Current);
        version = await NamedAsync<PostReviewed>("submit", new { version }, r => r.Current);
        version = await NamedAsync<PostReviewed>("return", new { version, note = "Shorter." }, r => r.Current);
        version = await NamedAsync<PostReviewed>("submit", new { version }, r => r.Current);
        version = await NamedAsync<PostPublished>("approve", new { version }, r => r.Current);
        version = await NamedAsync<PostUnpublished>("unpublish", new { version }, r => r.Current);
        var later = _harness.ApiServices.GetRequiredService<IClock>().UtcNow.AddDays(30);
        version = await NamedAsync<PostScheduled>(
            "schedule",
            new { version, date = later.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), time = "09:00" },
            r => r.Current);
        version = await NamedAsync<PostUnscheduled>("unschedule", new { version }, r => r.Current);
        version = await NamedAsync<PostPublished>("publish", new { version }, r => r.Current);

        var history = await RevisionsAsync(world.A.Id, new PostId(made.Id));
        var first = history.Where(r => r.Kind == PostRevisionKind.Draft).MinBy(r => r.Number)!;
        await NamedAsync<PostRevisionRestored>($"revisions/{first.Id.Value:D}/restore", new { version }, r => r.Current);

        history = await RevisionsAsync(world.A.Id, new PostId(made.Id));
        Assert.Contains(history, r => r.Kind == PostRevisionKind.Published);
        Assert.All(history, r => Assert.DoesNotContain(name, r.Snapshot, StringComparison.Ordinal));

        async Task<string> NamedAsync<T>(string action, object body, Func<T, PostDetail> current)
        {
            using var response = await owner.PostAsJsonAsync($"{route}/{action}", body, Web);
            Assert.True(response.IsSuccessStatusCode, $"{action}: {await response.Content.ReadAsStringAsync()}");
            var detail = current((await response.Content.ReadFromJsonAsync<T>(Web))!);
            Assert.Equal((world.A.Author.Value, name), (detail.AuthorId, detail.AuthorName));
            return detail.Version;
        }
    }

    // A name read with the posts spends the posts' own allowance, one bucket for the account across its sites.
    [Fact]
    public async Task The_list_spends_the_post_read_allowance()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PostReadsPerAccountPerMinute"] = "2" });
        var world = await harness.SeedAsync("pau-limit");
        using var shared = harness.ClientFor(world.Shared);

        using var onA = await shared.GetAsync(Authors(world.A.Slug));
        using var onB = await shared.GetAsync(Posts(world.B.Slug));
        using var third = await shared.GetAsync(Authors(world.B.Slug));

        Assert.Equal(HttpStatusCode.OK, onA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, onB.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
    }

    private static string Authors(string slug) => $"/api/v1/sites/{slug}/post-authors";

    private static string Posts(string slug) => $"/api/v1/sites/{slug}/posts";

    private static string NameOf(AccountId account) => $"Cook {account.Value.ToString("N")[..8]}";

    private async Task NameEveryoneAsync(TwoSiteWorld world)
    {
        foreach (var account in new[]
        {
            world.A.Owner, world.A.Editor, world.A.Author, world.A.Suspended,
            world.B.Owner, world.B.Editor, world.B.Author, world.B.Suspended,
            world.Shared, world.SuspendedOnA, world.Stranger,
        })
        {
            await AddAccountAsync(account, NameOf(account));
        }
    }

    private Task AddAccountAsync(AccountId account, string? name) =>
        _harness.ChangeAsync(db => db.Add(AccountRows.NewAccount(account, name)));

    private Task ChangeMemberAsync(SiteId site, AccountId account, Action<SiteMember> change) =>
        _harness.ChangeAsync(db => change(db.Set<SiteMember>().Single(m => m.SiteId == site && m.AccountId == account)));

    private Task RemoveMemberAsync(SiteId site, AccountId account) =>
        _harness.ChangeAsync(db => db.Remove(db.Set<SiteMember>().Single(m => m.SiteId == site && m.AccountId == account)));

    private async Task<IReadOnlyList<AccountId>> EnteredAsync(SiteId site, AccountId? after = null)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<ISiteActiveMembers>()
            .ListForEnteredSiteAsync(after, 100, CancellationToken.None);
    }

    private static async Task<PostAuthorPage> PageAsync(HttpClient client, string slug, string query) =>
        (await client.GetFromJsonAsync<PostAuthorPage>(Authors(slug) + query, Web))!;

    private static async Task<IReadOnlyList<PostAuthor>> AllAsync(HttpClient client, string slug)
    {
        var page = await PageAsync(client, slug, "?limit=100");
        Assert.Null(page.NextCursor);
        return page.Items;
    }

    private async Task<PostDetail> CreateAsync(SeededSite site, AccountId account, string slug)
    {
        using var client = _harness.ClientFor(account);
        using var response = await client.PostAsJsonAsync(Posts(site.Slug), PostRows.Content(slug: slug), Web);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private static async Task<PostDetail> GetAsync(HttpClient client, SeededSite site, Guid post) =>
        (await client.GetFromJsonAsync<PostDetail>($"{Posts(site.Slug)}/{post:D}", Web))!;

    private async Task<IReadOnlyList<PostSummary>> ListAsync(AccountId account, string slug)
    {
        using var client = _harness.ClientFor(account);
        return (await client.GetFromJsonAsync<PostSummaryPage>(Posts(slug), Web))!.Items;
    }

    private async Task<IReadOnlyList<PostRevision>> RevisionsAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>()
            .Set<PostRevision>().AsNoTracking().Where(r => r.PostId == post).ToListAsync();
    }
}
