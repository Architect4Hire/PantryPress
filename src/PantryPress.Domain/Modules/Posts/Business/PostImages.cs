using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post's featured and pinnable images (POST-004; PP6.1b): the two photos it shows outside its body, each a photo id and
/// this post's words for it. Neither is in a draft revision's words (format 1 never moves), so they stand beside the byline
/// and the filing: a save keeps them on the row, a restore leaves them as they stand, and a published revision freezes them
/// (<see cref="PublishedPostSnapshot"/>). Pure.
/// <para>
/// Which photos a post names, for the check that they are the site's own (MED-001; PP6.1a), is these two and its body's,
/// fields first as the editor lays them out: <see cref="Media"/> and <see cref="UnknownPlaces"/> hold that order.
/// </para>
/// </summary>
internal sealed record PostImages(PostImage? Featured, PostImage? Pinnable)
{
    /// <summary>The request field each image is sent and refused at, as the request's JSON names it.</summary>
    public const string FeaturedField = "featuredImage";

    public const string PinnableField = "pinnableImage";

    /// <summary>A post with neither image.</summary>
    public static readonly PostImages None = new(null, null);

    /// <summary>
    /// Every photo the post names, each once: the featured image, the pinnable image, then the body's photos in the order a
    /// reader meets them.
    /// </summary>
    public IReadOnlyList<Guid> Media(BlockDocument body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var found = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var id in Own().Select(place => place.MediaId).Concat(BlockReferences.Media(body)))
        {
            if (seen.Add(id))
            {
                found.Add(id);
            }
        }

        return found;
    }

    /// <summary>
    /// The JSON path of every photo the post names that is not one of <paramref name="accepted"/>, under
    /// <paramref name="prefix"/> - the place a post's fields are named from: <c>featuredImage.mediaId</c>,
    /// <c>pinnableImage.mediaId</c>, then the body's own places under <c>body.</c>. Every photo is judged, however many.
    /// </summary>
    public IReadOnlyList<string> UnknownPlaces(BlockDocument body, IReadOnlySet<Guid> accepted, string prefix)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(accepted);
        return
        [
            .. Own().Where(place => !accepted.Contains(place.MediaId)).Select(place => prefix + place.Path),
            .. BlockReferences.UnknownPhotoPlaces(body, accepted, prefix + PostMessages.BodyField + "."),
        ];
    }

    /// <summary>
    /// The field errors for <see cref="UnknownPlaces"/>: one sentence for unknown, another site's, not ready, and refused, so
    /// an id says nothing about whose it is. At most <see cref="BlockDocumentLimits.MaxReportedFailures"/> are told, counted
    /// after the filter, so a bad photo past that many good ones is still told.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Unknown(BlockDocument body, IReadOnlySet<Guid> accepted, string prefix) =>
        UnknownPlaces(body, accepted, prefix)
            .Take(BlockDocumentLimits.MaxReportedFailures)
            .ToDictionary(path => path, string[] (_) => [PostMessages.UnknownPhoto], StringComparer.Ordinal);

    private IEnumerable<(Guid MediaId, string Path)> Own()
    {
        if (Featured is { } featured)
        {
            yield return (featured.MediaId, FeaturedField + ".mediaId");
        }

        if (Pinnable is { } pinnable)
        {
            yield return (pinnable.MediaId, PinnableField + ".mediaId");
        }
    }
}
