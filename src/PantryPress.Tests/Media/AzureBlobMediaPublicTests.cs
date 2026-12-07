using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Media;

// PP6.7: what the sweep asks of the real store of files readers are sent, against its emulator (Azurite, from the test
// AppHost). A listing gives each file of one folder with the store's own time for it, and never a sibling folder's or another
// site's; a removal takes one file, is no failure for a file already gone, and refuses a name that could reach outside its
// folder before the store is asked; and a store that cannot be reached is the gateway's own failure.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class AzureBlobMediaPublicTests(MigratedDatabase database) : IAsyncLifetime
{
    private BlobServiceClient _service = null!;

    public async Task InitializeAsync() =>
        _service = new BlobServiceClient(await database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Kept_files_are_listed_by_name_with_the_stores_time_and_nothing_beside_them()
    {
        var store = new AzureBlobMediaPublic(_service);
        var (a, b) = (new SiteId(Guid.NewGuid()), new SiteId(Guid.NewGuid()));
        var photo = new MediaAssetId(Guid.NewGuid());
        var hash = MediaAssetRows.Hash("listed tart");
        var folder = MediaDerivatives.Folder(a, photo, hash);
        var sibling = MediaDerivatives.Folder(a, new MediaAssetId(Guid.NewGuid()), hash);
        await KeepAsync(store, a, folder, "w320.jpg");
        await KeepAsync(store, a, folder, "pin-500-500.jpg");
        await KeepAsync(store, a, sibling, "w320.jpg");
        await KeepAsync(store, b, folder, "w640.jpg");

        var kept = await store.ListKeptAsync(a, folder, DateTimeOffset.MinValue, CancellationToken.None);

        Assert.Equal(["pin-500-500.jpg", "w320.jpg"], kept.Select(f => f.Name).Order(StringComparer.Ordinal));
        // The store's own time, never the stand-in a file with none is given (here the earliest time there is).
        Assert.All(kept, f => Assert.True(f.KeptAt.Year >= 2026, f.KeptAt.ToString("o")));
        Assert.Empty(await store.ListKeptAsync(a, MediaDerivatives.Folder(a, photo, MediaAssetRows.Hash("no tart")), DateTimeOffset.MinValue, CancellationToken.None));
    }

    [Fact]
    public async Task A_removal_takes_one_file_and_a_file_already_gone_is_no_failure()
    {
        var store = new AzureBlobMediaPublic(_service);
        var (a, b) = (new SiteId(Guid.NewGuid()), new SiteId(Guid.NewGuid()));
        var folder = MediaDerivatives.Folder(a, new MediaAssetId(Guid.NewGuid()), MediaAssetRows.Hash("removed tart"));
        await KeepAsync(store, a, folder, "w320.jpg");
        await KeepAsync(store, a, folder, "w640.jpg");
        await KeepAsync(store, b, folder, "w320.jpg");

        await store.RemoveAsync(a, folder, "w320.jpg", CancellationToken.None);
        await store.RemoveAsync(a, folder, "w320.jpg", CancellationToken.None);

        Assert.Equal(["w640.jpg"], (await store.ListKeptAsync(a, folder, DateTimeOffset.MinValue, CancellationToken.None)).Select(f => f.Name));
        Assert.Equal(["w320.jpg"], (await store.ListKeptAsync(b, folder, DateTimeOffset.MinValue, CancellationToken.None)).Select(f => f.Name));
    }

    // A name that could reach outside its folder is refused before the store is asked: the store here is nowhere at all.
    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../w320.jpg")]
    [InlineData("a/w320.jpg")]
    [InlineData("W320.jpg")]
    public async Task A_name_that_could_leave_its_folder_is_refused_before_the_store_is_asked(string name)
    {
        var store = new AzureBlobMediaPublic(Nowhere(0));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.RemoveAsync(new SiteId(Guid.NewGuid()), "folder", name, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.OpenAsync(new SiteId(Guid.NewGuid()), "folder", name, CancellationToken.None));
    }

    // PP6.9a: a kept file opens with its own bytes, from its own site's folder alone, and one not kept is none.
    [Fact]
    public async Task A_kept_file_opens_with_its_bytes_and_one_not_kept_is_none()
    {
        var store = new AzureBlobMediaPublic(_service);
        var (a, b) = (new SiteId(Guid.NewGuid()), new SiteId(Guid.NewGuid()));
        var folder = MediaDerivatives.Folder(a, new MediaAssetId(Guid.NewGuid()), MediaAssetRows.Hash("opened tart"));
        await KeepAsync(store, a, folder, "w640.jpg");

        await using (var opened = await store.OpenAsync(a, folder, "w640.jpg", CancellationToken.None))
        {
            Assert.NotNull(opened);
            using var read = new MemoryStream();
            await opened.CopyToAsync(read);
            Assert.Equal([1, 2, 3], read.ToArray());
        }

        Assert.Null(await store.OpenAsync(a, folder, "w320.jpg", CancellationToken.None));
        Assert.Null(await store.OpenAsync(b, folder, "w640.jpg", CancellationToken.None));
    }

    [Fact]
    public async Task A_store_that_cannot_be_reached_is_the_gateways_own_failure()
    {
        var store = new AzureBlobMediaPublic(Nowhere(1));
        var site = new SiteId(Guid.NewGuid());

        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            store.ListKeptAsync(site, "folder", DateTimeOffset.MinValue, CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            store.RemoveAsync(site, "folder", "w320.jpg", CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            store.OpenAsync(site, "folder", "w320.jpg", CancellationToken.None));
    }

    private static Task KeepAsync(AzureBlobMediaPublic store, SiteId site, string folder, string name) =>
        store.KeepAsync(site, folder, new DerivativeVariant(name, DerivativeFormat.Jpeg, 320, 240, null), [1, 2, 3], CancellationToken.None);

    private static BlobServiceClient Nowhere(int retries) => new(
        new Uri("http://127.0.0.1:1/devstoreaccount1"),
        new BlobClientOptions { Retry = { MaxRetries = retries, Delay = TimeSpan.FromMilliseconds(10), NetworkTimeout = TimeSpan.FromSeconds(2) } });
}
