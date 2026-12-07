using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <inheritdoc cref="IMediaReferences"/>
internal sealed class MediaReferencesFacade(MediaDataLayer data) : IMediaReferences
{
    public Task<IReadOnlySet<MediaAssetId>> FindUsableAsync(
        IReadOnlyCollection<MediaAssetId> photos,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photos);
        return data.ReadyIdsAsync(photos, cancellationToken);
    }

    public Task<IReadOnlySet<MediaAssetId>> LockUsableAsync(
        IReadOnlyCollection<MediaAssetId> photos,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photos);
        return data.LockReadyIdsAsync(photos, cancellationToken);
    }
}
