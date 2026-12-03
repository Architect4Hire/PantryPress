using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Originals in Azure Blob Storage (PP6.3): the private <see cref="MediaStorage.OriginalsContainer"/> container, through the
/// host's blob service client - Azurite locally, the product's own storage account with a managed identity in Azure. Written
/// as staging writes: once, only where nothing is, and never as anything a browser would show. No Azure type leaves this
/// class (external.md).
/// </summary>
internal sealed class AzureBlobMediaOriginals(BlobServiceClient service) : IMediaOriginals
{
    public async Task<OriginalWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            await Blob(site, asset).UploadAsync(
                content,
                new BlobUploadOptions
                {
                    // Only where nothing is: an original is written once and never replaced (PP6.1).
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = "application/octet-stream",
                        ContentDisposition = "attachment",
                    },
                    TransferOptions = AzureBlobMediaStaging.Transfer,
                },
                cancellationToken);
            return OriginalWrite.Written;
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobAlreadyExists
            || failure.ErrorCode == BlobErrorCode.ConditionNotMet)
        {
            return OriginalWrite.AlreadyThere;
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
        service.GetBlobContainerClient(MediaStorage.OriginalsContainer).GetBlobClient(MediaAsset.OriginalBlobName(site, asset));
}
