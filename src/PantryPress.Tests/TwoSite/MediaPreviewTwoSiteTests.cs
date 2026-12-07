using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.TwoSite;

// PP6.9a (MED-003; tenancy.md, "Two-site test"): a photo's preview over ApiService. A ready photo with its files is its
// planned JPEG, for every member, which the browser keeps privately and asks about again each time: a copy still good is a
// 304 with nothing read, and a caller no longer a member, or a photo gone, is refused on that very question. A photo with
// nothing to show yet says so, and a store that cannot be read says to try again. B's members naming A's photo on B's slug hear what an id nobody holds hears;
// nobody outside A reaches A's previews; and the very same id on both sites is each site's own picture, read from its own
// folder. The public store is the in-memory one, so the file each site holds is known exactly.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaPreviewTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly byte[] TartPicture = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    private static readonly byte[] PlumPicture = [0xFF, 0xD8, 0xFF, 0xE0, 9, 8, 7];

    private readonly InMemoryMediaPublic _public = new();

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(
        database,
        withApi: true,
        apiServices: services => services.Replace(ServiceDescriptor.Singleton<IMediaPublic>(_public)));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_ready_photo_is_shown_as_its_planned_jpeg_to_every_member()
    {
        var world = await _harness.SeedAsync("mpv-shown");
        var photo = await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture);

        foreach (var account in new[] { world.A.Owner, world.A.Editor, world.A.Author })
        {
            using var client = _harness.ClientFor(account);
            using var answer = await client.GetAsync(Preview(world.A.Slug, photo.Id.Value));

            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal(MediaPreview.Jpeg, answer.Content.Headers.ContentType?.MediaType);
            var caching = answer.Headers.CacheControl!;
            Assert.Equal((true, true, null, false, false), (caching.Private, caching.NoCache, caching.MaxAge, caching.Public, caching.NoStore));
            Assert.NotNull(answer.Headers.ETag);
            Assert.False(answer.Headers.ETag.IsWeak);
            Assert.Equal(TartPicture, await answer.Content.ReadAsByteArrayAsync());
        }
    }

    // A copy the browser holds is asked about each time: still a member, and the photo still ready, is a 304 with nothing read
    // from the store - a store that is away does not matter - and the same tag; a weak spelling of it is the same tag.
    [Fact]
    public async Task A_copy_still_good_is_answered_without_reading_the_file()
    {
        var world = await _harness.SeedAsync("mpv-again");
        var photo = await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture);
        using var client = _harness.ClientFor(world.A.Editor);
        using var first = await client.GetAsync(Preview(world.A.Slug, photo.Id.Value));
        var tag = first.Headers.ETag!;
        _public.FailOpens = 1;

        foreach (var held in new[] { tag.ToString(), "W/" + tag.Tag, $"\"other\", {tag}" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Preview(world.A.Slug, photo.Id.Value));
            request.Headers.TryAddWithoutValidation("If-None-Match", held);
            using var again = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
            Assert.Equal(tag, again.Headers.ETag);
            Assert.True(again.Headers.CacheControl!.NoCache);
            Assert.Empty(await again.Content.ReadAsByteArrayAsync());
        }

        Assert.Equal(1, _public.FailOpens);
    }

    // Asking again is where a browser's copy is refused: a member suspended since, and a photo deleted or refused since, are
    // told what anyone else would be, never a 304.
    [Fact]
    public async Task A_copy_is_refused_once_the_caller_or_the_photo_no_longer_may_be_shown()
    {
        var world = await _harness.SeedAsync("mpv-revoked");
        var photo = await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture);
        using var owner = _harness.ClientFor(world.A.Owner);
        using var first = await owner.GetAsync(Preview(world.A.Slug, photo.Id.Value));
        var tag = first.Headers.ETag!.ToString();

        using (var suspended = _harness.ClientFor(world.A.Suspended))
        using (var refused = await suspended.SendAsync(Again(world.A.Slug, photo.Id.Value, tag)))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal(SiteErrors.SiteNotFound.Code, await refused.CodeAsync());
        }

        await _harness.ChangeAsync(world.A.Id, db => db.Remove(db.Set<MediaAsset>().Single(m => m.Id == photo.Id)));
        using var gone = await owner.SendAsync(Again(world.A.Slug, photo.Id.Value, tag));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(MediaErrors.PhotoNotFound.Code, await gone.CodeAsync());
    }

    // Still being checked or prepared, refused, or ready with its files not made: nothing to show, and never kept.
    [Theory]
    [InlineData(MediaStatus.Staged, false)]
    [InlineData(MediaStatus.Accepted, false)]
    [InlineData(MediaStatus.Rejected, false)]
    [InlineData(MediaStatus.Ready, false)]
    [InlineData(MediaStatus.Staged, true)]
    public async Task A_photo_with_nothing_to_show_yet_says_so(MediaStatus status, bool fileKept)
    {
        var world = await _harness.SeedAsync($"mpv-none-{(int)status}-{(fileKept ? 1 : 0)}");
        var photo = await PlantAsync(world.A.Id, status, fileKept ? TartPicture : null);

        using var client = _harness.ClientFor(world.A.Owner);
        using var answer = await client.GetAsync(Preview(world.A.Slug, photo.Id.Value));

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        Assert.Equal(MediaErrors.PhotoPreviewNotReady.Code, await answer.CodeAsync());
        Assert.Equal(["no-store"], answer.Headers.GetValues("Cache-Control"));
    }

    [Fact]
    public async Task A_store_that_cannot_be_read_says_to_try_again()
    {
        var world = await _harness.SeedAsync("mpv-away");
        var photo = await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture);
        _public.FailOpens = 1;

        using var client = _harness.ClientFor(world.A.Owner);
        using var answer = await client.GetAsync(Preview(world.A.Slug, photo.Id.Value));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal(MediaErrors.PhotoPreviewUnavailable.Code, await answer.CodeAsync());
        Assert.Equal("30", answer.Headers.RetryAfter?.ToString());
    }

    // B's members, on B's own slug, name A's real photos, whatever status each is at - so "nothing to show yet" is never told
    // of another site's photo - and holding A's tag: each hears exactly what an id nobody holds hears.
    [Fact]
    public async Task Another_sites_photo_is_no_photo_to_the_preview()
    {
        var world = await _harness.SeedAsync("mpv-other");
        var photos = new List<MediaAsset>();
        foreach (var status in new[] { MediaStatus.Ready, MediaStatus.Staged, MediaStatus.Accepted, MediaStatus.Rejected })
        {
            photos.Add(await PlantAsync(world.A.Id, status, TartPicture));
        }

        using var owner = _harness.ClientFor(world.A.Owner);
        using var shown = await owner.GetAsync(Preview(world.A.Slug, photos[0].Id.Value));
        var tag = shown.Headers.ETag!.ToString();

        foreach (var account in new[] { world.B.Owner, world.B.Editor, world.B.Author, world.Shared })
        {
            using var client = _harness.ClientFor(account);
            foreach (var a in photos)
            {
                using var real = await client.SendAsync(Again(world.B.Slug, a.Id.Value, tag));
                using var none = await client.SendAsync(Again(world.B.Slug, Guid.NewGuid(), tag));
                await TwoSiteChecks.AssertIndistinguishableAsync(real, none, HttpStatusCode.NotFound, MediaErrors.PhotoNotFound.Code);
            }
        }
    }

    // Not a member of A - B's Owner, a stranger, A's suspended members - is told what an unknown site tells.
    [Fact]
    public async Task Nobody_outside_a_site_sees_its_photos()
    {
        var world = await _harness.SeedAsync("mpv-outsider");
        var a = await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture);
        var missing = $"none-{Guid.NewGuid():N}"[..30];

        foreach (var account in new[] { world.B.Owner, world.Stranger, world.SuspendedOnA, world.A.Suspended })
        {
            using var client = _harness.ClientFor(account);
            using var onReal = await client.GetAsync(Preview(world.A.Slug, a.Id.Value));
            using var onNone = await client.GetAsync(Preview(missing, a.Id.Value));
            await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
        }
    }

    // The very same id on both sites is each site's own: each reads its own folder and has its own tag - with other bytes, and
    // with the very same bytes, where only the site tells the two apart - and the shared account, a member of both, sees each
    // site's picture on that site's slug alone, its copy of one never good for the other.
    [Theory]
    [InlineData("plum tart")]
    [InlineData("lemon tart")]
    public async Task The_same_id_on_both_sites_is_each_sites_own_picture(string bBytes)
    {
        var world = await _harness.SeedAsync(bBytes == "lemon tart" ? "mpv-same-file" : "mpv-same-id");
        var id = new MediaAssetId(Guid.NewGuid());
        await PlantAsync(world.A.Id, MediaStatus.Ready, TartPicture, id, "lemon tart");
        await PlantAsync(world.B.Id, MediaStatus.Ready, PlumPicture, id, bBytes);

        using var shared = _harness.ClientFor(world.Shared);
        using var onA = await shared.GetAsync(Preview(world.A.Slug, id.Value));
        using var onB = await shared.GetAsync(Preview(world.B.Slug, id.Value));

        Assert.Equal(TartPicture, await onA.Content.ReadAsByteArrayAsync());
        Assert.Equal(PlumPicture, await onB.Content.ReadAsByteArrayAsync());
        Assert.NotEqual(onA.Headers.ETag, onB.Headers.ETag);
        using var aCopyOnB = await shared.SendAsync(Again(world.B.Slug, id.Value, onA.Headers.ETag!.ToString()));
        Assert.Equal(HttpStatusCode.OK, aCopyOnB.StatusCode);
        Assert.Equal(PlumPicture, await aCopyOnB.Content.ReadAsByteArrayAsync());
    }

    private static string Preview(string slug, Guid photo) => $"/api/v1/sites/{slug}/media/{photo:D}/preview";

    /// <summary>The question a browser holding <paramref name="tag"/>'s copy asks.</summary>
    private static HttpRequestMessage Again(string slug, Guid photo, string tag)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Preview(slug, photo));
        request.Headers.TryAddWithoutValidation("If-None-Match", tag);
        return request;
    }

    /// <summary>
    /// A photo of <paramref name="site"/>, as far as <paramref name="status"/>, with <paramref name="picture"/> kept as its
    /// preview where its plan puts it - the folder of the site, its id, and its hash - or nothing kept.
    /// </summary>
    private async Task<MediaAsset> PlantAsync(
        SiteId site,
        MediaStatus status,
        byte[]? picture,
        MediaAssetId? id = null,
        string bytes = "lemon tart")
    {
        var row = MediaAssetRows.NewIn(site, status, id);
        MediaAssetRows.Plant(row, nameof(MediaAsset.ContentHash), MediaAssetRows.Hash(bytes));
        await _harness.ChangeAsync(site, db => db.Add(row));
        if (picture is not null)
        {
            _public.Put(site, MediaDerivatives.Folder(site, row.Id, row.ContentHash), MediaDerivatives.PreviewName(4032), picture);
        }

        return row;
    }
}
