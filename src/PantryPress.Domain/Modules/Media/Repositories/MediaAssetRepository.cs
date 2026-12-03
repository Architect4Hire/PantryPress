using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Repositories;

/// <summary>A site's photos (PP6.1). Every read goes through the site filter, so a photo of another site is no photo here.</summary>
internal sealed class MediaAssetRepository(PantryPressDbContext db, ISiteContext siteContext)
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

    /// <summary>
    /// The site's photo with that id, untracked, or null (PP6.2): how an upload whose commit landed before its connection
    /// failed finds its own row on the retry, rather than adding it twice.
    /// </summary>
    public Task<MediaAsset?> FindAsync(MediaAssetId id, CancellationToken cancellationToken) =>
        db.Set<MediaAsset>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, cancellationToken);

    /// <summary>
    /// The site's photo with that id, tracked and locked for the rest of the transaction (<c>UPDLOCK, ROWLOCK</c>, never
    /// <c>HOLDLOCK</c>), so a change to it is saved by <see cref="MediaUnitOfWork"/> (PP6.3) from the row as it now stands:
    /// two deliveries deciding one photo take turns, and the second sees the first's decision rather than failing on the
    /// concurrency token, which stays the backstop. Keyed by the entered site as well as the filter.
    /// </summary>
    public async Task<MediaAsset?> FindLockedAsync(MediaAssetId id, CancellationToken cancellationToken)
    {
        var site = siteContext.Required.Value;
        var found = await db.Set<MediaAsset>()
            .FromSql($"SELECT * FROM [MediaAssets] WITH (UPDLOCK, ROWLOCK) WHERE [SiteId] = {site} AND [Id] = {id.Value}")
            .ToListAsync(cancellationToken);
        return found.SingleOrDefault();
    }

    /// <summary>Stages a new photo's row, saved by <see cref="MediaUnitOfWork"/>; its site is stamped by the save.</summary>
    public void StageAdded(MediaAsset asset) => db.Add(asset);
}
