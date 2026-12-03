using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Where a photo's normalized copy is kept (MED-001, MED-002; PP6.4): a private store, never served, holding the original read
/// once into a JPEG - or a PNG when the photo has transparency - turned upright, in sRGB, and with no metadata at all, under
/// <see cref="MediaAsset.OriginalBlobName"/> - the site's id and the photo's own, nothing else - written once and never
/// replaced. What readers are sent is made from it (PP6.5). The site is always the entered one, which only the Media data
/// layers pass.
/// </summary>
internal interface IMediaNormalized
{
    /// <summary>
    /// Writes <paramref name="content"/> as <paramref name="asset"/>'s normalized copy on <paramref name="site"/>, only where
    /// nothing is: <see cref="FileWrite.AlreadyThere"/> when one is already kept, which is left exactly as it was. The store's
    /// own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<FileWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// Opens <paramref name="asset"/>'s normalized copy on <paramref name="site"/> from its start, or null when there is none.
    /// The caller disposes it. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);

    /// <summary>
    /// Removes <paramref name="asset"/>'s normalized copy on <paramref name="site"/>, if there is one. The store's own failure
    /// is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);
}
