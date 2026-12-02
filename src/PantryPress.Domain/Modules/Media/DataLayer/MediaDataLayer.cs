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
}
