using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Whether the photos a post names - its featured and pinnable images (PP6.1b) and its body's - are ones this site may use
/// (MED-001, POST-002; PP6.1a): held once, so a save, a restore from history, the readiness check, and a publish all decide
/// it the same way. Asked of Media through its contract rather
/// than read from its table (ARCH-001); its answer is about the entered site alone. No unit of work of its own, so it is
/// asked under a post's lock; a save's photos named anew stay locked with it (PP6.7), so a photo is never deleted between a
/// save's check and its commit - the order is always the post's lock, then a photo's.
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
    /// <para>
    /// Each photo named anew is locked until the save commits (<see cref="IMediaReferences.LockUsableAsync"/>), which is why
    /// this is asked inside the save's transaction and after its post's lock: a delete of the photo waits for the save and then
    /// finds the use it wrote, or deletes first and the save is told the photo is not one it may use. A first look taken outside
    /// any transaction - a create's, before its attempt judges again - passes <paramref name="locking"/> false, since a lock
    /// there would end with the read.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string[]>> UnknownAsync(
        BlockDocument body,
        PostImages images,
        Post? current,
        string prefix,
        CancellationToken cancellationToken,
        bool locking = true)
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
        if (added.Count > 0)
        {
            IReadOnlyCollection<MediaAssetId> asked = [.. added.Select(id => new MediaAssetId(id))];
            var usable = locking
                ? await media.LockUsableAsync(asked, cancellationToken)
                : await media.FindUsableAsync(asked, cancellationToken);
            accepted.UnionWith(usable.Select(id => id.Value));
        }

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
