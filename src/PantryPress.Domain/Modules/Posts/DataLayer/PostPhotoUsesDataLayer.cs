using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;

namespace PantryPress.Domain.Modules.Posts.DataLayer;

/// <summary>
/// Keeps the photo uses index in step with what a post names (MED-004; PP6.7), and reads it for Media's question. Each write
/// is staged inside the attempt of the facade that holds the post's lock - a save, a restore, a publish, an unpublish - and
/// commits with that attempt through <see cref="PostsUnitOfWork"/>, so the index never says other than what the committed
/// post names. A write reads the post's rows, keeps those still named, and stages only what changed.
/// </summary>
internal sealed class PostPhotoUsesDataLayer(PostPhotoUseRepository uses)
{
    /// <summary>Stages <paramref name="post"/>'s working-copy places as <paramref name="images"/> and <paramref name="body"/> name them.</summary>
    public Task StageWorkingCopyAsync(PostId post, PostImages images, BlockDocument body, CancellationToken cancellationToken) =>
        StageAsync(post, PostPhotoUsePlaces.WorkingCopy(images, body), PostPhotoUsePlaces.WorkingCopyPlaces, cancellationToken);

    /// <summary>Stages <paramref name="post"/>'s published places as the revision made live, <paramref name="snapshot"/>, names them.</summary>
    public Task StagePublishedAsync(PostId post, PublishedPostSnapshot snapshot, CancellationToken cancellationToken) =>
        StageAsync(post, PostPhotoUsePlaces.Published(snapshot), PostPhotoUsePlaces.PublishedPlaces, cancellationToken);

    /// <summary>Stages the removal of <paramref name="post"/>'s published places: it is taken down, so readers are shown nothing of it.</summary>
    public Task StageTakenDownAsync(PostId post, CancellationToken cancellationToken) =>
        StageAsync(post, new HashSet<PostPhotoPlacement>(), PostPhotoUsePlaces.PublishedPlaces, cancellationToken);

    /// <inheritdoc cref="PostPhotoUseRepository.NamingAsync"/>
    public Task<List<PostPhotoUseFound>> NamingAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        uses.NamingAsync(photo, cancellationToken);

    private async Task StageAsync(
        PostId post,
        IReadOnlySet<PostPhotoPlacement> wanted,
        IReadOnlySet<PostPhotoPlace> scope,
        CancellationToken cancellationToken)
    {
        var rows = await uses.ForPostAsync(post, cancellationToken);
        var plan = PostPhotoUsePlaces.Plan(
            rows.Select(row => new PostPhotoPlacement(row.MediaAssetId.Value, row.Place)),
            wanted,
            scope);
        foreach (var gone in plan.Remove)
        {
            uses.Remove(rows.Single(row => row.MediaAssetId.Value == gone.MediaId && row.Place == gone.Place));
        }

        foreach (var added in plan.Add)
        {
            uses.Add(post, added);
        }
    }
}
