using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// A post's revisions (PP5.4), through the site filter. Revisions are only ever added: the context refuses a change or
/// removal of one, and the table's trigger refuses it in the database. Every read a save decides by is made while the
/// post's lock is held, which every save of the same post takes first, so a number or a latest revision read here cannot
/// be overtaken before the save. Reads for history and comparison take no lock: history never changes.
/// </summary>
internal sealed class PostRevisionRepository(PantryPressDbContext db)
{
    /// <summary>
    /// The number and time of the revision with this id, if it was saved under <paramref name="post"/>. Keyed by the post
    /// as well as the id, like <see cref="FindContentAsync"/>: an id is only ever answered about the post it was asked
    /// about, so no id - even one a caller chose - reaches another post's revision.
    /// </summary>
    public async Task<(int Number, DateTimeOffset CreatedAt)?> FindLandedAsync(
        PostRevisionId id,
        PostId post,
        CancellationToken cancellationToken)
    {
        var found = await db.Set<PostRevision>()
            .Where(r => r.Id == id && r.PostId == post)
            .Select(r => new { r.Number, r.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : (found.Number, found.CreatedAt);
    }

    /// <summary>The post's highest revision number of either kind, or null for a post with none.</summary>
    public Task<int?> FindLatestNumberAsync(PostId post, CancellationToken cancellationToken) =>
        db.Set<PostRevision>().Where(r => r.PostId == post).MaxAsync(r => (int?)r.Number, cancellationToken);

    /// <summary>
    /// The post's latest revision of <paramref name="kind"/>, or null - numbered below <paramref name="below"/> when one is
    /// given, which is how a restore's retry finds the draft its first attempt went back to.
    /// </summary>
    public Task<PostRevisionHead?> FindLatestAsync(
        PostId post,
        PostRevisionKind kind,
        CancellationToken cancellationToken,
        int? below = null) =>
        db.Set<PostRevision>()
            .Where(r => r.PostId == post && r.Kind == kind && (below == null || r.Number < below))
            .OrderByDescending(r => r.Number)
            .Select(r => new PostRevisionHead(r.Id, r.Number, r.ContentHash, r.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The revision's stored snapshot, if that id is one of <paramref name="post"/>'s revisions. Keyed by the post as well
    /// as the id, so another post's revision - of this site or any other - is answered as no revision at all.
    /// </summary>
    public Task<PostRevisionContent?> FindContentAsync(PostRevisionId id, PostId post, CancellationToken cancellationToken) =>
        db.Set<PostRevision>()
            .Where(r => r.Id == id && r.PostId == post)
            .Select(r => new PostRevisionContent(r.Id, r.Number, r.SnapshotVersion, r.Snapshot, r.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// A page of the post's history, newest first, after the revision numbered <paramref name="before"/> if one is given.
    /// The snapshots themselves are never read here: a history list is numbers and times, and a post's body is large.
    /// </summary>
    public async Task<IReadOnlyList<PostRevisionListed>> ListAsync(
        PostId post,
        int take,
        int? before,
        CancellationToken cancellationToken) =>
        await db.Set<PostRevision>()
            .Where(r => r.PostId == post && (before == null || r.Number < before))
            .OrderByDescending(r => r.Number)
            .Take(take)
            .Select(r => new PostRevisionListed(r.Id, r.Number, r.Kind, r.CreatedAt))
            .ToListAsync(cancellationToken);

    public void Add(PostRevision revision) => db.Add(revision);
}
