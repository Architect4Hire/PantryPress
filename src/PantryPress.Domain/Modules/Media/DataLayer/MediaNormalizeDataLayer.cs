using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what normalizing an accepted photo reads and writes (ARCH-002; MED-001, MED-002; PP6.4): the photo's row, through
/// its repository and the module's unit of work; its original; the photo reader; and its normalized copy.
/// <para>
/// Every file's site is the entered one, read here and never taken from a caller (tenancy.md rule 8): the Worker's delivery
/// entered the site its message was staged under, so an original is only ever read, and a copy only ever written or removed,
/// under that site's folder and the photo's own id. The store's own failure leaves as
/// <see cref="MediaStorageUnavailableException"/>, which the outbox retries; nothing here decides anything.
/// </para>
/// </summary>
internal sealed class MediaNormalizeDataLayer(
    MediaAssetRepository assets,
    MediaUnitOfWork unitOfWork,
    IMediaOriginals originals,
    IMediaNormalized normalized,
    IPhotoNormalizer reader,
    ISiteContext siteContext)
{
    /// <summary>The site's photo with that id, untracked, or null - for another site's id too, which the filter hides.</summary>
    public Task<MediaAsset?> FindAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        assets.FindAsync(asset, cancellationToken);

    /// <summary>The site's photo with that id, tracked and locked inside <see cref="RunAsync{T}"/>, or null.</summary>
    public Task<MediaAsset?> FindLockedAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        assets.FindLockedAsync(asset, cancellationToken);

    /// <inheritdoc cref="MediaUnitOfWork.RunAsync{T}"/>
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunAsync(attempt, cancellationToken);

    /// <summary>
    /// Reads <paramref name="asset"/>'s original on the entered site as <paramref name="type"/> into its normalized copy, or
    /// null when no original is kept.
    /// </summary>
    public async Task<PhotoNormalization?> NormalizeOriginalAsync(MediaAssetId asset, MediaType type, CancellationToken cancellationToken)
    {
        if (await originals.OpenAsync(siteContext.Required, asset, cancellationToken) is not { } original)
        {
            return null;
        }

        await using (original)
        {
            return await reader.NormalizeAsync(original, type, cancellationToken);
        }
    }

    /// <summary>
    /// The first <see cref="NormalizedHeader.ReadLength"/> bytes of <paramref name="asset"/>'s normalized copy on the entered
    /// site - or all of it, when shorter - or null when none is kept.
    /// </summary>
    public async Task<byte[]?> ReadNormalizedHeaderAsync(MediaAssetId asset, CancellationToken cancellationToken)
    {
        if (await normalized.OpenAsync(siteContext.Required, asset, cancellationToken) is not { } copy)
        {
            return null;
        }

        await using (copy)
        {
            var header = new byte[NormalizedHeader.ReadLength];
            var read = await copy.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
            return header[..read];
        }
    }

    /// <summary>
    /// Keeps <paramref name="content"/> as <paramref name="asset"/>'s normalized copy on the entered site, once: one already
    /// kept there - by a delivery at the same time, from the same original by the same reader - is left as it was.
    /// </summary>
    public Task KeepNormalizedAsync(MediaAssetId asset, byte[] content, CancellationToken cancellationToken) =>
        normalized.KeepAsync(siteContext.Required, asset, new MemoryStream(content, writable: false), cancellationToken);

    /// <summary>Removes <paramref name="asset"/>'s normalized copy on the entered site, if there is one.</summary>
    public Task RemoveNormalizedAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        normalized.RemoveAsync(siteContext.Required, asset, cancellationToken);
}
