using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>One place a post names a photo, as the uses index holds it (PP6.7).</summary>
internal readonly record struct PostPhotoPlacement(Guid MediaId, PostPhotoPlace Place);

/// <summary>One row of the uses index naming a photo, with what a photo's uses tell of its post (PP6.7).</summary>
internal sealed record PostPhotoUseFound(
    PostId PostId,
    PostPhotoPlace Place,
    string Title,
    AccountId? Author,
    DateTimeOffset? DeletedAt,
    DateTimeOffset UpdatedAt);

/// <summary>What one write of a post's uses index adds and removes (PP6.7).</summary>
internal sealed record PostPhotoUsePlan(IReadOnlyList<PostPhotoPlacement> Add, IReadOnlyList<PostPhotoPlacement> Remove);

/// <summary>
/// Where a post names a photo (MED-004; PP6.6, PP6.7), pure: its own images, its body, and what readers see of it - read the
/// way a save and a publish read them, from the canonical body and the published snapshot, so the index holds exactly what
/// they name and nothing that only looks like an id.
/// </summary>
internal static class PostPhotoUsePlaces
{
    /// <summary>The places a working copy is indexed under: its two images and its body.</summary>
    public static readonly IReadOnlySet<PostPhotoPlace> WorkingCopyPlaces =
        new HashSet<PostPhotoPlace> { PostPhotoPlace.FeaturedImage, PostPhotoPlace.PinnableImage, PostPhotoPlace.Body };

    /// <summary>The place a live post's published revision is indexed under.</summary>
    public static readonly IReadOnlySet<PostPhotoPlace> PublishedPlaces = new HashSet<PostPhotoPlace> { PostPhotoPlace.Published };

    /// <summary>
    /// Every place a working copy with <paramref name="images"/> and <paramref name="body"/> names a photo: its featured image,
    /// its pinnable image, and each photo of its body once - a photo named twice in one place is one use there.
    /// </summary>
    public static IReadOnlySet<PostPhotoPlacement> WorkingCopy(PostImages images, BlockDocument body)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(body);
        var placed = new HashSet<PostPhotoPlacement>();
        if (images.Featured is { } featured)
        {
            placed.Add(new PostPhotoPlacement(featured.MediaId, PostPhotoPlace.FeaturedImage));
        }

        if (images.Pinnable is { } pinnable)
        {
            placed.Add(new PostPhotoPlacement(pinnable.MediaId, PostPhotoPlace.PinnableImage));
        }

        foreach (var photo in BlockReferences.Media(body))
        {
            placed.Add(new PostPhotoPlacement(photo, PostPhotoPlace.Body));
        }

        return placed;
    }

    /// <summary>
    /// Every photo a published revision shows readers - its body's, its featured image, and its pinnable image - each once, as
    /// <see cref="PostPhotoPlace.Published"/>. A format 2 revision has no images (PP6.1b), which reads as neither.
    /// </summary>
    public static IReadOnlySet<PostPhotoPlacement> Published(PublishedPostSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var shown = snapshot.Media.AsEnumerable();
        if (snapshot.Images.Featured is { } featured)
        {
            shown = shown.Append(featured.MediaId);
        }

        if (snapshot.Images.Pinnable is { } pinnable)
        {
            shown = shown.Append(pinnable.MediaId);
        }

        return shown.Select(photo => new PostPhotoPlacement(photo, PostPhotoPlace.Published)).ToHashSet();
    }

    /// <summary>
    /// What brings a post's rows in <paramref name="scope"/> from <paramref name="existing"/> to <paramref name="wanted"/>:
    /// rows of other places are never touched, so a save leaves the published rows alone and a publish the working copy's.
    /// Both lists are in a fixed order (photo, then place), so the same change always stages the same statements.
    /// </summary>
    public static PostPhotoUsePlan Plan(
        IEnumerable<PostPhotoPlacement> existing,
        IReadOnlySet<PostPhotoPlacement> wanted,
        IReadOnlySet<PostPhotoPlace> scope)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(scope);
        if (wanted.Any(use => !scope.Contains(use.Place)))
        {
            throw new ArgumentException("A use outside the places being written.", nameof(wanted));
        }

        var held = existing.Where(use => scope.Contains(use.Place)).ToHashSet();
        return new PostPhotoUsePlan(
            [.. wanted.Except(held).OrderBy(use => use.MediaId).ThenBy(use => use.Place)],
            [.. held.Except(wanted).OrderBy(use => use.MediaId).ThenBy(use => use.Place)]);
    }

    /// <summary>Where Media's answer says a post names a photo, for a place the index holds.</summary>
    public static PhotoUsePlace Told(PostPhotoPlace place) => place switch
    {
        PostPhotoPlace.FeaturedImage => PhotoUsePlace.FeaturedImage,
        PostPhotoPlace.PinnableImage => PhotoUsePlace.PinnableImage,
        PostPhotoPlace.Body => PhotoUsePlace.Body,
        PostPhotoPlace.Published => PhotoUsePlace.Published,
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, null),
    };
}
