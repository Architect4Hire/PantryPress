using Aspire.Hosting.Testing;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Media;

// PP6.3: the scan's gateways against the real store's emulator (Azurite, from the test AppHost, which declares both
// containers as the AppHost does). Defender's result is read from the staged file's index tags, written here as Defender
// writes them (recorded from its documentation: the tag's name and its four values), for that site's file alone; a staged
// file is read only at the version a result was about; an original is written once, never replaced, and never as anything a
// browser would show; and the development stand-in finds the test virus in a file it reads. No live Defender call is made.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class AzureBlobMediaScanTests(MigratedDatabase database) : IAsyncLifetime
{
    private BlobServiceClient _service = null!;

    public async Task InitializeAsync() =>
        _service = new BlobServiceClient(await database.App.GetConnectionStringAsync("blobs", CancellationToken.None)
            ?? throw new InvalidOperationException("The test AppHost has no blobs connection string."));

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task With_no_result_yet_the_scan_is_pending_and_with_no_file_it_is_missing()
    {
        var (site, id) = await StagedAsync();

        Assert.Equal(MediaScanVerdict.Pending, await Defender().ReadAsync(site, id, CancellationToken.None));
        Assert.Equal(MediaScanVerdict.FileMissing, await Defender().ReadAsync(site, new MediaAssetId(Guid.NewGuid()), CancellationToken.None));
    }

    // Defender's four results, as it writes them. Only its exact words are clean; the refusals are read loosely, and anything
    // else is no clean result.
    [Theory]
    [InlineData("No threats found", "Clean", null)]
    [InlineData("no threats found", "NotChecked", "unknown-result")]
    [InlineData(" No threats found", "NotChecked", "unknown-result")]
    [InlineData("Malicious", "Malicious", null)]
    [InlineData("Error", "NotChecked", "scan-error")]
    [InlineData("Not scanned", "NotChecked", "not-scanned")]
    [InlineData("Not Scanned", "NotChecked", "not-scanned")]
    [InlineData("SAM259201: Scan failed - internal error", "NotChecked", "unknown-result")]
    [InlineData("No threats", "NotChecked", "unknown-result")]
    [InlineData("Clean", "NotChecked", "unknown-result")]
    public async Task Defenders_result_tag_is_read_in_the_modules_words(string result, string expected, string? detail)
    {
        var kind = Enum.Parse<MediaScanVerdictKind>(expected);
        var (site, id) = await StagedAsync();
        var blob = StagedBlob(site, id);
        await blob.SetTagsAsync(new Dictionary<string, string>
        {
            [DefenderMediaScanVerdicts.ResultTag] = result,
            ["Malware Scanning scan time UTC"] = "2026-12-02 10:00:05Z",
        });

        var verdict = await Defender().ReadAsync(site, id, CancellationToken.None);

        Assert.Equal((kind, detail), (verdict.Kind, verdict.Detail));

        // A clean result names the version of the file it is about: the file as it stands.
        Assert.Equal(
            kind == MediaScanVerdictKind.Clean ? (await blob.GetPropertiesAsync()).Value.ETag.ToString() : null,
            verdict.FileVersion);
    }

    // A tag of another name says nothing about the scan.
    [Fact]
    public async Task Only_defenders_own_tag_is_read_as_a_result()
    {
        var (site, id) = await StagedAsync();
        await StagedBlob(site, id).SetTagsAsync(new Dictionary<string, string> { ["scan result"] = "No threats found" });

        Assert.Equal(MediaScanVerdict.Pending, await Defender().ReadAsync(site, id, CancellationToken.None));
    }

    // The same photo id on two sites: each site's result is read from its own file, never the other's.
    [Fact]
    public async Task A_result_is_read_for_the_entered_sites_file_alone()
    {
        var (a, id) = await StagedAsync();
        var b = new SiteId(Guid.NewGuid());
        await Staging().StageAsync(b, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Jpeg, 2_000)), CancellationToken.None);
        await StagedBlob(a, id).SetTagsAsync(new Dictionary<string, string> { [DefenderMediaScanVerdicts.ResultTag] = "Malicious" });
        await StagedBlob(b, id).SetTagsAsync(new Dictionary<string, string> { [DefenderMediaScanVerdicts.ResultTag] = "No threats found" });

        Assert.Equal(MediaScanVerdictKind.Malicious, (await Defender().ReadAsync(a, id, CancellationToken.None)).Kind);
        Assert.Equal(MediaScanVerdictKind.Clean, (await Defender().ReadAsync(b, id, CancellationToken.None)).Kind);
        Assert.Equal(MediaScanVerdict.FileMissing, await Defender().ReadAsync(new SiteId(Guid.NewGuid()), id, CancellationToken.None));
    }

    // A staged file is read at the version a result was about, or not at all.
    [Fact]
    public async Task A_staged_file_is_read_only_at_the_version_asked_for()
    {
        var file = MediaUploadFacadeTests.Photo(MediaType.Png, 5 * 1024 * 1024);
        var (site, id) = await StagedAsync(file);
        var version = (await StagedBlob(site, id).GetPropertiesAsync()).Value.ETag.ToString();

        var read = await Staging().OpenAsync(site, id, version, CancellationToken.None);
        Assert.Equal((StagedFileState.Opened, version), (read.State, read.Version));
        await using (read.Content!)
        {
            Assert.Equal(file, await ReadAllAsync(read.Content!));
        }

        var any = await Staging().OpenAsync(site, id, expectedVersion: null, CancellationToken.None);
        await using (any.Content!)
        {
            Assert.Equal((StagedFileState.Opened, version), (any.State, any.Version));
        }

        Assert.Equal(StagedFileState.Changed, (await Staging().OpenAsync(site, id, "\"0x8DD0000000000000\"", CancellationToken.None)).State);
        Assert.Equal(StagedFileState.Missing, (await Staging().OpenAsync(site, new MediaAssetId(Guid.NewGuid()), null, CancellationToken.None)).State);

        // Asked for at a version and gone: the store may say either, and the gate treats both alike - the next look finds
        // the file missing and refuses the photo.
        Assert.Contains(
            (await Staging().OpenAsync(site, new MediaAssetId(Guid.NewGuid()), version, CancellationToken.None)).State,
            new[] { StagedFileState.Missing, StagedFileState.Changed });
    }

    [Fact]
    public async Task An_original_is_kept_once_under_its_sites_folder_and_never_as_a_page()
    {
        var site = new SiteId(Guid.NewGuid());
        var id = new MediaAssetId(Guid.NewGuid());
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 9 * 1024 * 1024);

        Assert.Equal(OriginalWrite.Written, await Originals().KeepAsync(site, id, new MemoryStream(file), CancellationToken.None));
        Assert.Equal(
            OriginalWrite.AlreadyThere,
            await Originals().KeepAsync(site, id, new MemoryStream(MediaUploadFacadeTests.Photo(MediaType.Png, 1_000)), CancellationToken.None));

        var blob = _service.GetBlobContainerClient(MediaStorage.OriginalsContainer).GetBlobClient($"{site.Value:D}/{id.Value:D}");
        Assert.Equal(file, (await blob.DownloadContentAsync()).Value.Content.ToArray());
        var properties = (await blob.GetPropertiesAsync()).Value;
        Assert.Equal(("application/octet-stream", "attachment"), (properties.ContentType, properties.ContentDisposition));

        await using (var opened = await Originals().OpenAsync(site, id, CancellationToken.None))
        {
            Assert.Equal(file, await ReadAllAsync(opened!));
        }

        await Originals().RemoveAsync(site, id, CancellationToken.None);
        Assert.Null(await Originals().OpenAsync(site, id, CancellationToken.None));
        await Originals().RemoveAsync(site, id, CancellationToken.None);
    }

    // The same photo id on two sites: each site's original is its own, and removing one leaves the other.
    [Fact]
    public async Task Twin_originals_are_each_their_own_sites()
    {
        var (a, b, id) = (new SiteId(Guid.NewGuid()), new SiteId(Guid.NewGuid()), new MediaAssetId(Guid.NewGuid()));
        var aFile = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 3_000);
        var bFile = MediaUploadFacadeTests.Photo(MediaType.Png, 4_000);

        Assert.Equal(OriginalWrite.Written, await Originals().KeepAsync(a, id, new MemoryStream(aFile), CancellationToken.None));
        Assert.Equal(OriginalWrite.Written, await Originals().KeepAsync(b, id, new MemoryStream(bFile), CancellationToken.None));

        await Originals().RemoveAsync(a, id, CancellationToken.None);

        Assert.Null(await Originals().OpenAsync(a, id, CancellationToken.None));
        await using var kept = await Originals().OpenAsync(b, id, CancellationToken.None);
        Assert.Equal(bFile, await ReadAllAsync(kept!));
    }

    // The copy's stream goes past the limit: nothing is kept, and the exception it threw is the one that leaves.
    [Fact]
    public async Task An_original_whose_bytes_fail_partway_keeps_nothing()
    {
        var site = new SiteId(Guid.NewGuid());
        var id = new MediaAssetId(Guid.NewGuid());
        var file = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 9 * 1024 * 1024);
        await using var copy = new MeteredUpload(ReadOnlyMemory<byte>.Empty, new MemoryStream(file), 6 * 1024 * 1024);

        await Assert.ThrowsAsync<PhotoTooLargeException>(() => Originals().KeepAsync(site, id, copy, CancellationToken.None));

        Assert.Null(await Originals().OpenAsync(site, id, CancellationToken.None));
    }

    // add-media-feature's malicious file, through the real staging: the stand-in finds the test virus wherever it sits in a
    // photo, and passes the photo without it at the version it read.
    [Fact]
    public async Task The_development_scanner_finds_the_test_virus_in_a_staged_photo()
    {
        var clean = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 6 * 1024 * 1024);
        byte[] infected = [.. clean.AsSpan(0, 5 * 1024 * 1024), .. EicarTestFile.Signature(), .. clean.AsSpan(5 * 1024 * 1024)];
        var (site, good) = await StagedAsync(clean);
        var bad = new MediaAssetId(Guid.NewGuid());
        await Staging().StageAsync(site, bad, new MemoryStream(infected), CancellationToken.None);
        var scanner = new DevelopmentMediaScanVerdicts(Staging(), _service);

        Assert.Equal(MediaScanVerdict.Malicious, await scanner.ReadAsync(site, bad, CancellationToken.None));
        var verdict = await scanner.ReadAsync(site, good, CancellationToken.None);
        Assert.Equal(MediaScanVerdictKind.Clean, verdict.Kind);
        Assert.Equal((await StagedBlob(site, good).GetPropertiesAsync()).Value.ETag.ToString(), verdict.FileVersion);
        Assert.Equal(MediaScanVerdict.FileMissing, await scanner.ReadAsync(site, new MediaAssetId(Guid.NewGuid()), CancellationToken.None));
    }

    // A store that cannot be reached is the gateways' own failure, never the provider's exception - with the SDK's retries on
    // too, when what it throws is an aggregate of every try's failure.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_store_that_cannot_be_reached_is_the_gateways_own_failure_from_every_call(int retries)
    {
        var (site, id) = (new SiteId(Guid.NewGuid()), new MediaAssetId(Guid.NewGuid()));
        var nowhere = new BlobServiceClient(
            new Uri("http://127.0.0.1:1/devstoreaccount1"),
            new BlobClientOptions { Retry = { MaxRetries = retries, Delay = TimeSpan.FromMilliseconds(10), NetworkTimeout = TimeSpan.FromSeconds(2) } });
        var photo = MediaUploadFacadeTests.Photo(MediaType.Jpeg, 300);

        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => new DefenderMediaScanVerdicts(nowhere).ReadAsync(site, id, CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => new AzureBlobMediaStaging(nowhere).OpenAsync(site, id, "\"v\"", CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            new AzureBlobMediaStaging(nowhere).StageAsync(site, id, new MemoryStream(photo), CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() =>
            new AzureBlobMediaOriginals(nowhere).KeepAsync(site, id, new MemoryStream(photo), CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => new AzureBlobMediaOriginals(nowhere).OpenAsync(site, id, CancellationToken.None));
        await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => new AzureBlobMediaOriginals(nowhere).RemoveAsync(site, id, CancellationToken.None));
    }

    // A read that fails partway is the store's own failure too: the stream a gateway hands out never lets the provider's
    // exception through, while a cancellation the caller asked for leaves as it is.
    [Fact]
    public async Task A_read_that_fails_partway_is_the_stores_own_failure()
    {
        foreach (var failure in new Exception[]
        {
            new Azure.RequestFailedException("gone"),
            new IOException("cut off"),
            new AggregateException(new Azure.RequestFailedException("one"), new IOException("two")),
            new OperationCanceledException(),
        })
        {
            await using var stream = new BlobReadStream(new FailingStream(failure));
            await Assert.ThrowsAsync<MediaStorageUnavailableException>(() => stream.ReadAsync(new byte[16]).AsTask());
        }

        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await using var asked = new BlobReadStream(new FailingStream(new OperationCanceledException(cancel.Token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked.ReadAsync(new byte[16], cancel.Token).AsTask());

        // An aggregate holding anything but the store's failures is a bug, and leaves as it is.
        await using var bug = new BlobReadStream(new FailingStream(new AggregateException(new InvalidOperationException())));
        await Assert.ThrowsAsync<AggregateException>(() => bug.ReadAsync(new byte[16]).AsTask());
    }

    // The stand-in answers on the emulator's account alone: a Worker set to Development by mistake against a real account
    // refuses every scan rather than passing every file.
    [Fact]
    public async Task The_development_scanner_refuses_to_answer_against_a_real_account()
    {
        var (site, id) = await StagedAsync();
        var real = new BlobServiceClient(new Uri("https://stpantrypress.blob.core.windows.net"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new DevelopmentMediaScanVerdicts(Staging(), real).ReadAsync(site, id, CancellationToken.None));
        Assert.Equal(DevelopmentMediaScanVerdicts.EmulatorAccount, _service.AccountName);
    }

    private async Task<(SiteId Site, MediaAssetId Id)> StagedAsync(byte[]? file = null)
    {
        var site = new SiteId(Guid.NewGuid());
        var id = new MediaAssetId(Guid.NewGuid());
        await Staging().StageAsync(site, id, new MemoryStream(file ?? MediaUploadFacadeTests.Photo(MediaType.Jpeg, 3_000)), CancellationToken.None);
        return (site, id);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    private BlobClient StagedBlob(SiteId site, MediaAssetId id) =>
        _service.GetBlobContainerClient(MediaStorage.StagingContainer).GetBlobClient(MediaAsset.OriginalBlobName(site, id));

    private AzureBlobMediaStaging Staging() => new(_service);

    private AzureBlobMediaOriginals Originals() => new(_service);

    private DefenderMediaScanVerdicts Defender() => new(_service);

    /// <summary>A stream whose every read throws <paramref name="failure"/>.</summary>
    private sealed class FailingStream(Exception failure) : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(failure);
    }
}
