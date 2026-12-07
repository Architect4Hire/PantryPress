using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// One place one post names one photo (MED-004; PP6.7): the index Media's question - where is this photo used? - is
/// answered from (<c>PostPhotoUses</c>), so a delete reads a few rows rather than every post's words. Site-owned, keyed by
/// site with its post, so the database refuses a row under another site's post. It names the photo by id alone, as the post
/// does: no module has a foreign key to a photo (ARCH-001).
/// <para>
/// Written only under the post's lock, in the commit that changes what the post names: a save, a restore from history, and
/// a create write the working copy's places; a publish writes <see cref="PostPhotoPlace.Published"/> as what it makes live,
/// and an unpublish removes it. A post in the trash keeps its rows, because putting it back wants its photos. Nothing here
/// is a reader's: what a page shows comes from the published revision.
/// </para>
/// </summary>
public sealed class PostPhotoUse : ISiteOwned
{
    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    public PostId PostId { get; init; }

    public MediaAssetId MediaAssetId { get; init; }

    public PostPhotoPlace Place { get; init; }
}

/// <summary>
/// Where a post names a photo (PP6.7). Stored as these numbers, which never change; the wire's names are Media's
/// (<see cref="PhotoUsePlace"/>), mapped where Posts answers it.
/// </summary>
public enum PostPhotoPlace
{
    /// <summary>The working copy's featured image (POST-004).</summary>
    FeaturedImage = 1,

    /// <summary>The working copy's pinnable image (POST-004).</summary>
    PinnableImage = 2,

    /// <summary>An image or a gallery in the working copy's body.</summary>
    Body = 3,

    /// <summary>
    /// What readers are shown of a live post: anywhere its published revision names the photo, whatever the working copy has
    /// become since.
    /// </summary>
    Published = 4,
}
