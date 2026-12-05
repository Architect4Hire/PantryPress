using Azure.Storage.Blobs;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Normalized copies in Azure Blob Storage (PP6.4): the private <see cref="MediaStorage.NormalizedContainer"/> container,
/// through the host's blob service client, written as originals are (<see cref="WriteOnceBlobContainer"/>). No Azure type
/// leaves this class (external.md).
/// </summary>
internal sealed class AzureBlobMediaNormalized(BlobServiceClient service) : IMediaNormalized
{
    private readonly WriteOnceBlobContainer _files = new(service, MediaStorage.NormalizedContainer);

    public Task<FileWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken) =>
        _files.KeepAsync(MediaAsset.OriginalBlobName(site, asset), content, WriteOnceBlobContainer.Private, cancellationToken);

    public Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
        _files.OpenAsync(MediaAsset.OriginalBlobName(site, asset), cancellationToken);

    public Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
        _files.RemoveAsync(MediaAsset.OriginalBlobName(site, asset), cancellationToken);
}
