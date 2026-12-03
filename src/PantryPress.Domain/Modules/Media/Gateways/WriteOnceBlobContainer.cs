using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// A private container whose files are written once and never replaced, each named from its site and its photo alone
/// (<see cref="MediaAsset.OriginalBlobName"/>): the originals (PP6.3) and their normalized copies (PP6.4). Written as staging
/// writes - only where nothing is, and never as anything a browser would show. The store's own failure, after the SDK's
/// retries, leaves as <see cref="MediaStorageUnavailableException"/>; no Azure type leaves this class (external.md).
/// </summary>
internal sealed class WriteOnceBlobContainer(BlobServiceClient service, string container)
{
    /// <summary>
    /// Writes <paramref name="content"/>, read once to its end, as <paramref name="asset"/>'s file on <paramref name="site"/>,
    /// only where nothing is. Nothing is kept when reading <paramref name="content"/> throws, and that exception leaves as it was.
    /// </summary>
    public async Task<FileWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            await Blob(site, asset).UploadAsync(
                content,
                new BlobUploadOptions
                {
                    // Only where nothing is: a file here is written once and never replaced (PP6.1).
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = "application/octet-stream",
                        ContentDisposition = "attachment",
                    },
                    TransferOptions = AzureBlobMediaStaging.Transfer,
                },
                cancellationToken);
            return FileWrite.Written;
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobAlreadyExists
            || failure.ErrorCode == BlobErrorCode.ConditionNotMet)
        {
            return FileWrite.AlreadyThere;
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

    /// <summary>Opens <paramref name="asset"/>'s file on <paramref name="site"/> from its start, or null when there is none.</summary>
    public async Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        try
        {
            return new BlobReadStream((await Blob(site, asset).DownloadStreamingAsync(cancellationToken: cancellationToken)).Value.Content);
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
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

    /// <summary>Removes <paramref name="asset"/>'s file on <paramref name="site"/>, if there is one.</summary>
    public async Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        try
        {
            await Blob(site, asset).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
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

    private BlobClient Blob(SiteId site, MediaAssetId asset) =>
        service.GetBlobContainerClient(container).GetBlobClient(MediaAsset.OriginalBlobName(site, asset));
}
