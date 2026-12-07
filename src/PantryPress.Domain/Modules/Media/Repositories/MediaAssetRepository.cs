using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Business;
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

    /// <summary>
    /// The status of the site's photo with that id, or null when there is none, with its row locked for the rest of the
    /// caller's transaction (<c>UPDLOCK, ROWLOCK</c>, never <c>HOLDLOCK</c>) and nothing tracked (PP6.7): how a post's save
    /// holds a photo it names anew until it commits, so a delete - which takes the same lock - waits for the save and then
    /// finds the use it committed, or deletes first and the save finds no photo. Keyed by the entered site as well as the filter.
    /// </summary>
    public async Task<MediaStatus?> LockStatusAsync(MediaAssetId id, CancellationToken cancellationToken)
    {
        var site = siteContext.Required.Value;
        var found = await db.Set<MediaAsset>()
            .FromSql($"SELECT * FROM [MediaAssets] WITH (UPDLOCK, ROWLOCK) WHERE [SiteId] = {site} AND [Id] = {id.Value}")
            .AsNoTracking()
            .Select(m => (MediaStatus?)m.Status)
            .ToListAsync(cancellationToken);
        return found.SingleOrDefault();
    }

    /// <summary>Stages a new photo's row, saved by <see cref="MediaUnitOfWork"/>; its site is stamped by the save.</summary>
    public void StageAdded(MediaAsset asset) => db.Add(asset);

    /// <summary>
    /// Stages the removal of a photo's row read by <see cref="FindLockedAsync"/>, saved by <see cref="MediaUnitOfWork"/>
    /// (PP6.6): its version is the concurrency token, so a row changed since is never removed unseen.
    /// </summary>
    public void StageRemoved(MediaAsset asset) => db.Remove(asset);

    /// <summary>
    /// Up to <paramref name="take"/> of the site's photos (PP6.6), newest first by upload time and then id, after
    /// <paramref name="after"/> when given: only those of <paramref name="status"/> when given, and only those
    /// <paramref name="uploader"/> uploaded when given. Through the site filter, and keyed by nothing else a caller sent, so
    /// the index led by the site (<c>IX_MediaAssets_List</c>) is read backwards from the cursor.
    /// </summary>
    public Task<List<MediaAsset>> ListAsync(
        MediaStatus? status,
        AccountId? uploader,
        MediaListPosition? after,
        int take,
        CancellationToken cancellationToken)
    {
        // The keyset is compared in SQL, as the list is ordered there: the server orders ids its own way, not .NET's.
        var site = siteContext.Required.Value;
        var photos = after is { } position
            ? db.Set<MediaAsset>().FromSql($"""
                SELECT * FROM [MediaAssets]
                WHERE [SiteId] = {site}
                  AND ([CreatedAt] < {position.CreatedAt}
                    OR ([CreatedAt] = {position.CreatedAt} AND [Id] < {position.Photo.Value}))
                """)
            : db.Set<MediaAsset>();
        var query = photos.AsNoTracking();
        if (status is { } only)
        {
            query = query.Where(m => m.Status == only);
        }

        if (uploader is { } account)
        {
            query = query.Where(m => m.CreatedByAccountId == account);
        }

        return query
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }
}
