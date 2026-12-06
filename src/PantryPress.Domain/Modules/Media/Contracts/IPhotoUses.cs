using System.Text.Json.Serialization;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// Where a photo is used (MED-004; PP6.6), declared here and answered by each module that names photos - today Posts - since
/// Media names none of them (ARCH-001: a module that names photos depends on Media, never the reverse). Asked before a photo
/// is deleted, on the site the request entered; every answer is about that site alone, and changes nothing.
/// <para>
/// It locks nothing, as a save that names a photo locks no photo (PP6.1a): a post saved just as its photo is deleted names
/// one no longer there, which blocks its publishing (<c>photo-unavailable</c>) and is shown nowhere. Taking a post's lock
/// before a photo's is PP6.7's.
/// </para>
/// </summary>
public interface IPhotoUses
{
    /// <summary>
    /// Every place the entered site names <paramref name="photo"/>, as <paramref name="viewer"/> may be told of it: one
    /// <see cref="PhotoUse"/> per thing that names it, however many times. None when nothing does.
    /// </summary>
    Task<IReadOnlyList<PhotoUse>> FindAsync(MediaAssetId photo, PhotoUseViewer viewer, CancellationToken cancellationToken);
}

/// <summary>
/// Who is asking where a photo is used (SITE-010): <paramref name="SeesAll"/> for an Owner or Editor, who may open everything
/// of the site's. Anyone else is told that a thing they may not open uses the photo, never which.
/// </summary>
public sealed record PhotoUseViewer(AccountId Account, bool SeesAll);

/// <summary>
/// One thing that names a photo, and where in it (PP6.6). <paramref name="Id"/> and <paramref name="Title"/> are none when
/// the caller may not open it.
/// </summary>
/// <param name="InTrash">It is in the trash, and still names the photo: putting it back would want the photo.</param>
/// <param name="Places">Where in it the photo is named, each once, in the order they are listed here.</param>
public sealed record PhotoUse(
    PhotoUseKind Kind,
    Guid? Id,
    string? Title,
    bool InTrash,
    IReadOnlyList<PhotoUsePlace> Places);

/// <summary>What kind of thing uses a photo. On the wire as each name in kebab-case.</summary>
public enum PhotoUseKind
{
    /// <summary>
    /// A post of the blog's. Spelled apart from Posts' own entity in code, since a contract never names another module's
    /// types; <c>post</c> on the wire.
    /// </summary>
    [JsonStringEnumMemberName("post")]
    BlogPost,
}

/// <summary>Where a thing names a photo. On the wire as each name in kebab-case, in this order.</summary>
public enum PhotoUsePlace
{
    /// <summary>Its featured image (POST-004).</summary>
    FeaturedImage,

    /// <summary>Its pinnable image (POST-004).</summary>
    PinnableImage,

    /// <summary>Its words: a photo or gallery in the post's body.</summary>
    Body,

    /// <summary>What readers see of it now: the version of it that is published, or on its way.</summary>
    Published,
}
