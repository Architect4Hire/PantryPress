using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes the photo row and the store of files readers are sent for the sweep (ARCH-002; PP6.7). Every folder it names is
/// the entered site's, read from the site context and never passed down, so a delivery under one site lists and removes
/// nothing of another's. The store is never reached inside a transaction: the only commit, staging the sweep's next look or a
/// making, holds none of it.
/// </summary>
internal sealed class MediaSweepDataLayer(
    MediaAssetRepository assets,
    MediaUnitOfWork unitOfWork,
    IMediaPublic files,
    ISiteContext siteContext)
{
    /// <inheritdoc cref="MediaAssetRepository.FindAsync"/>
    public Task<MediaAsset?> FindAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        assets.FindAsync(asset, cancellationToken);

    /// <inheritdoc cref="MediaUnitOfWork.RunAsync(Func{CancellationToken, Task}, CancellationToken)"/>
    public Task RunAsync(Func<CancellationToken, Task> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunAsync(attempt, cancellationToken);

    /// <summary>
    /// Every folder the entered site's photo <paramref name="asset"/>, of the bytes hashed <paramref name="contentHash"/>, can
    /// have files in: today's specification's, then each earlier one's.
    /// </summary>
    public IReadOnlyList<(string Folder, bool Current)> FoldersFor(MediaAssetId asset, ReadOnlySpan<byte> contentHash)
    {
        var site = siteContext.Required;
        return
        [
            (MediaDerivatives.Folder(site, asset, contentHash), true),
            .. MediaDerivatives.EarlierFolders(site, asset, contentHash).Select(folder => (folder, false)),
        ];
    }

    /// <inheritdoc cref="IMediaPublic.ListKeptAsync"/>
    public Task<IReadOnlyList<KeptFile>> ListKeptAsync(string folder, DateTimeOffset now, CancellationToken cancellationToken) =>
        files.ListKeptAsync(siteContext.Required, folder, now, cancellationToken);

    /// <inheritdoc cref="IMediaPublic.RemoveAsync"/>
    public Task RemoveAsync(string folder, string variant, CancellationToken cancellationToken) =>
        files.RemoveAsync(siteContext.Required, folder, variant, cancellationToken);
}
