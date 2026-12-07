using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP6.6: the library's routes in the two-site world (tenancy.md, "Two-site test"), over ApiService. The list is in the floor;
// B's members reach A's photo by none of the four routes and hear exactly what an id nobody holds hears; nobody outside A
// reaches A's library and hears what no site tells; the very same id on both sites is each site's own - to read, to change,
// to delete, and to be used by a post; and who may change what is decided per site, for the shared account too. The facade's
// own rules are MediaLibraryFacadeTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaLibraryTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_librarys_list_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("mlt-floor");

        // The floor seeds A's photo and then B's, so each answered id's site is known by which was made first.
        var made = new List<MediaAssetId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var photo = MediaAssetRows.NewReady(made.Count == 0 ? world.A.Id : world.B.Id);
                made.Add(photo.Id);
                db.Add(photo);
                return Task.FromResult(photo);
            },
            async services =>
            {
                var page = await services.GetRequiredService<IMediaLibraryFacade>()
                    .ListAsync(world.A.Owner, new ListMediaQuery(Limit: 100), CancellationToken.None);
                return [.. page.Value.Items.Select(p => new object?[] { made.IndexOf(new MediaAssetId(p.Id)) == 0 ? world.A.Id : world.B.Id, new MediaAssetId(p.Id) })];
            });
    }

    // ...and so is its keyset branch, the raw query a cursor sends the list through.
    [Fact]
    public async Task The_librarys_next_page_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("mlt-keyset");
        var made = new List<MediaAssetId>();
        var after = new MediaListPosition(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), new MediaAssetId(Guid.NewGuid()));
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var photo = MediaAssetRows.NewReady(made.Count == 0 ? world.A.Id : world.B.Id);
                made.Add(photo.Id);
                db.Add(photo);
                return Task.FromResult(photo);
            },
            async services =>
            {
                var cursor = MediaListCursor.After(after, new MediaListFilter(null, false));
                var page = await services.GetRequiredService<IMediaLibraryFacade>()
                    .ListAsync(world.A.Owner, new ListMediaQuery(Limit: 100, Cursor: cursor), CancellationToken.None);
                return [.. page.Value.Items.Select(p => new object?[] { made.IndexOf(new MediaAssetId(p.Id)) == 0 ? world.A.Id : world.B.Id, new MediaAssetId(p.Id) })];
            });
    }

    // The read a delete asks where a photo is used, in the floor: the uses index (PP6.7) naming the photo from a post's working
    // copy - in both images and its body - and from a live post's published revision, the same id on both sites. Working as
    // A, only A's post answers.
    [Fact]
    public async Task Where_a_photo_is_used_in_a_working_copy_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("mlt-uses-copy");
        var photo = Guid.NewGuid();
        var made = new List<PostId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<PostPhotoUse>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost(slug: $"uses-{made.Count}");
                (post.Status, post.FirstPublishedAt) = (PostStatus.Draft, null);
                post.SetBody(new BlockDocument([new ImageBlock(new BlockImage(photo, "A lemon tart"))]));
                post.SetImages(new PostImages(new PostImage(photo, "A lemon tart"), new PostImage(photo, "Pin it")));
                made.Add(post.Id);
                db.Add(post);
                PostRows.IndexPhotos(db, post);
                return Task.FromResult(db.ChangeTracker.Entries<PostPhotoUse>()
                    .Select(e => e.Entity)
                    .Single(u => u.PostId == post.Id && u.Place == PostPhotoPlace.Body));
            },
            async services => Keys(await UsesAsync(services, photo, made, world), photo, PostPhotoPlace.Body));
    }

    [Fact]
    public async Task Where_a_photo_is_used_in_what_readers_see_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("mlt-uses-live");
        var photo = Guid.NewGuid();
        var made = new List<PostId>();
        var revisions = new List<PostRevisionId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<PostPhotoUse>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                // Live, and its working copy no longer names the photo: only the published revision does.
                var post = PostRows.NewPost(slug: $"live-{made.Count}");
                var words = PostSnapshot.Of(post) with { Body = new BlockDocument([new ImageBlock(new BlockImage(photo, "A lemon tart"))]) };
                var revision = PostRevisionRules.NewPublishedRevision(
                    new PostRevisionId(Guid.NewGuid()),
                    post.Id,
                    1,
                    PostSnapshotJson.WritePublished(new PublishedPostSnapshot(words, [], [], [], [photo], PostImages.None)),
                    PostRows.Created);
                made.Add(post.Id);
                revisions.Add(revision.Id);
                db.Add(post);
                db.Add(revision);
                var use = new PostPhotoUse { PostId = post.Id, MediaAssetId = new MediaAssetId(photo), Place = PostPhotoPlace.Published };
                db.Add(use);
                return Task.FromResult(use);
            },
            async services => Keys(await UsesAsync(services, photo, made, world), photo, PostPhotoPlace.Published));
    }

    // B's members, on B's own slug, name A's real photo by every route: each hears exactly what an id nobody holds hears, and
    // A's photo is read, changed, and deleted by none of them.
    [Fact]
    public async Task Another_sites_photo_is_no_photo_to_any_route()
    {
        var world = await _harness.SeedAsync("mlt-other");
        var a = await PlantAsync(world.A.Id, uploader: world.A.Owner);
        var before = await RowAsync(world.A.Id, a.Id);
        var nobody = Guid.NewGuid();

        foreach (var account in new[] { world.B.Owner, world.B.Editor, world.B.Author, world.Shared })
        {
            using var client = _harness.ClientFor(account);
            using (var real = await client.GetAsync(One(world.B.Slug, a.Id.Value)))
            using (var none = await client.GetAsync(One(world.B.Slug, nobody)))
            {
                await TwoSiteChecks.AssertIndistinguishableAsync(real, none, HttpStatusCode.NotFound, MediaErrors.PhotoNotFound.Code);
            }

            var change = new UpdateMediaPhotoRequest(Version(before), "B's words", null, null, 1, 1);
            using (var real = await client.PutAsJsonAsync(One(world.B.Slug, a.Id.Value), change, Web))
            using (var none = await client.PutAsJsonAsync(One(world.B.Slug, nobody), change, Web))
            {
                await TwoSiteChecks.AssertIndistinguishableAsync(real, none, HttpStatusCode.NotFound, MediaErrors.PhotoNotFound.Code);
            }

            using (var real = await client.DeleteAsync(One(world.B.Slug, a.Id.Value)))
            using (var none = await client.DeleteAsync(One(world.B.Slug, nobody)))
            {
                await TwoSiteChecks.AssertIndistinguishableAsync(real, none, HttpStatusCode.NotFound, MediaErrors.PhotoNotFound.Code);
            }

            var page = await PageAsync(client, world.B.Slug);
            Assert.DoesNotContain(page.Items, p => p.Id == a.Id.Value);
        }

        var after = await RowAsync(world.A.Id, a.Id);
        Assert.Equal(before.AltText, after.AltText);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.EditVersion, after.EditVersion);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType));
        Assert.Empty(await MessagesAsync(world.B.Id, MediaPhotoDeletedMessage.OutboxType));
    }

    // Not a member of A - B's Owner, a stranger, A's suspended members - is told on every route what an unknown site tells.
    [Fact]
    public async Task Nobody_outside_a_site_reaches_its_library_and_is_told_only_what_no_site_tells()
    {
        var world = await _harness.SeedAsync("mlt-outsider");
        var a = await PlantAsync(world.A.Id, uploader: world.A.Owner);
        var before = await RowAsync(world.A.Id, a.Id);
        var missing = $"none-{Guid.NewGuid():N}"[..30];
        var change = new UpdateMediaPhotoRequest(Version(before), "Theirs", null, null, 1, 1);

        foreach (var account in new[] { world.B.Owner, world.Stranger, world.SuspendedOnA, world.A.Suspended })
        {
            using var client = _harness.ClientFor(account);
            foreach (var send in new Func<string, Task<HttpResponseMessage>>[]
            {
                slug => client.GetAsync($"/api/v1/sites/{slug}/media"),
                slug => client.GetAsync(One(slug, a.Id.Value)),
                slug => client.PutAsJsonAsync(One(slug, a.Id.Value), change, Web),
                slug => client.DeleteAsync(One(slug, a.Id.Value)),
            })
            {
                using var onReal = await send(world.A.Slug);
                using var onNone = await send(missing);
                await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
            }
        }

        Assert.Equal(before.Version, (await RowAsync(world.A.Id, a.Id)).Version);
    }

    // The very same id on both sites is each site's own: A's post naming it keeps A's from being deleted and says nothing to
    // B, whose own is deleted - its removal staged on B alone, with B's hash - and a change on one never reaches the other.
    [Fact]
    public async Task The_same_id_on_both_sites_is_each_sites_own()
    {
        var world = await _harness.SeedAsync("mlt-same");
        var id = new MediaAssetId(Guid.NewGuid());
        await PlantAsync(world.A.Id, world.A.Owner, id);
        var b = MediaAssetRows.NewReady(world.B.Id, id);
        MediaAssetRows.Plant(b, nameof(MediaAsset.ContentHash), MediaAssetRows.Hash("plum tart"));
        MediaAssetRows.Plant(b, nameof(MediaAsset.CreatedByAccountId), world.B.Owner);
        await _harness.ChangeAsync(world.B.Id, db => db.Add(b));
        var post = PostRows.NewPost(slug: "lemon-tart");
        (post.Status, post.FirstPublishedAt, post.AuthorAccountId) = (PostStatus.Draft, null, world.A.Owner);
        post.SetBody(new BlockDocument([new ImageBlock(new BlockImage(id.Value, "A lemon tart"))]));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            PostRows.IndexPhotos(db, post);
        });

        using var bOwner = _harness.ClientFor(world.B.Owner);
        var read = await (await bOwner.GetAsync(One(world.B.Slug, id.Value))).Content.ReadFromJsonAsync<MediaPhoto>(Web);
        using (var changed = await bOwner.PutAsJsonAsync(
            One(world.B.Slug, id.Value),
            new UpdateMediaPhotoRequest(read!.Version, "B's plum tart", null, null, 10, 20),
            Web))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        using (var deleted = await bOwner.DeleteAsync(One(world.B.Slug, id.Value)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var removals = await MessagesAsync(world.B.Id, MediaPhotoDeletedMessage.OutboxType);
        Assert.Equal(2, removals.Count);
        Assert.All(removals, removal => Assert.Contains(Convert.ToHexStringLower(b.ContentHash), removal.Payload, StringComparison.Ordinal));
        Assert.Empty(await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType));

        var a = await RowAsync(world.A.Id, id);
        Assert.Equal(("A lemon tart with a slice cut out", (short)333), (a.AltText, a.FocalX));
        Assert.Single(await MessagesAsync(world.B.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Empty(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));

        using var aOwner = _harness.ClientFor(world.A.Owner);
        using var refused = await aOwner.DeleteAsync(One(world.A.Slug, id.Value));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        var use = Assert.Single(problem.RootElement.GetProperty(MediaErrors.UsesExtension).EnumerateArray());
        Assert.Equal(post.Id.Value, use.GetProperty("id").GetGuid());
    }

    // A refused delete over the wire: 409, its code, and where the photo is used, in the wire's own names.
    [Fact]
    public async Task A_refused_delete_answers_where_the_photo_is_used()
    {
        var world = await _harness.SeedAsync("mlt-uses");
        var a = await PlantAsync(world.A.Id, uploader: world.A.Owner);
        var post = PostRows.NewPost(slug: "lemon-tart");
        (post.Status, post.FirstPublishedAt, post.AuthorAccountId) = (PostStatus.Draft, null, world.A.Editor);
        post.SetBody(new BlockDocument([new ImageBlock(new BlockImage(a.Id.Value, "A lemon tart"))]));
        post.DeletedAt = PostRows.Created.AddHours(3);
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            PostRows.IndexPhotos(db, post);
        });

        using var client = _harness.ClientFor(world.A.Owner);
        using var refused = await client.DeleteAsync(One(world.A.Slug, a.Id.Value));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(MediaErrors.PhotoInUseCode, await refused.CodeAsync());
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        var use = Assert.Single(problem.RootElement.GetProperty("uses").EnumerateArray());
        Assert.Equal(["id", "inTrash", "kind", "places", "title"], use.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("post", use.GetProperty("kind").GetString());
        Assert.Equal(post.Id.Value, use.GetProperty("id").GetGuid());
        Assert.Equal("Lemon tart", use.GetProperty("title").GetString());
        Assert.True(use.GetProperty("inTrash").GetBoolean());
        Assert.Equal(["body"], use.GetProperty("places").EnumerateArray().Select(p => p.GetString()));
    }

    // SITE-010 per site: an Author changes and deletes only their own photos; the shared account - an Author on A, an Owner on
    // B - carries a different role into each.
    [Fact]
    public async Task Who_may_change_a_photo_is_decided_per_site()
    {
        var world = await _harness.SeedAsync("mlt-roles");
        var aOwners = await PlantAsync(world.A.Id, uploader: world.A.Owner);
        var aShared = await PlantAsync(world.A.Id, uploader: world.Shared);
        var bOwners = await PlantAsync(world.B.Id, uploader: world.B.Owner);
        using var shared = _harness.ClientFor(world.Shared);

        Assert.Equal(HttpStatusCode.Forbidden, (await ChangeAsync(shared, world.A, aOwners)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(shared, world.A, aShared)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(shared, world.B, bOwners)).StatusCode);
        using (var forbidden = await shared.DeleteAsync(One(world.A.Slug, aOwners.Id.Value)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(MediaErrors.PhotoNotYours.Code, await forbidden.CodeAsync());
        }

        using var editor = _harness.ClientFor(world.A.Editor);
        Assert.Equal(HttpStatusCode.OK, (await ChangeAsync(editor, world.A, aShared)).StatusCode);
        using (var deleted = await editor.DeleteAsync(One(world.A.Slug, aOwners.Id.Value)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
    }

    // A delete sent again with its key gets the first answer back; one sent again without is told the photo is not there.
    [Fact]
    public async Task A_delete_retried_with_its_key_gets_the_first_answer()
    {
        var world = await _harness.SeedAsync("mlt-retry");
        var a = await PlantAsync(world.A.Id, uploader: world.A.Owner);
        using var client = _harness.ClientFor(world.A.Owner);
        var key = Guid.NewGuid().ToString("N");

        foreach (var _ in new[] { 1, 2 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, One(world.A.Slug, a.Id.Value));
            request.Headers.Add("Idempotency-Key", key);
            using var answer = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode);
        }

        using var again = await client.DeleteAsync(One(world.A.Slug, a.Id.Value));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal(2, (await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType)).Count);
    }

    // The posts IPhotoUses answers for photo, working as the scope's site, keyed as the floor keys them.
    private static async Task<IReadOnlyCollection<object?[]>> UsesAsync(IServiceProvider services, Guid photo, List<PostId> made, TwoSiteWorld world)
    {
        var uses = new List<PhotoUse>();
        foreach (var source in services.GetServices<IPhotoUses>())
        {
            uses.AddRange(await source.FindAsync(new MediaAssetId(photo), new PhotoUseViewer(world.A.Owner, SeesAll: true), CancellationToken.None));
        }

        return [.. uses.Select(u => new PostId(u.Id!.Value)).Select(id => new object?[] { made.IndexOf(id) == 0 ? world.A.Id : world.B.Id, id })];
    }

    /// <summary>The uses index's keys for the posts <paramref name="uses"/> found, at <paramref name="place"/>.</summary>
    private static IReadOnlyCollection<object?[]> Keys(IReadOnlyCollection<object?[]> uses, Guid photo, PostPhotoPlace place) =>
        [.. uses.Select(u => new object?[] { u[0], u[1], new MediaAssetId(photo), place })];

    private static string One(string slug, Guid photo) => $"/api/v1/sites/{slug}/media/{photo:D}";

    private static string Version(MediaAsset row) => row.EditVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<MediaPhotoPage> PageAsync(HttpClient client, string slug)
    {
        using var response = await client.GetAsync($"/api/v1/sites/{slug}/media?limit=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MediaPhotoPage>(Web))!;
    }

    private async Task<HttpResponseMessage> ChangeAsync(HttpClient client, SeededSite site, MediaAsset photo)
    {
        var row = await RowAsync(site.Id, photo.Id);
        return await client.PutAsJsonAsync(
            One(site.Slug, photo.Id.Value),
            new UpdateMediaPhotoRequest(Version(row), $"Changed {Guid.NewGuid():N}", null, null, 1, 1),
            Web);
    }

    private async Task<MediaAsset> PlantAsync(SiteId site, AccountId uploader, MediaAssetId? id = null)
    {
        var row = MediaAssetRows.NewReady(site, id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.CreatedByAccountId), uploader);
        await _harness.ChangeAsync(site, db => db.Add(row));
        return row;
    }

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>()
            .AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<List<OutboxMessage>> MessagesAsync(SiteId site, string type)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }
}
