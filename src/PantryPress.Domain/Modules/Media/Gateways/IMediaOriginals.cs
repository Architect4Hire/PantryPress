using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Where a photo's original is kept once the scan has passed it (MED-001, MED-002; PP6.3): a private store, never served, the
/// bytes exactly as uploaded under <see cref="MediaAsset.OriginalBlobName"/> - the site's id and the photo's own, nothing else
/// - written once and never replaced. The site is always the entered one, which only the Media data layers pass.
/// </summary>
internal interface IMediaOriginals
{
    /// <summary>
    /// Writes <paramref name="content"/>, read once to its end, as <paramref name="asset"/>'s original on <paramref name="site"/>,
    /// only where nothing is: <see cref="OriginalWrite.AlreadyThere"/> when a file is already kept under that name, which is left
    /// exactly as it was. Nothing is kept when reading <paramref name="content"/> throws, and the exception it threw is the one
    /// that leaves. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<OriginalWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// Opens <paramref name="asset"/>'s original on <paramref name="site"/> for reading from its start, or null when there is
    /// none. The caller disposes it. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);

    /// <summary>
    /// Removes <paramref name="asset"/>'s original on <paramref name="site"/>, if there is one. In Azure the account keeps
    /// versions and soft-deleted blobs for a while (storage.tf), recoverable to the operator alone; nothing in PantryPress reads
    /// them. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);
}

/// <summary>What keeping an original came to (PP6.3).</summary>
internal enum OriginalWrite
{
    /// <summary>Written now, from the content given.</summary>
    Written,

    /// <summary>A file was already kept under the name, and was left as it was; the content given was not kept.</summary>
    AlreadyThere,
}
