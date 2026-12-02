using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Whether the photos a post names - its featured and pinnable images (PP6.1b) and its body's - are ones this site may use
/// (MED-001, POST-002; PP6.1a): held once, so a save, a restore from history, the readiness check, and a publish all decide
/// it the same way. Asked of Media through its contract rather
/// than read from its table (ARCH-001); its answer is about the entered site alone. One plain read with no unit of work of
/// its own, so it may be asked under a post's lock.
/// </summary>
internal sealed class PostPhotos(IMediaReferences media)
{
    /// <summary>
    /// The photos <paramref name="images"/> and <paramref name="body"/> name that this site may use. No question is asked of a
    /// post that names none.
    /// </summary>
    public Task<IReadOnlySet<Guid>> UsableAsync(PostImages images, BlockDocument body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(images);
        return UsableAsync(images.Media(body), cancellationToken);
    }

    /// <summary>
    /// The field errors for every photo <paramref name="images"/> and <paramref name="body"/> name that this site may not use
    /// and that <paramref name="current"/>, the post as it stands, does not already name - in its body or as either image -
    /// at the photo's JSON path under <paramref name="prefix"/>, the place the post's fields are named from. A photo already
    /// there is passed over, as a byline that has not moved is: one refused after the post named it must not stop every later
    /// save of the post, wherever the save moves it to. It blocks publishing instead
    /// (<see cref="PostReadinessCode.PhotoUnavailable"/>).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string[]>> UnknownAsync(
        BlockDocument body,
        PostImages images,
        Post? current,
        string prefix,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(images);
        var named = images.Media(body);
        if (named.Count == 0)
        {
            return new Dictionary<string, string[]>(StringComparer.Ordinal);
        }

        var accepted = current is null
            ? []
            : current.Images().Media(BlockDocumentJson.Read(current.Body)).ToHashSet();
        var added = named.Where(id => !accepted.Contains(id)).ToList();
        accepted.UnionWith(await UsableAsync(added, cancellationToken));
        return images.Unknown(body, accepted, prefix);
    }

    private async Task<IReadOnlySet<Guid>> UsableAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var usable = await media.FindUsableAsync([.. ids.Select(id => new MediaAssetId(id))], cancellationToken);
        return usable.Select(id => id.Value).ToHashSet();
    }
}
