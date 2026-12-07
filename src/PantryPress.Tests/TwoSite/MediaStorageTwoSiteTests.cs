using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.TwoSite;

// PP6.8 (tenancy.md, "Two-site test"): a site's photo storage is its own. Neither site's photos count toward the other's - the
// sum is read through the site filter - so a full site never holds the other up; the storage route answers the route's site
// alone; a member of B asking about A's storage is told exactly what an unknown site tells; each site is held to its own
// allowance; the storage lock is one site's; and two sites near their limits upload at once and both are kept. Over
// ApiService, into the test AppHost's real blob store, with a few kilobytes allowed each site; and through the facades for
// the sum, the allowance, and the lock. A sum names no rows, so its isolation is shown by numbers no other site's rows
// could make, in place of AssertReadPathIsolatedAsync's keys.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaStorageTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private const long Limit = 10_000;

    private readonly InMemoryMediaStaging _staging = new();
    private TwoSiteHarness _harness = null!;
    private BlobContainerClient _blobStaging = null!;

    public async Task InitializeAsync()
    {
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["Media:Quota:SiteBytes"] = Limit.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            domainServices: MediaStorageQuotaTests.Quota(_staging, Limit));
        var blobs = await database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string.");
        _blobStaging = new BlobServiceClient(blobs).GetBlobContainerClient(MediaStorage.StagingContainer);
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // The sum reads A's photos alone, and B's alone, every status on both - each total one no other mix of the rows makes -
    // and an empty site beside one with photos reads nothing.
    [Fact]
    public async Task Neither_sites_photos_count_toward_the_others()
    {
        var world = await _harness.SeedAsync("mst-sum");
        await MediaStorageQuotaTests.PlantAsync(
            _harness, world.A.Id, (MediaStatus.Staged, 1_000), (MediaStatus.Accepted, 200), (MediaStatus.Ready, 30), (MediaStatus.Rejected, 4_000));
        await MediaStorageQuotaTests.PlantAsync(
            _harness, world.B.Id, (MediaStatus.Staged, 1), (MediaStatus.Accepted, 2), (MediaStatus.Ready, 4), (MediaStatus.Rejected, 8));

        Assert.Equal(new MediaStorageUsage(1_230, Limit), await MediaStorageQuotaTests.UsageAsync(_harness, world.A.Id));
        Assert.Equal(new MediaStorageUsage(7, Limit), await MediaStorageQuotaTests.UsageAsync(_harness, world.B.Id));

        var beside = await _harness.SeedAsync("mst-empty");
        await MediaStorageQuotaTests.PlantAsync(_harness, beside.B.Id, (MediaStatus.Ready, 900));
        Assert.Equal(new MediaStorageUsage(0, Limit), await MediaStorageQuotaTests.UsageAsync(_harness, beside.A.Id));
    }

    // The allowance is asked for the entered site (PP14.10 answers it per site): A held to its own, B to its own, by the
    // first look, the save's count, and the storage read alike.
    [Fact]
    public async Task Each_site_is_held_to_its_own_allowance()
    {
        var allowances = new Dictionary<SiteId, long>();
        var staging = new InMemoryMediaStaging();
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            domainServices: services =>
            {
                MediaStorageQuotaTests.Quota(staging, Limit)(services);
                services.Replace(ServiceDescriptor.Scoped<IMediaStorageAllowance>(provider =>
                    new PerSiteAllowance(provider.GetRequiredService<ISiteContext>(), allowances)));
            });
        var world = await harness.SeedAsync("mst-allowance");
        (allowances[world.A.Id], allowances[world.B.Id]) = (1_000, 10_000);

        // Declared: refused on A by the first look, taken on B.
        var declaredOnA = await MediaStorageQuotaTests.UploadAsync(harness, world.A.Id, world.A.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(2_000)), 2_000);
        var declaredOnB = await MediaStorageQuotaTests.UploadAsync(harness, world.B.Id, world.B.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(2_000)), 2_000);
        Assert.Same(MediaErrors.StorageFull, declaredOnA.Error);
        Assert.True(declaredOnB.IsSuccess, declaredOnB.Error?.Code);

        // Not declared: refused on A by the save's count, taken on B.
        var undeclaredOnA = await MediaStorageQuotaTests.UploadAsync(harness, world.A.Id, world.A.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(2_000)));
        var undeclaredOnB = await MediaStorageQuotaTests.UploadAsync(harness, world.B.Id, world.B.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(2_000)));
        Assert.Same(MediaErrors.StorageFull, undeclaredOnA.Error);
        Assert.True(undeclaredOnB.IsSuccess, undeclaredOnB.Error?.Code);

        Assert.Equal(new MediaStorageUsage(0, 1_000), await MediaStorageQuotaTests.UsageAsync(harness, world.A.Id));
        Assert.Equal(new MediaStorageUsage(4_000, 10_000), await MediaStorageQuotaTests.UsageAsync(harness, world.B.Id));
    }

    // The storage lock is the site's own: with A's held elsewhere, B's upload is saved at once, and A's is refused as a bug
    // when the lock is not granted within its five seconds - never saved without it - with its file taken back out.
    [Fact]
    public async Task The_storage_lock_is_one_sites_and_is_never_done_without()
    {
        var world = await _harness.SeedAsync("mst-lock");
        await using var holderScope = _harness.Scope();
        var holder = holderScope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database;
        await using var transaction = await holder.BeginTransactionAsync();
        var resource = $"media-storage:{world.A.Id.Value:D}";
        await holder.ExecuteSqlAsync(
            $"EXEC sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction'");

        var onA = MediaStorageQuotaTests.UploadAsync(_harness, world.A.Id, world.A.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(500)), 500);
        var onB = await MediaStorageQuotaTests.UploadAsync(_harness, world.B.Id, world.B.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(500)), 500)
            .WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(onB.IsSuccess, onB.Error?.Code);
        Assert.False(onA.IsCompleted, "A's upload did not wait for A's storage lock.");

        var error = await Assert.ThrowsAsync<SqlException>(() => onA);
        Assert.Equal(51034, error.Number);
        await transaction.RollbackAsync();
        Assert.DoesNotContain(_staging.Files.Keys, k => k.StartsWith($"{world.A.Id.Value:D}/", StringComparison.Ordinal));
        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().CountAsync());
    }

    // Two sites, each a photo short of full, upload that photo at once, several times over: each counts only its own, under
    // its own lock, so every one is kept.
    [Fact]
    public async Task Two_sites_near_their_limits_upload_at_once_and_both_are_kept()
    {
        var world = await _harness.SeedAsync("mst-together");
        await MediaStorageQuotaTests.PlantAsync(_harness, world.A.Id, (MediaStatus.Ready, Limit - 3_000));
        await MediaStorageQuotaTests.PlantAsync(_harness, world.B.Id, (MediaStatus.Ready, Limit - 3_000));

        var results = await Task.WhenAll(Enumerable.Range(0, 3).SelectMany(_ => new[]
        {
            MediaStorageQuotaTests.UploadAsync(_harness, world.A.Id, world.A.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(1_000))),
            MediaStorageQuotaTests.UploadAsync(_harness, world.B.Id, world.B.Owner, new MemoryStream(MediaStorageQuotaTests.Photo(1_000))),
        }));

        Assert.All(results, r => Assert.True(r.IsSuccess, r.Error?.Code));
        Assert.Equal(new MediaStorageUsage(Limit, Limit), await MediaStorageQuotaTests.UsageAsync(_harness, world.A.Id));
        Assert.Equal(new MediaStorageUsage(Limit, Limit), await MediaStorageQuotaTests.UsageAsync(_harness, world.B.Id));
    }

    // A full: A's upload is refused with nothing kept, and B's - by a member of both - is taken, each read back through its
    // own site's route.
    [Fact]
    public async Task A_full_site_never_holds_up_another()
    {
        var world = await _harness.SeedAsync("mst-full");
        await MediaStorageQuotaTests.PlantAsync(_harness, world.A.Id, (MediaStatus.Ready, Limit));
        using var shared = _harness.ClientFor(world.Shared);

        using (var refused = await UploadAsync(shared, world.A.Slug, 600))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(MediaErrors.StorageFull.Code, await refused.CodeAsync());
        }

        using (var taken = await UploadAsync(shared, world.B.Slug, 600))
        {
            Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
        }

        Assert.Equal((Limit, Limit), await StorageAsync(shared, world.A.Slug));
        Assert.Equal((600L, Limit), await StorageAsync(shared, world.B.Slug));
    }

    // An upload that said no size is held to its own site's room at its save, never the other's.
    [Fact]
    public async Task An_upload_that_said_no_size_is_held_to_its_own_sites_room()
    {
        var world = await _harness.SeedAsync("mst-chunked");
        await MediaStorageQuotaTests.PlantAsync(_harness, world.A.Id, (MediaStatus.Ready, Limit - 500));
        using var shared = _harness.ClientFor(world.Shared);

        using (var refused = await UploadAsync(shared, world.A.Slug, 600, chunked: true))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(MediaErrors.StorageFull.Code, await refused.CodeAsync());
        }

        using (var taken = await UploadAsync(shared, world.B.Slug, 600, chunked: true))
        {
            Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
        }

        Assert.Equal((Limit - 500, Limit), await StorageAsync(shared, world.A.Slug));

        // Refused at its save, after the file was whole in the real store: taken back out of A's folder.
        Assert.Empty(await StagedNamesAsync(world.A.Id));
    }

    // The storage read is the library's own kind of read and draws on the same allowance (PP6.6's media-read).
    [Fact]
    public async Task The_storage_read_draws_on_the_librarys_read_allowance()
    {
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            apiSettings: new Dictionary<string, string?> { ["RateLimits:PhotoReadsPerAccountPerMinute"] = "1" });
        var world = await harness.SeedAsync("mst-reads");
        using var owner = harness.ClientFor(world.A.Owner);

        using (var list = await owner.GetAsync($"/api/v1/sites/{world.A.Slug}/media"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        }

        using var storage = await owner.GetAsync($"/api/v1/sites/{world.A.Slug}/media/storage");
        Assert.Equal(HttpStatusCode.TooManyRequests, storage.StatusCode);
        Assert.NotNull(storage.Headers.RetryAfter);
        Assert.Equal("too-many-requests", await storage.CodeAsync());
    }

    // Outsiders - B's Owner, a stranger, a suspended member - asking about A's storage are told what no site tells.
    [Fact]
    public async Task Nobody_outside_a_site_reads_its_storage_and_is_told_only_what_no_site_tells()
    {
        var world = await _harness.SeedAsync("mst-outsider");
        var missing = $"none-{Guid.NewGuid():N}"[..30];

        foreach (var account in new[] { world.B.Owner, world.Stranger, world.SuspendedOnA, world.A.Suspended })
        {
            using var client = _harness.ClientFor(account);
            using var onReal = await client.GetAsync($"/api/v1/sites/{world.A.Slug}/media/storage");
            using var onNone = await client.GetAsync($"/api/v1/sites/{missing}/media/storage");
            await TwoSiteChecks.AssertIndistinguishableAsync(onReal, onNone, HttpStatusCode.NotFound, SiteErrors.SiteNotFound.Code);
        }
    }

    private static async Task<(long Used, long Limit)> StorageAsync(HttpClient client, string slug)
    {
        using var response = await client.GetAsync($"/api/v1/sites/{slug}/media/storage");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["limitBytes", "usedBytes"], body.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        return (body.RootElement.GetProperty("usedBytes").GetInt64(), body.RootElement.GetProperty("limitBytes").GetInt64());
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string slug, int size, bool chunked = false)
    {
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, size);
        HttpContent content = chunked ? new StreamContent(new UnknownLength(file)) : new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return client.PostAsync($"/api/v1/sites/{slug}/media?fileName=IMG_0042.jpg", content);
    }

    private async Task<List<string>> StagedNamesAsync(SiteId site)
    {
        var names = new List<string>();
        await foreach (var item in _blobStaging.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"{site.Value:D}/", CancellationToken.None))
        {
            names.Add(item.Name);
        }

        return names;
    }

    /// <summary>An allowance per site, as PP14.10's will be: whatever the test set for the entered site.</summary>
    private sealed class PerSiteAllowance(ISiteContext siteContext, IReadOnlyDictionary<SiteId, long> allowances) : IMediaStorageAllowance
    {
        public ValueTask<long> SiteBytesAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(allowances[siteContext.Required]);
    }

    /// <summary>A body whose length is never told, so the client sends it in chunks.</summary>
    private sealed class UnknownLength(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
