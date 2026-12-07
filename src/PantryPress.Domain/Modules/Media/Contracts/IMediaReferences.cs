namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// Which photos another module may name (MED-001, POST-002; PP6.1a): asked before a reference to one is stored or published,
/// since no module has a foreign key to a photo (ARCH-001). Works on the site the request entered (tenancy.md rule 4), and
/// changes nothing.
/// </summary>
public interface IMediaReferences
{
    /// <summary>
    /// Which of <paramref name="photos"/> are photos <b>the entered site</b> may use: its own, and
    /// <see cref="MediaStatus.Ready"/>. An id of another site, of nothing, or of a photo that is not ready or was refused is
    /// simply not in the answer, so none of them can be told from the others.
    /// <para>
    /// It takes no site and no account: the site is the one the request entered, so it can never be pointed at another, and
    /// every member of a site is answered alike. It is one plain read with no unit of work of its own and no lock it keeps, so
    /// a caller may ask inside its own transaction. A photo refused the moment after is caught where it is shown: only a ready
    /// one is (PP7.11).
    /// </para>
    /// </summary>
    Task<IReadOnlySet<MediaAssetId>> FindUsableAsync(
        IReadOnlyCollection<MediaAssetId> photos,
        CancellationToken cancellationToken);

    /// <summary>
    /// The same answer as <see cref="FindUsableAsync"/>, with each of <paramref name="photos"/> that is the site's own held
    /// locked until the caller's transaction ends (PP6.7): asked by a save for the photos it names anew, under its own lock -
    /// a post's - which is always taken first. A photo's delete takes the photo's lock and then reads where it is used, so
    /// the two take turns: a save that commits first has its use found and the delete refused; a delete that commits first
    /// leaves the save no photo to name. The photos are locked one at a time in one fixed order, so two saves naming photos
    /// in common never wait on each other in a circle.
    /// <para>
    /// Outside a transaction the locks end with each read and it is <see cref="FindUsableAsync"/>. Ask it only for photos a
    /// caller is about to start naming: every lock it takes is held to the commit, and a photo already named is already in the
    /// uses a delete reads.
    /// </para>
    /// </summary>
    Task<IReadOnlySet<MediaAssetId>> LockUsableAsync(
        IReadOnlyCollection<MediaAssetId> photos,
        CancellationToken cancellationToken);
}
