using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// The photo uses index (MED-004; PP6.7): which of the site's posts name which photos, and where. Every read goes through the
/// site filter. Rows are written only by a post's own save, restore, publish, and unpublish, under the post's lock, and saved
/// by <see cref="PostsUnitOfWork"/> with them.
/// </summary>
internal sealed class PostPhotoUseRepository(PantryPressDbContext db)
{
    /// <summary>
    /// Every row of <paramref name="post"/>'s, tracked, so one a write no longer wants is removed as it was read - its site
    /// and key exactly the row's own.
    /// </summary>
    public Task<List<PostPhotoUse>> ForPostAsync(PostId post, CancellationToken cancellationToken) =>
        db.Set<PostPhotoUse>().Where(u => u.PostId == post).ToListAsync(cancellationToken);

    /// <summary>
    /// Every row naming <paramref name="photo"/>, with what a photo's uses tell of its post (PP6.7): read through
    /// <c>IX_PostPhotoUses_Photo</c>, led by the site, and joined to its post by site and id. Locks nothing: a delete asks
    /// under the photo's own lock, which every save naming the photo anew also takes (<see cref="IMediaReferences"/>).
    /// </summary>
    public Task<List<PostPhotoUseFound>> NamingAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        (from use in db.Set<PostPhotoUse>().AsNoTracking()
         join post in db.Set<Post>().AsNoTracking()
             on new { use.SiteId, use.PostId } equals new { post.SiteId, PostId = post.Id }
         where use.MediaAssetId == photo
         select new PostPhotoUseFound(use.PostId, use.Place, post.Title, post.AuthorAccountId, post.DeletedAt, post.UpdatedAt))
        .ToListAsync(cancellationToken);

    /// <summary>Stages a use, saved when the attempt it was staged in commits; its site is stamped by the save.</summary>
    public void Add(PostId post, PostPhotoPlacement use) =>
        db.Add(new PostPhotoUse { PostId = post, MediaAssetId = new MediaAssetId(use.MediaId), Place = use.Place });

    /// <summary>Stages the removal of a row read by <see cref="ForPostAsync"/>, saved when the attempt it was staged in commits.</summary>
    public void Remove(PostPhotoUse use) => db.Remove(use);
}
