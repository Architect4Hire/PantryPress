using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Repositories;

/// <summary>A site's photos (PP6.1). Every read goes through the site filter, so a photo of another site is no photo here.</summary>
internal sealed class MediaAssetRepository(PantryPressDbContext db)
{
    /// <summary>
    /// Which of <paramref name="ids"/> are this site's photos that are <see cref="MediaStatus.Ready"/> (PP6.1a). The ids are
    /// always one parameter, so the query is one text with one plan however many there are: a post may name thousands
    /// (POST-002's galleries), more than a command may have parameters.
    /// </summary>
    public async Task<IReadOnlySet<MediaAssetId>> ReadyIdsAsync(
        IReadOnlyCollection<MediaAssetId> ids,
        CancellationToken cancellationToken) =>
        (await db.Set<MediaAsset>()
            .AsNoTracking()
            .Where(m => EF.Parameter(ids).Contains(m.Id) && m.Status == MediaStatus.Ready)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken))
        .ToHashSet();
}
