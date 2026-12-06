using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Where the entered site's posts use a photo (MED-004; PP6.6), answering Media's question (<see cref="IPhotoUses"/>) so Media
/// never names Posts. A post uses a photo when its working copy names it - as its featured or pinnable image, or in its body,
/// the trash included, since putting a post back wants its photos - or when it is live and the published revision readers
/// see names it, whatever its working copy has become since.
/// <para>
/// Who is told what follows who may reach a post (SITE-010): an Owner or Editor is told every post, and an Author only the
/// posts they are the author of by id and title; anyone else's is told as a post, with neither. Nothing is locked, so
/// PP6.1a's order - a post's lock before a photo's - is never at stake here.
/// </para>
/// </summary>
internal sealed class PostPhotoUses(PostsDataLayer data) : IPhotoUses
{
    public async Task<IReadOnlyList<PhotoUse>> FindAsync(
        MediaAssetId photo,
        PhotoUseViewer viewer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var found = new Dictionary<PostId, Use>();
        foreach (var candidate in await data.PostsNamingPhotoAsync(photo, cancellationToken))
        {
            if (PostPhotoUsePlaces.InWorkingCopy(photo, candidate) is { Count: > 0 } places)
            {
                var use = Use.Of(found, candidate.Id, candidate.Title, candidate.Author?.Value, candidate.UpdatedAt);
                use.InTrash = candidate.DeletedAt is not null;
                use.Places.UnionWith(places);
            }
        }

        foreach (var candidate in await data.PublishedNamingPhotoAsync(photo, cancellationToken))
        {
            if (PostPhotoUsePlaces.InPublished(photo, candidate))
            {
                Use.Of(found, candidate.Id, candidate.Title, candidate.Author?.Value, candidate.UpdatedAt)
                    .Places.Add(PhotoUsePlace.Published);
            }
        }

        // The posts most recently saved first, as the post list is ordered, so the blogger meets them in a familiar order.
        return
        [
            .. found.Values
                .OrderByDescending(use => use.UpdatedAt)
                .ThenBy(use => use.Id.Value)
                .Select(use =>
                {
                    var told = viewer.SeesAll || use.Author == viewer.Account.Value;
                    return new PhotoUse(
                        PhotoUseKind.BlogPost,
                        told ? use.Id.Value : null,
                        told ? use.Title : null,
                        use.InTrash,
                        [.. use.Places.Order()]);
                }),
        ];
    }

    /// <summary>One post's uses, gathered from its working copy and its published revision.</summary>
    private sealed class Use(PostId id, string title, Guid? author, DateTimeOffset updatedAt)
    {
        public PostId Id { get; } = id;

        public string Title { get; } = title;

        public Guid? Author { get; } = author;

        public DateTimeOffset UpdatedAt { get; } = updatedAt;

        public bool InTrash { get; set; }

        public HashSet<PhotoUsePlace> Places { get; } = [];

        public static Use Of(Dictionary<PostId, Use> found, PostId id, string title, Guid? author, DateTimeOffset updatedAt)
        {
            if (!found.TryGetValue(id, out var use))
            {
                use = new Use(id, title, author, updatedAt);
                found.Add(id, use);
            }

            return use;
        }
    }
}
