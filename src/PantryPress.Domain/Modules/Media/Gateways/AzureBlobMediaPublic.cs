using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// What readers are sent, in Azure Blob Storage (PP6.5): the <see cref="MediaStorage.PublicContainer"/> container, through
/// the host's blob service client, written as the originals are (<see cref="WriteOnceBlobContainer"/>) but with the type and
/// the lifetime these files are read with. No Azure type leaves this class (external.md).
/// </summary>
internal sealed class AzureBlobMediaPublic(BlobServiceClient service) : IMediaPublic
{
    /// <summary>
    /// How long a file may be held, anywhere: a year, never checked again. A folder's name is settled by the bytes in it, so
    /// a file never changes under its name - a changed photo, a moved focal point, or a new specification is another folder.
    /// </summary>
    private const string Immutable = "public, max-age=31536000, immutable";

    private readonly WriteOnceBlobContainer _files = new(service, MediaStorage.PublicContainer);

    public Task<IReadOnlyCollection<string>> ListAsync(SiteId site, string folder, CancellationToken cancellationToken) =>
        _files.ListAsync(MediaDerivatives.Prefix(site, folder), cancellationToken);

    public Task<FileWrite> KeepAsync(
        SiteId site,
        string folder,
        DerivativeVariant variant,
        byte[] content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(content);
        return _files.KeepAsync(
            MediaDerivatives.BlobName(site, folder, variant.Name),
            new MemoryStream(content, writable: false),
            new BlobHttpHeaders { ContentType = MediaDerivatives.ContentType(variant.Format), CacheControl = Immutable },
            cancellationToken);
    }

    public async Task RemoveAllAsync(SiteId site, string folder, CancellationToken cancellationToken)
    {
        var prefix = MediaDerivatives.Prefix(site, folder);
        foreach (var name in await _files.ListAsync(prefix, cancellationToken))
        {
            await _files.RemoveAsync(prefix + name, cancellationToken);
        }
    }
}
