using System.Net;
using Aspire.Hosting.Testing;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.ApiService.Hosting;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.ServiceDefaults.EdgeHardening;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.TwoSite;

// PP6.2 (tenancy.md, "Two-site test"): uploading a photo over ApiService, into the test AppHost's real blob store. The same
// file sent to both sites is two photos, each in its own site's folder and row; a member of B cannot reach A's library, and
// is told exactly what an unknown site tells; nothing a request carries moves an upload to another site; and every refusal -
// a bad name, no photo, too much - keeps nothing on either site. The upload route's answers and limits are checked here too,
// end to end, the instance's own cap on uploads at once among them (PP6.8).
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaUploadTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;
    private BlobContainerClient _staging = null!;

    public async Task InitializeAsync()
    {
        _harness = await TwoSiteHarness.CreateAsync(database, withApi: true);
        var blobs = await database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string.");
        _staging = new BlobServiceClient(blobs).GetBlobContainerClient(MediaStorage.StagingContainer);
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_same_file_sent_to_both_sites_is_two_photos_each_in_its_own_site()
    {
        var world = await _harness.SeedAsync("mut-twins");
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 2 * 1024 * 1024);

        // Shared is an Author on A and an Owner on B: one account, one file, two libraries.
        using var shared = _harness.ClientFor(world.Shared);
        var onA = await UploadedAsync(await UploadAsync(shared, world.A.Slug, "IMG_0042.jpg", file));
        var onB = await UploadedAsync(await UploadAsync(shared, world.B.Slug, "IMG_0042.jpg", file));

        Assert.NotEqual(onA.Id, onB.Id);
        Assert.Equal([MediaAsset.OriginalBlobName(world.A.Id, onA.Id)], await NamesAsync(world.A.Id));
        Assert.Equal([MediaAsset.OriginalBlobName(world.B.Id, onB.Id)], await NamesAsync(world.B.Id));
        Assert.Equal(file, await StagedAsync(world.A.Id, onA.Id));
        Assert.Equal(file, await StagedAsync(world.B.Id, onB.Id));

        // Each row is its own site's, with the same hash, and neither site sees the other's.
        Assert.Equal([onA.Id], await IdsAsync(world.A.Id));
        Assert.Equal([onB.Id], await IdsAsync(world.B.Id));
        Assert.Equal(SHA256.HashData(file), (await RowAsync(world.A.Id, onA.Id))!.ContentHash);
        Assert.Equal(SHA256.HashData(file), (await RowAsync(world.B.Id, onB.Id))!.ContentHash);
        Assert.Null(await RowAsync(world.A.Id, onB.Id));
        Assert.Null(await RowAsync(world.B.Id, onA.Id));
    }

    // The new read path (the upload's own look for a row it may already have saved): an id finds only the entered site's row,
    // even when the other site holds a row with the very same id.
    [Fact]
    public async Task The_uploads_own_read_finds_only_the_entered_sites_row()
    {
        var world = await _harness.SeedAsync("mut-read");
        var id = new MediaAssetId(Guid.NewGuid());
        var onA = MediaAssetRows.NewStaged(id);
        var onB = MediaAssetRows.NewStaged(id);
        onB.Caption = "B's own";
        await _harness.ChangeAsync(world.A.Id, db => db.Add(onA));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(onB));

        await using (var scope = _harness.In(world.A.Id))
        {
            var found = await scope.ServiceProvider.GetRequiredService<MediaAssetRepository>().FindAsync(id, CancellationToken.None);
            Assert.Equal(world.A.Id, found!.SiteId);
            Assert.Null(found.Caption);
        }

        // Every id either site was given is asked after, working as A: only A's comes back.
        var made = new List<MediaAssetId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var asset = MediaAssetRows.NewStaged();
                made.Add(asset.Id);
                db.Add(asset);
                return Task.FromResult(asset);
            },
            async services =>
            {
                var repository = services.GetRequiredService<MediaAssetRepository>();
                var keys = new List<object?[]>();
                foreach (var each in made)
                {
                    if (await repository.FindAsync(each, CancellationToken.None) is { } row)
                    {
                        keys.Add([row.SiteId, row.Id]);
                    }
                }

                return keys;
            });
    }

    // Not a member of A - B's Owner, a stranger, A's suspended members - is told what an unknown site tells, and nothing is
    // written to either site. Whatever the upload holds: a good photo, a refused name, bytes that are no photo, and a body
    // larger than the limit sent in chunks are all the policy's 404, because the policy answers before anything is read.
    [Fact]
    public async Task Nobody_outside_a_site_can_upload_to_it_and_is_told_only_what_no_site_tells()
    {
        var world = await _harness.SeedAsync("mut-outsider");
        var missing = $"none-{Guid.NewGuid():N}"[..30];
        var uploads = new (string Name, Func<HttpContent> Body)[]
        {
            ("IMG_0042.png", () => Body(MediaUploadFacadeTests.Photo(MediaType.Png, 4_000))),
            ("../IMG_0042.png", () => Body(MediaUploadFacadeTests.Photo(MediaType.Png, 4_000))),
            ("logo.png", () => Body(Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"/>"))),
            ("big.jpg", () => Chunked(MediaUploadFacadeTests.Photo(MediaType.Jpeg, (int)MediaLimits.MaxUploadBytes + 70_000))),
        };

        foreach (var account in new[] { world.B.Owner, world.Stranger, world.SuspendedOnA, world.A.Suspended })
        {
            using var client = _harness.ClientFor(account);
            foreach (var (name, body) in uploads)
            {
                using var onReal = await client.PostAsync($"{Media(world.A.Slug)}?fileName={Uri.EscapeDataString(name)}", body());
                using var onNone = await client.PostAsync($"{Media(missing)}?fileName={Uri.EscapeDataString(name)}", body());
                await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
            }
        }

        await AssertNothingKeptAsync(world);
    }

    // Every member may upload, Authors included; the photo is the uploader's on record.
    [Fact]
    public async Task Every_member_may_upload_and_is_kept_as_its_uploader()
    {
        var world = await _harness.SeedAsync("mut-members");

        foreach (var account in new[] { world.A.Owner, world.A.Editor, world.A.Author })
        {
            using var client = _harness.ClientFor(account);
            var uploaded = await UploadedAsync(await UploadAsync(client, world.A.Slug, "IMG_0042.webp", MediaUploadFacadeTests.Photo(MediaType.WebP, 800)));
            Assert.Equal(account, (await RowAsync(world.A.Id, uploaded.Id))!.CreatedByAccountId);
        }
    }

    // A site id in the query string or a header names nothing: the route's slug and the caller's membership decide.
    [Fact]
    public async Task Nothing_a_request_carries_moves_an_upload_to_another_site()
    {
        var world = await _harness.SeedAsync("mut-smuggle");
        using var shared = _harness.ClientFor(world.Shared);
        var other = world.B.Id.Value.ToString("D");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{Media(world.A.Slug)}?fileName=IMG_0042.jpg&siteId={other}&site={other}&siteSlug={world.B.Slug}")
        {
            Content = Body(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 1_000)),
        };
        request.Headers.Add("X-PP-Site", other);
        request.Headers.Add("X-Site-Id", other);
        var uploaded = await UploadedAsync(await shared.SendAsync(request));

        Assert.Equal([uploaded.Id], await IdsAsync(world.A.Id));
        Assert.Empty(await IdsAsync(world.B.Id));
        Assert.Empty(await NamesAsync(world.B.Id));
    }

    // The hand-off's "B cannot overwrite A's staged upload": a photo's id in the request names nothing. Each upload is a new
    // id the server chose, and A's file and row stay exactly as they were, whoever sends A's id, on either site.
    [Fact]
    public async Task A_photos_id_in_the_request_never_names_the_upload()
    {
        var world = await _harness.SeedAsync("mut-overwrite");
        using var owner = _harness.ClientFor(world.A.Owner);
        var original = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 3_000);
        var onA = await UploadedAsync(await UploadAsync(owner, world.A.Slug, "IMG_0042.jpg", original));
        var before = await RowAsync(world.A.Id, onA.Id);
        var id = onA.Id.Value.ToString("D");

        using var shared = _harness.ClientFor(world.Shared);
        foreach (var (client, slug) in new[] { (owner, world.A.Slug), (shared, world.B.Slug), (shared, world.A.Slug) })
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{Media(slug)}?fileName=IMG_0042.jpg&id={id}&mediaId={id}&assetId={id}")
            {
                Content = Body(MediaUploadFacadeTests.Photo(MediaType.Png, 5_000)),
            };
            request.Headers.Add("X-PP-Media-Id", id);
            var uploaded = await UploadedAsync(await client.SendAsync(request));
            Assert.NotEqual(onA.Id, uploaded.Id);
        }

        Assert.Equal(original, await StagedAsync(world.A.Id, onA.Id));
        var after = await RowAsync(world.A.Id, onA.Id);
        Assert.Equal(before!.Version, after!.Version);
        Assert.Equal(before.ContentHash, after.ContentHash);
        Assert.DoesNotContain(MediaAsset.OriginalBlobName(world.B.Id, onA.Id), await NamesAsync(world.B.Id));
    }

    // The content type a client sends decides nothing: a photo is a photo under any of them, or none, and a photo wrapped in
    // a form is not a photo's bytes.
    [Fact]
    public async Task The_content_type_decides_nothing()
    {
        var world = await _harness.SeedAsync("mut-types");
        using var owner = _harness.ClientFor(world.A.Owner);

        foreach (var contentType in new[] { "image/jpeg", "image/heic", "text/html", "application/json", "multipart/form-data; boundary=x", null })
        {
            var content = new ByteArrayContent(MediaUploadFacadeTests.Photo(MediaType.WebP, 900));
            content.Headers.ContentType = contentType is null ? null : MediaTypeHeaderValue.Parse(contentType);
            using var response = await owner.PostAsync($"{Media(world.A.Slug)}?fileName=IMG_0042.webp", content);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("webp", body.RootElement.GetProperty("type").GetString());
        }

        using var form = new MultipartFormDataContent { { new ByteArrayContent(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 900)), "file", "IMG_0042.jpg" } };
        using var wrapped = await owner.PostAsync($"{Media(world.A.Slug)}?fileName=IMG_0042.jpg", form);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrapped.StatusCode);
        Assert.Equal(MediaErrors.PhotoTypeUnsupported.Code, await wrapped.CodeAsync());
        Assert.Equal(6, (await IdsAsync(world.A.Id)).Count);
    }

    // An upload is not repeatable: an Idempotency-Key is ignored, and the same request twice is two photos.
    [Fact]
    public async Task An_idempotency_key_is_ignored_and_each_upload_is_another_photo()
    {
        var world = await _harness.SeedAsync("mut-key");
        using var owner = _harness.ClientFor(world.A.Owner);
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 700);

        var ids = new List<MediaAssetId>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{Media(world.A.Slug)}?fileName=IMG_0042.jpg") { Content = Body(file) };
            request.Headers.Add("Idempotency-Key", "same-key");
            using var response = await owner.SendAsync(request);
            Assert.False(response.Headers.Contains("Idempotent-Replayed"));
            ids.Add((await UploadedAsync(response)).Id);
        }

        Assert.NotEqual(ids[0], ids[1]);
        Assert.Equal(2, (await IdsAsync(world.A.Id)).Count);
    }

    // What a hostile name holds reaches the validator through the query's own decoding, and is refused there.
    [Theory]
    [InlineData("IMG%00.jpg")]
    [InlineData("photo%E2%80%AEgpj.exe")]
    [InlineData("IMG%0D%0A.jpg")]
    [InlineData("..%2F..%2FIMG.jpg")]
    [InlineData("C%3A%5Cfakepath%5CIMG.jpg")]
    public async Task A_hostile_name_is_refused_end_to_end(string encoded)
    {
        var world = await _harness.SeedAsync("mut-hostile");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var response = await owner.PostAsync($"{Media(world.A.Slug)}?fileName={encoded}", Body(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("fileName", out _));
        await AssertNothingKeptAsync(world);
    }

    // The answer: 201, the photo as it is now, its type by the format's own name, no hash and no place, and nothing cached;
    // and, since the photo has a read route (PP6.6), where it is read, which reads the same photo back.
    [Fact]
    public async Task An_upload_answers_the_photo_and_nothing_private()
    {
        var world = await _harness.SeedAsync("mut-answer");
        using var owner = _harness.ClientFor(world.A.Owner);

        using var response = await UploadAsync(owner, world.A.Slug, "tarte été.webp", MediaUploadFacadeTests.Photo(MediaType.WebP, 1_234));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal(
            ["createdAt", "fileName", "id", "sizeBytes", "status", "type"],
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("tarte été.webp", root.GetProperty("fileName").GetString());
        Assert.Equal("webp", root.GetProperty("type").GetString());
        Assert.Equal("staged", root.GetProperty("status").GetString());
        Assert.Equal(1_234, root.GetProperty("sizeBytes").GetInt64());

        var id = root.GetProperty("id").GetGuid();
        Assert.Equal($"{Media(world.A.Slug)}/{id:D}", response.Headers.Location?.OriginalString);
        using var read = await owner.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var photo = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        Assert.Equal(id, photo.RootElement.GetProperty("id").GetGuid());
        Assert.Equal("staged", photo.RootElement.GetProperty("status").GetString());
    }

    // Every refusal keeps nothing on either site: a name that is no name, bytes that are no photo, a declared size over the
    // limit (the edge's), and a body that turns out larger than the limit while it is read (the module's).
    [Fact]
    public async Task Every_refusal_keeps_nothing()
    {
        var world = await _harness.SeedAsync("mut-refusals");
        using var owner = _harness.ClientFor(world.A.Owner);

        using (var badName = await UploadAsync(owner, world.A.Slug, "../IMG_0042.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
            Assert.Equal("validation-failed", await badName.CodeAsync());
            using var problem = JsonDocument.Parse(await badName.Content.ReadAsStringAsync());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("fileName", out _));
        }

        using (var noName = await owner.PostAsync(Media(world.A.Slug), Body(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        }

        foreach (var bytes in new[] { "<!doctype html><script>alert(1)</script>", "<svg onload=\"alert(1)\"/>", string.Empty })
        {
            using var notAPhoto = await UploadAsync(owner, world.A.Slug, "IMG_0042.jpg", Encoding.UTF8.GetBytes(bytes));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, notAPhoto.StatusCode);
            Assert.Equal(MediaErrors.PhotoTypeUnsupported.Code, await notAPhoto.CodeAsync());
        }

        using (var declared = new HttpRequestMessage(HttpMethod.Post, $"{Media(world.A.Slug)}?fileName=big.jpg"))
        {
            declared.Content = Body(MediaUploadFacadeTests.Photo(MediaType.Jpeg, (int)RequestLimits.PhotoUploadBodyBytes + 1));
            using var tooLarge = await owner.SendAsync(declared);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
            Assert.Equal(RequestLimits.TooLargeCode, await tooLarge.CodeAsync());
        }

        // Declared over the photo limit but under the route's whole ceiling: the module's answer, on the declared length,
        // never the edge's - one failure, one code, whatever the transport did.
        using (var declared = new HttpRequestMessage(HttpMethod.Post, $"{Media(world.A.Slug)}?fileName=big.jpg"))
        {
            declared.Content = Body(MediaUploadFacadeTests.Photo(MediaType.Jpeg, (int)MediaLimits.MaxUploadBytes + 1));
            using var tooLarge = await owner.SendAsync(declared);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
            Assert.Equal(MediaErrors.PhotoTooLarge.Code, await tooLarge.CodeAsync());
        }

        // No length declared - sent in chunks - and larger than the limit: read to one byte past it, then refused in plain words.
        using (var chunked = new HttpRequestMessage(HttpMethod.Post, $"{Media(world.A.Slug)}?fileName=big.jpg"))
        {
            chunked.Content = Chunked(MediaUploadFacadeTests.Photo(MediaType.Jpeg, (int)MediaLimits.MaxUploadBytes + 70_000));
            using var tooLarge = await owner.SendAsync(chunked);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
            Assert.Equal(MediaErrors.PhotoTooLarge.Code, await tooLarge.CodeAsync());
        }

        await AssertNothingKeptAsync(world);
    }

    // A photo at the limit goes through end to end, past the host's one-mebibyte ceiling for every other route.
    [Fact]
    public async Task A_photo_at_the_limit_is_uploaded()
    {
        var world = await _harness.SeedAsync("mut-limit");
        using var owner = _harness.ClientFor(world.A.Owner);
        var file = MediaUploadFacadeTests.Photo(MediaType.Heic, (int)MediaLimits.MaxUploadBytes);

        var uploaded = await UploadedAsync(await UploadAsync(owner, world.A.Slug, "IMG_0042.HEIC", file));

        Assert.Equal(MediaLimits.MaxUploadBytes, uploaded.SizeBytes);
        Assert.Equal(file, await StagedAsync(world.A.Id, uploaded.Id));
    }

    // Its own allowance, per account: the next upload in the minute is refused before a byte of it is read.
    [Fact]
    public async Task Uploads_have_their_own_allowance()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PhotoUploadsPerAccountPerMinute"] = "1" });
        var world = await harness.SeedAsync("mut-allowance");
        using var owner = harness.ClientFor(world.A.Owner);

        using var first = await UploadAsync(owner, world.A.Slug, "IMG_0042.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
        using var second = await UploadAsync(owner, world.A.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.NotNull(second.Headers.RetryAfter);
        Assert.Single(await NamesAsync(world.A.Id));

        // The allowance is the account's, across its sites, and nobody else's: another member of A still uploads.
        using var editor = harness.ClientFor(world.A.Editor);
        using var other = await UploadAsync(editor, world.A.Slug, "IMG_0044.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    // Only so many at once, per account: while one upload is still streaming, a second from the same account is refused at
    // once and told to come back shortly; another account is not held up.
    [Fact]
    public async Task Only_so_many_uploads_stream_at_once()
    {
        // Staging inside ApiService says when it starts - past the limiter, so the first upload holds its place by then - and
        // waits to be let go, so that upload is still streaming while the others are tried.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PhotoUploadsAtOncePerAccount"] = "1" },
            apiServices: services => services.Replace(ServiceDescriptor.Scoped<IMediaStaging>(provider =>
                new SignallingStaging(new AzureBlobMediaStaging(provider.GetRequiredService<BlobServiceClient>()), started, release.Task))));
        var world = await harness.SeedAsync("mut-at-once");
        using var owner = harness.ClientFor(world.A.Owner);

        var streaming = UploadAsync(owner, world.A.Slug, "slow.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 20_000));
        if (await Task.WhenAny(started.Task, streaming, Task.Delay(TimeSpan.FromSeconds(30))) != started.Task)
        {
            Assert.True(streaming.IsCompleted, "The first upload never reached staging.");
            using var ended = await streaming;
            Assert.Fail($"The first upload ended before it was staged: {(int)ended.StatusCode} {await ended.Content.ReadAsStringAsync()}");
        }

        using (var second = await UploadAsync(owner, world.A.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
            Assert.Equal("5", second.Headers.GetValues("Retry-After").Single());
        }

        using (var editor = harness.ClientFor(world.A.Editor))
        using (var other = await UploadAsync(editor, world.A.Slug, "IMG_0044.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)))
        {
            Assert.Equal(HttpStatusCode.Created, other.StatusCode);
        }

        release.SetResult();
        using var first = await streaming;
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
    }

    // PP6.8: only so many at once on one instance, whoever sends them. While one account's upload is still streaming, another
    // account's - on the other site - is refused at once and told to come back shortly, having spent none of its own
    // allowance; every other route goes on as before; and once the first is done, the second is taken.
    [Fact]
    public async Task Only_so_many_uploads_stream_at_once_on_one_instance_whoever_sends_them()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?>
            {
                ["RateLimits:PhotoUploadsAtOncePerInstance"] = "1",
                ["RateLimits:PhotoUploadsPerAccountPerMinute"] = "2",
            },
            apiServices: services => services.Replace(ServiceDescriptor.Scoped<IMediaStaging>(provider =>
                new SignallingStaging(new AzureBlobMediaStaging(provider.GetRequiredService<BlobServiceClient>()), started, release.Task))));
        var world = await harness.SeedAsync("mut-instance");
        using var aOwner = harness.ClientFor(world.A.Owner);
        using var bOwner = harness.ClientFor(world.B.Owner);

        var streaming = UploadAsync(aOwner, world.A.Slug, "slow.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 20_000));
        if (await Task.WhenAny(started.Task, streaming, Task.Delay(TimeSpan.FromSeconds(30))) != started.Task)
        {
            Assert.True(streaming.IsCompleted, "The first upload never reached staging.");
            using var ended = await streaming;
            Assert.Fail($"The first upload ended before it was staged: {(int)ended.StatusCode} {await ended.Content.ReadAsStringAsync()}");
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var refused = await UploadAsync(bOwner, world.B.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Equal("5", refused.Headers.GetValues("Retry-After").Single());
            Assert.Equal("too-many-requests", await refused.CodeAsync());
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal(ApiRateLimits.BusyTitle, problem.RootElement.GetProperty("title").GetString());
        }

        using (var library = await bOwner.GetAsync($"{Media(world.B.Slug)}/storage"))
        {
            Assert.Equal(HttpStatusCode.OK, library.StatusCode);
        }

        release.SetResult();
        using (var first = await streaming)
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        // Three refusals spent none of B's two a minute.
        using var taken = await UploadAsync(bOwner, world.B.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
    }

    // PP6.8, from the isolation review: one site may hold only so many of the instance's places, whoever of its members sends
    // them (tenancy.md rule 8). With A at its one, A's other member is refused and B's Owner is taken.
    [Fact]
    public async Task One_site_holds_only_so_many_of_the_instances_places()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PhotoUploadsAtOncePerSite"] = "1" },
            apiServices: services => services.Replace(ServiceDescriptor.Scoped<IMediaStaging>(provider =>
                new SignallingStaging(new AzureBlobMediaStaging(provider.GetRequiredService<BlobServiceClient>()), started, release.Task))));
        var world = await harness.SeedAsync("mut-site-cap");
        using var aOwner = harness.ClientFor(world.A.Owner);
        using var aEditor = harness.ClientFor(world.A.Editor);
        using var bOwner = harness.ClientFor(world.B.Owner);

        var streaming = UploadAsync(aOwner, world.A.Slug, "slow.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 20_000));
        if (await Task.WhenAny(started.Task, streaming, Task.Delay(TimeSpan.FromSeconds(30))) != started.Task)
        {
            Assert.True(streaming.IsCompleted, "The first upload never reached staging.");
            using var ended = await streaming;
            Assert.Fail($"The first upload ended before it was staged: {(int)ended.StatusCode} {await ended.Content.ReadAsStringAsync()}");
        }

        using (var refused = await UploadAsync(aEditor, world.A.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Equal("5", refused.Headers.GetValues("Retry-After").Single());
        }

        using (var other = await UploadAsync(bOwner, world.B.Slug, "IMG_0044.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500)))
        {
            Assert.Equal(HttpStatusCode.Created, other.StatusCode);
        }

        release.SetResult();
        using (var first = await streaming)
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using var taken = await UploadAsync(aEditor, world.A.Slug, "IMG_0043.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
    }

    // PP6.8: an upload refused once it holds a place - not a photo, too large - gives the place back, so refusals never use
    // up the instance's.
    [Fact]
    public async Task A_refused_upload_gives_its_place_back()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?>
            {
                ["RateLimits:PhotoUploadsAtOncePerInstance"] = "1",
                ["RateLimits:PhotoUploadsAtOncePerSite"] = "1",
            });
        var world = await harness.SeedAsync("mut-gives-back");
        using var owner = harness.ClientFor(world.A.Owner);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var notAPhoto = await UploadAsync(owner, world.A.Slug, "logo.png", Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"/>"));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, notAPhoto.StatusCode);
        }

        using var taken = await UploadAsync(owner, world.A.Slug, "IMG_0042.jpg", MediaUploadFacadeTests.Photo(MediaType.Jpeg, 500));
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
    }

    private static string Media(string slug) => $"/api/v1/sites/{slug}/media";

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string slug, string name, byte[] file) =>
        client.PostAsync($"{Media(slug)}?fileName={Uri.EscapeDataString(name)}", Body(file));

    private static ByteArrayContent Body(byte[] file)
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    /// <summary>A body sent in chunks, its length never told.</summary>
    private static StreamContent Chunked(byte[] file)
    {
        var content = new StreamContent(new UnknownLength(file));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    private static async Task<Uploaded> UploadedAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = body.RootElement;
            return new Uploaded(new MediaAssetId(root.GetProperty("id").GetGuid()), root.GetProperty("sizeBytes").GetInt64());
        }
    }

    /// <summary>What a test reads back from an upload's answer: the photo's id, typed, and its size.</summary>
    private sealed record Uploaded(MediaAssetId Id, long SizeBytes);

    private async Task<byte[]> StagedAsync(SiteId site, MediaAssetId id) =>
        (await _staging.GetBlobClient(MediaAsset.OriginalBlobName(site, id)).DownloadContentAsync()).Value.Content.ToArray();

    private async Task<List<string>> NamesAsync(SiteId site)
    {
        var names = new List<string>();
        await foreach (var item in _staging.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"{site.Value:D}/", CancellationToken.None))
        {
            names.Add(item.Name);
        }

        return names;
    }

    private async Task<List<MediaAssetId>> IdsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().Select(m => m.Id).ToListAsync();
    }

    private async Task<MediaAsset?> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == id);
    }

    private async Task AssertNothingKeptAsync(TwoSiteWorld world)
    {
        foreach (var site in new[] { world.A.Id, world.B.Id })
        {
            Assert.Empty(await NamesAsync(site));
            Assert.Empty(await IdsAsync(site));
        }
    }

    /// <summary>Staging that says when its first upload has begun, holds that one until let go, then stages as the store does.</summary>
    private sealed class SignallingStaging(IMediaStaging inner, TaskCompletionSource started, Task release) : IMediaStaging
    {
        public async Task StageAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
        {
            if (started.TrySetResult())
            {
                await release.WaitAsync(cancellationToken);
            }

            await inner.StageAsync(site, asset, content, cancellationToken);
        }

        public Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
            inner.RemoveAsync(site, asset, cancellationToken);

        public Task<StagedFileRead> OpenAsync(SiteId site, MediaAssetId asset, string? expectedVersion, CancellationToken cancellationToken) =>
            inner.OpenAsync(site, asset, expectedVersion, cancellationToken);
    }

    /// <summary>A body whose length is never told, so the client sends it in chunks.</summary>
    private sealed class UnknownLength(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
