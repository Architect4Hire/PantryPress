using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Where the entered site's posts use a photo (MED-004; PP6.6, PP6.7), answering Media's question (<see cref="IPhotoUses"/>)
/// so Media never names Posts. A post uses a photo when its working copy names it - as its featured or pinnable image, or in
/// its body, the trash included, since putting a post back wants its photos - or when it is live and the published revision
/// readers see names it, whatever its working copy has become since.
/// <para>
/// Read from the uses index (<c>PostPhotoUses</c>, PP6.7), which every save, restore, publish, and unpublish keeps under the
/// post's lock, so a delete reads a few rows rather than the site's posts. It locks nothing itself: a delete asks under the
/// photo's lock, and a save that names a photo anew takes that same lock after its post's (<see cref="IMediaReferences"/>), so
/// the two take turns in one order and a delete never misses a save that has committed.
/// </para>
/// <para>
/// Who is told what follows who may reach a post (SITE-010): an Owner or Editor is told every post, and an Author only the
/// posts they are the author of by id and title; anyone else's is told as a post, with neither.
/// </para>
/// </summary>
internal sealed class PostPhotoUses(PostPhotoUsesDataLayer data) : IPhotoUses
{
    public async Task<IReadOnlyList<PhotoUse>> FindAsync(
        MediaAssetId photo,
        PhotoUseViewer viewer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var found = new Dictionary<PostId, Use>();
        foreach (var row in await data.NamingAsync(photo, cancellationToken))
        {
            var use = Use.Of(found, row.PostId, row.Title, row.Author?.Value, row.UpdatedAt);
            use.InTrash = row.DeletedAt is not null;
            use.Places.Add(PostPhotoUsePlaces.Told(row.Place));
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
