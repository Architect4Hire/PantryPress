using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Where what readers are sent is kept (MED-002, RND-006; PP6.5): each file under
/// <see cref="MediaDerivatives.BlobName"/> - the site's id, the photo's folder, and the file's own name - written once and
/// never replaced, because the folder is settled by the bytes it was made from. The site is always the entered one, which
/// only the Media data layers pass.
/// <para>
/// The container is private until the edge has a route to it (open item O-04): nothing serves these files yet, and they are
/// kept with the type and the long lifetime they will be served with when it does. No reader ever reaches the originals or
/// their normalized copies.
/// </para>
/// </summary>
internal interface IMediaPublic
{
    /// <summary>
    /// The names already kept in <paramref name="folder"/> on <paramref name="site"/>, in one listing: what a delivery need
    /// not make again. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<IReadOnlyCollection<string>> ListAsync(SiteId site, string folder, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the one file <paramref name="variant"/> in <paramref name="folder"/> on <paramref name="site"/> from its start, or
    /// null when it is not kept (PP6.9a): the library's preview of a photo, read by ApiService for the photo's own members
    /// while nothing serves these files to readers. The caller disposes it. The store's own failure, opening it or partway
    /// through reading it, is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<Stream?> OpenAsync(SiteId site, string folder, string variant, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="content"/> as <paramref name="variant"/> in <paramref name="folder"/> on
    /// <paramref name="site"/>, only where nothing is: <see cref="FileWrite.AlreadyThere"/> when one is already kept, which
    /// is left exactly as it was - the folder's name settles the bytes, so it is the same file. The store's own failure is
    /// <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<FileWrite> KeepAsync(
        SiteId site,
        string folder,
        DerivativeVariant variant,
        byte[] content,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes everything kept in <paramref name="folder"/> on <paramref name="site"/>, if anything is: for a photo refused
    /// for good (PP6.3) and, later, for one deleted (PP6.6). Safe to repeat. The store's own failure is
    /// <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task RemoveAllAsync(SiteId site, string folder, CancellationToken cancellationToken);

    /// <summary>
    /// What is kept in <paramref name="folder"/> on <paramref name="site"/>, with when each file was written, in one listing:
    /// what the sweep decides by (PP6.7). A file the store gives no time for is dated <paramref name="now"/>. The store's own
    /// failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<IReadOnlyList<KeptFile>> ListKeptAsync(SiteId site, string folder, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the one file <paramref name="variant"/> in <paramref name="folder"/> on <paramref name="site"/>, if it is there
    /// (PP6.7). Safe to repeat. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task RemoveAsync(SiteId site, string folder, string variant, CancellationToken cancellationToken);
}
