using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// A post, the working copy (PP5.3, PP5.4). Every read goes through the site filter, so a post of another site is no post
/// here. The routes' own reads come with PP5.6.
/// </summary>
internal sealed class PostRepository(PantryPressDbContext db, ISiteContext siteContext)
{
    /// <summary>
    /// The post, tracked, with its row held under an update lock until the transaction ends, or null. Every writer of a
    /// post moves this row in the same transaction, so while the lock is held no edit can commit, and a snapshot taken
    /// after it is one whole post, never half of an edit. The raw query names the request's site as well as the id, so the
    /// lock is taken by a seek on the key, and the filter then applies over it as usual. An update lock alone is held to
    /// the transaction's end; no range lock is taken (no <c>HOLDLOCK</c>), because a miss would then lock the gap up to the
    /// next key - which can be another site's post - and stall that site's edits (PP4.4's audit).
    /// </summary>
    public async Task<Post?> FindLockedAsync(PostId id, CancellationToken cancellationToken)
    {
        var site = siteContext.Required.Value;
        var found = await db.Set<Post>()
            .FromSql($"SELECT * FROM [Posts] WITH (UPDLOCK, ROWLOCK) WHERE [SiteId] = {site} AND [Id] = {id.Value}")
            .ToListAsync(cancellationToken);
        return found.SingleOrDefault();
    }

    /// <summary>The post, untracked and unlocked, or null: enough to read its words or answer that it is not here.</summary>
    public Task<Post?> FindAsync(PostId id, CancellationToken cancellationToken) =>
        db.Set<Post>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
}
