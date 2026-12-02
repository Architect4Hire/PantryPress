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
}
