using Azure.Storage.Blobs;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Originals in Azure Blob Storage (PP6.3): the private <see cref="MediaStorage.OriginalsContainer"/> container, through the
/// host's blob service client - Azurite locally, the product's own storage account with a managed identity in Azure. Written
/// as staging writes: once, only where nothing is, and never as anything a browser would show (<see cref="WriteOnceBlobContainer"/>).
/// No Azure type leaves this class (external.md).
/// </summary>
internal sealed class AzureBlobMediaOriginals(BlobServiceClient service) : IMediaOriginals
{
    private readonly WriteOnceBlobContainer _files = new(service, MediaStorage.OriginalsContainer);

    public Task<FileWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken) =>
        _files.KeepAsync(MediaAsset.OriginalBlobName(site, asset), content, WriteOnceBlobContainer.Private, cancellationToken);

    public Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
        _files.OpenAsync(MediaAsset.OriginalBlobName(site, asset), cancellationToken);

    public Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
        _files.RemoveAsync(MediaAsset.OriginalBlobName(site, asset), cancellationToken);
}
