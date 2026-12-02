using System.Net;
using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Media;

// PP6.2: the staging gateway against the real store's emulator (Azurite, from the test AppHost, which declares the container
// as the AppHost does). The file lands under its site's folder and its own id, exactly as sent, never served as anything a
// browser would show; nothing ever replaces it; an upload that fails partway keeps nothing; and nobody can read the
// container without the account's key.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class AzureBlobMediaStagingTests(MigratedDatabase database) : IAsyncLifetime
{
    private BlobServiceClient _service = null!;

    public async Task InitializeAsync() =>
        _service = new BlobServiceClient(await database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_file_lands_under_its_sites_folder_and_its_own_id_exactly_as_sent()
    {
        var (site, id) = Ids();
        var file = MediaUploadFacadeTests.Photo(MediaType.Png, 9 * 1024 * 1024);

        await Staging().StageAsync(site, id, new MemoryStream(file), CancellationToken.None);

        var blob = Container().GetBlobClient($"{site.Value:D}/{id.Value:D}");
        Assert.Equal(file, (await blob.DownloadContentAsync()).Value.Content.ToArray());
        var properties = (await blob.GetPropertiesAsync()).Value;
        Assert.Equal("application/octet-stream", properties.ContentType);
        Assert.Equal("attachment", properties.ContentDisposition);
        Assert.Equal([$"{site.Value:D}/{id.Value:D}"], await NamesAsync(site));
    }

    // Each id is new, so this never happens; if it did, the first file stays exactly as it was.
    [Fact]
    public async Task Nothing_ever_replaces_a_staged_file()
    {
        var (site, id) = Ids();
        var first = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 1_000);
        await Staging().StageAsync(site, id, new MemoryStream(first), CancellationToken.None);

        // One write in a single request, and one in blocks committed together: neither replaces it.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Staging().StageAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Png, 2_000)), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Staging().StageAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Png, 9 * 1024 * 1024)), CancellationToken.None));

        var blob = Container().GetBlobClient(MediaAsset.OriginalBlobName(site, id));
        Assert.Equal(first, (await blob.DownloadContentAsync()).Value.Content.ToArray());
    }

    // An upload that goes past its limit partway - after whole blocks have gone up - commits nothing: there is no file, and
    // the exception the upload threw is the one that leaves, so the facade can answer it.
    [Theory]
    [InlineData(100_000)]
    [InlineData(10 * 1024 * 1024)]
    public async Task An_upload_that_fails_partway_keeps_nothing(int limit)
    {
        var (site, id) = Ids();
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, limit + 5_000);
        await using var upload = new MeteredUpload(file.AsMemory(0, 16), new MemoryStream(file, 16, file.Length - 16), limit);

        await Assert.ThrowsAsync<PhotoTooLargeException>(() => Staging().StageAsync(site, id, upload, CancellationToken.None));

        Assert.True(upload.Exceeded);
        Assert.False(await Container().GetBlobClient(MediaAsset.OriginalBlobName(site, id)).ExistsAsync());
        Assert.Empty(await NamesAsync(site));
    }

    // A body cut off partway - the caller gone after whole blocks went up - keeps nothing either, and its own failure leaves.
    [Fact]
    public async Task An_upload_cut_off_partway_keeps_nothing()
    {
        var (site, id) = Ids();

        await Assert.ThrowsAsync<IOException>(() =>
            Staging().StageAsync(
                site,
                id,
                new ScriptedBody(
                    MediaUploadFacadeTests.Photo(MediaType.Jpeg, 12 * 1024 * 1024),
                    beforeRead: (sent, _) => sent >= 9 * 1024 * 1024 ? throw new IOException("The caller went away.") : Task.CompletedTask),
                CancellationToken.None));

        Assert.Empty(await NamesAsync(site));
    }

    // A store that cannot be reached is the gateway's own failure, never the provider's exception.
    [Fact]
    public async Task A_store_that_cannot_be_reached_is_the_gateways_own_failure()
    {
        var (site, id) = Ids();
        var nowhere = new BlobServiceClient(
            new Uri("http://127.0.0.1:1/devstoreaccount1"),
            new BlobClientOptions { Retry = { MaxRetries = 0, NetworkTimeout = TimeSpan.FromSeconds(2) } });
        var staging = new AzureBlobMediaStaging(nowhere);

        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            staging.StageAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 300)), CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => staging.RemoveAsync(site, id, CancellationToken.None));
    }

    [Fact]
    public async Task Removing_takes_the_file_out_and_a_missing_one_is_no_failure()
    {
        var (site, id) = Ids();
        await Staging().StageAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.WebP, 500)), CancellationToken.None);

        await Staging().RemoveAsync(site, id, CancellationToken.None);
        await Staging().RemoveAsync(site, id, CancellationToken.None);

        Assert.Empty(await NamesAsync(site));
    }

    // Removing one site's file leaves the other's with the same photo id where it was.
    [Fact]
    public async Task The_same_id_on_two_sites_is_two_files_each_in_its_own_folder()
    {
        var (a, id) = Ids();
        var b = new SiteId(Guid.NewGuid());
        var onA = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 700);
        var onB = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 900);

        await Staging().StageAsync(a, id, new MemoryStream(onA), CancellationToken.None);
        await Staging().StageAsync(b, id, new MemoryStream(onB), CancellationToken.None);
        await Staging().RemoveAsync(b, id, CancellationToken.None);

        Assert.Equal(onA, (await Container().GetBlobClient(MediaAsset.OriginalBlobName(a, id)).DownloadContentAsync()).Value.Content.ToArray());
        Assert.Empty(await NamesAsync(b));
    }

    // Private: no public access level, and a request without the account's key is refused rather than answered.
    [Fact]
    public async Task Nobody_reads_staging_without_the_accounts_key()
    {
        var (site, id) = Ids();
        await Staging().StageAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 300)), CancellationToken.None);

        var policy = (await Container().GetAccessPolicyAsync()).Value;
        Assert.Equal(PublicAccessType.None, policy.BlobPublicAccess);

        using var anonymous = new HttpClient();
        using var response = await anonymous.GetAsync(Container().GetBlobClient(MediaAsset.OriginalBlobName(site, id)).Uri);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.IsSuccessStatusCode);
    }

    private static (SiteId Site, MediaAssetId Id) Ids() => (new SiteId(Guid.NewGuid()), new MediaAssetId(Guid.NewGuid()));

    private AzureBlobMediaStaging Staging() => new(_service);

    private BlobContainerClient Container() => _service.GetBlobContainerClient(MediaStorage.StagingContainer);

    private async Task<List<string>> NamesAsync(SiteId site)
    {
        var names = new List<string>();
        await foreach (var item in Container().GetBlobsAsync(BlobTraits.None, BlobStates.None, $"{site.Value:D}/", CancellationToken.None))
        {
            names.Add(item.Name);
        }

        return names;
    }
}
