using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>Composes the photo repository for the module's facades (ARCH-002; PP6.1a).</summary>
internal sealed class MediaDataLayer(MediaAssetRepository assets)
{
    /// <inheritdoc cref="MediaAssetRepository.ReadyIdsAsync"/>
    public Task<IReadOnlySet<MediaAssetId>> ReadyIdsAsync(
        IReadOnlyCollection<MediaAssetId> ids,
        CancellationToken cancellationToken) =>
        assets.ReadyIdsAsync(ids, cancellationToken);

    /// <summary>
    /// <see cref="ReadyIdsAsync"/>, with every one of <paramref name="ids"/> that is a photo of the site locked until the
    /// caller's transaction ends (PP6.7), one at a time in one fixed order - the ids' own - so two callers locking photos in
    /// common never wait on each other in a circle.
    /// </summary>
    public async Task<IReadOnlySet<MediaAssetId>> LockReadyIdsAsync(
        IReadOnlyCollection<MediaAssetId> ids,
        CancellationToken cancellationToken)
    {
        var ready = new HashSet<MediaAssetId>();
        foreach (var id in ids.Distinct().OrderBy(id => id.Value))
        {
            if (await assets.LockStatusAsync(id, cancellationToken) == MediaStatus.Ready)
            {
                ready.Add(id);
            }
        }

        return ready;
    }
}
