using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Staging in Azure Blob Storage (PP6.2): the private <see cref="MediaStorage.StagingContainer"/> container, through the
/// host's blob service client - Azurite locally, the product's own storage account with a managed identity in Azure. No
/// Azure type leaves this class (external.md): the store's own failures leave as <see cref="MediaStorageUnavailableException"/>,
/// and what the upload's stream threw leaves as it was thrown.
/// </summary>
internal sealed class AzureBlobMediaStaging(BlobServiceClient service) : IMediaStaging
{
    /// <summary>The metadata key a staged file carries its upload's own mark under, to know it again (below).</summary>
    private const string UploadMark = "upload";

    /// <summary>
    /// Four-mebibyte blocks, two at a time: an upload holds a few blocks of a photo in memory however large it is, rather
    /// than the whole file the client's defaults would buffer before one request. Keeping an original writes the same way.
    /// </summary>
    internal static readonly StorageTransferOptions Transfer = new()
    {
        InitialTransferSize = 4 * 1024 * 1024,
        MaximumTransferSize = 4 * 1024 * 1024,
        MaximumConcurrency = 2,
    };

    public async Task StageAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var blob = Container().GetBlobClient(MediaAsset.OriginalBlobName(site, asset));

        // Each upload marks its file, so a retry of its own commit - which landed, and lost its answer - can tell that file
        // from anyone else's when the condition below refuses it.
        var mark = Guid.NewGuid().ToString("N");
        try
        {
            await blob.UploadAsync(
                content,
                new BlobUploadOptions
                {
                    // Only where nothing is: a write that would replace a file fails instead, so no upload can ever take the
                    // place of another's bytes (each id is new, so this is a backstop).
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },

                    // Never something a browser would show: a staged file is never served, and if anything ever did serve
                    // it, it would arrive as a download of unknown type, never as a page.
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = "application/octet-stream",
                        ContentDisposition = "attachment",
                    },
                    Metadata = new Dictionary<string, string> { [UploadMark] = mark },
                    TransferOptions = Transfer,
                },
                cancellationToken);
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobAlreadyExists
            || failure.ErrorCode == BlobErrorCode.ConditionNotMet)
        {
            if (!await IsOursAsync(blob, mark, cancellationToken))
            {
                throw new InvalidOperationException("A staged file is already kept under this photo's id.");
            }
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A try that outlived the client's network timeout: the store's slowness, not the caller going away.
            throw new MediaStorageUnavailableException();
        }
    }

    /// <summary>
    /// One streamed read of the whole file (PP6.3). With a version, the read is conditional on it, so a file written again
    /// since is <see cref="StagedFileState.Changed"/> rather than other bytes; the SDK's own resumed reads keep to the version
    /// the first one found.
    /// </summary>
    public async Task<StagedFileRead> OpenAsync(
        SiteId site,
        MediaAssetId asset,
        string? expectedVersion,
        CancellationToken cancellationToken)
    {
        var blob = Container().GetBlobClient(MediaAsset.OriginalBlobName(site, asset));
        try
        {
            var download = await blob.DownloadStreamingAsync(
                new BlobDownloadOptions
                {
                    Conditions = expectedVersion is null ? null : new BlobRequestConditions { IfMatch = new ETag(expectedVersion) },
                },
                cancellationToken);
            return StagedFileRead.Opened(new BlobReadStream(download.Value.Content), download.Value.Details.ETag.ToString());
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return StagedFileRead.Missing;
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.ConditionNotMet
            || failure.Status == (int)System.Net.HttpStatusCode.PreconditionFailed)
        {
            return StagedFileRead.Changed;
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaStorageUnavailableException();
        }
    }

    /// <summary>
    /// Removes the current file. Where the account keeps versions and soft-deleted blobs (Azure, not Azurite), the bytes stay
    /// recoverable to the operator until the store's own rules expire them; nothing reads them.
    /// </summary>
    public async Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        try
        {
            await Container()
                .GetBlobClient(MediaAsset.OriginalBlobName(site, asset))
                .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaStorageUnavailableException();
        }
    }

    private static async Task<bool> IsOursAsync(BlobClient blob, string mark, CancellationToken cancellationToken)
    {
        try
        {
            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            return properties.Value.Metadata.TryGetValue(UploadMark, out var kept) && kept == mark;
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaStorageUnavailableException();
        }
    }

    private BlobContainerClient Container() => service.GetBlobContainerClient(MediaStorage.StagingContainer);
}
