using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what the library reads and writes (ARCH-002; MED-003, MED-004; PP6.6): the photo's row, through its repository and
/// the module's unit of work. No file is touched here: a delete's files go after its save, through the outbox, in the Worker,
/// which is the one host holding every store (PP6.3).
/// </summary>
internal sealed class MediaLibraryDataLayer(MediaAssetRepository assets, MediaUnitOfWork unitOfWork)
{
    /// <inheritdoc cref="MediaAssetRepository.ListAsync"/>
    public Task<List<MediaAsset>> ListAsync(
        MediaListFilter filter,
        AccountId? uploader,
        MediaListPosition? after,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return assets.ListAsync(filter.Status, uploader, after, take, cancellationToken);
    }

    /// <inheritdoc cref="MediaAssetRepository.StoredBytesAsync"/>
    public Task<long> StoredBytesAsync(CancellationToken cancellationToken) => assets.StoredBytesAsync(cancellationToken);

    /// <summary>The site's photo with that id, untracked, or null - for another site's id too, which the filter hides.</summary>
    public Task<MediaAsset?> FindAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        assets.FindAsync(photo, cancellationToken);

    /// <summary>
    /// The site's photo with that id, tracked and locked inside <see cref="RunAsync{T}"/> for the change it saves, or null.
    /// </summary>
    public Task<MediaAsset?> FindLockedAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        assets.FindLockedAsync(photo, cancellationToken);

    /// <inheritdoc cref="MediaAssetRepository.StageRemoved"/>
    public void StageRemoved(MediaAsset photo) => assets.StageRemoved(photo);

    /// <inheritdoc cref="MediaUnitOfWork.RunAsync{T}"/>
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunAsync(attempt, cancellationToken);
}
