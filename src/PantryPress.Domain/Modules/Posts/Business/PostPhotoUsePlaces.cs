using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post whose working copy may name a photo (PP6.6): found by a cheap match on its columns and its body's text, and judged
/// here by reading what it really names, so text that only looks like the id - in a link, say - names nothing.
/// </summary>
internal sealed record PostPhotoCandidate(
    PostId Id,
    string Title,
    AccountId? Author,
    string Body,
    MediaAssetId? FeaturedImageId,
    MediaAssetId? PinnableImageId,
    DateTimeOffset? DeletedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A post's latest published revision that may name a photo (PP6.6), read before which posts are live is asked.</summary>
internal sealed record PublishedSnapshot(PostId PostId, int SnapshotVersion, string Snapshot);

/// <summary>A live post, with what a photo's uses tell of it (PP6.6).</summary>
internal sealed record LivePost(PostId Id, string Title, AccountId? Author, DateTimeOffset UpdatedAt);

/// <summary>A live post whose latest published revision may name a photo (PP6.6), judged as <see cref="PostPhotoCandidate"/> is.</summary>
internal sealed record PublishedPhotoCandidate(
    PostId Id,
    string Title,
    AccountId? Author,
    int SnapshotVersion,
    string Snapshot,
    DateTimeOffset UpdatedAt);

/// <summary>Where a post names a photo (MED-004; PP6.6), pure: its own images, its body, and what readers see of it.</summary>
internal static class PostPhotoUsePlaces
{
    /// <summary>
    /// How a photo's id is matched in a body's or a snapshot's text: byte for byte, which skips the server's case-insensitive
    /// Unicode comparison over every character - the canonical writers spell an id in lower case.
    /// </summary>
    public const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>
    /// The places <paramref name="candidate"/>'s working copy names <paramref name="photo"/>: its featured image, its pinnable
    /// image, and its body, each once, in that order. None when it names it nowhere.
    /// </summary>
    public static IReadOnlyList<PhotoUsePlace> InWorkingCopy(MediaAssetId photo, PostPhotoCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var places = new List<PhotoUsePlace>();
        if (candidate.FeaturedImageId == photo)
        {
            places.Add(PhotoUsePlace.FeaturedImage);
        }

        if (candidate.PinnableImageId == photo)
        {
            places.Add(PhotoUsePlace.PinnableImage);
        }

        if (BlockReferences.Media(BlockDocumentJson.Read(candidate.Body)).Contains(photo.Value))
        {
            places.Add(PhotoUsePlace.Body);
        }

        return places;
    }

    /// <summary>Whether a published revision's snapshot names <paramref name="photo"/> anywhere readers are shown it.</summary>
    public static bool InPublished(MediaAssetId photo, PublishedPhotoCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var snapshot = PostSnapshotJson.ReadPublished(candidate.SnapshotVersion, candidate.Snapshot);
        return snapshot.Media.Contains(photo.Value)
            || snapshot.Images.Featured?.MediaId == photo.Value
            || snapshot.Images.Pinnable?.MediaId == photo.Value;
    }
}
