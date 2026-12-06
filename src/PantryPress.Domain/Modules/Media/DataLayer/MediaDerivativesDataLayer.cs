using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what making the files readers are sent reads and writes (ARCH-002; MED-002, RND-006; PP6.5): the photo's row,
/// through its repository and the module's unit of work; its normalized copy; the image library; and the public store.
/// <para>
/// Every file's site is the entered one, read here and never taken from a caller (tenancy.md rule 8): the Worker's delivery
/// entered the site its message was staged under, so a copy is only ever read, and a file only ever listed, written, or
/// removed, under that site's folder. The folder itself is settled here, from the entered site and the row's own hash, so no
/// caller can name another site's. The store's own failure leaves as <see cref="MediaStorageUnavailableException"/>, which
/// the outbox retries; nothing here decides anything.
/// </para>
/// <para>
/// The row is written only to keep why a ready photo has nothing readers are sent, or that it has after all (PP6.6), under
/// the row's own lock; the files are never written inside a transaction.
/// </para>
/// </summary>
internal sealed class MediaDerivativesDataLayer(
    MediaAssetRepository assets,
    MediaUnitOfWork unitOfWork,
    IMediaNormalized normalized,
    IMediaPublic files,
    IPhotoDerivatives renderer,
    ISiteContext siteContext)
{
    /// <summary>The site's photo with that id, untracked, or null - for another site's id too, which the filter hides.</summary>
    public Task<MediaAsset?> FindAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        assets.FindAsync(asset, cancellationToken);

    /// <summary>
    /// The site's photo with that id, tracked and locked inside <see cref="RunAsync{T}"/> for the change it saves, or null.
    /// </summary>
    public Task<MediaAsset?> FindLockedAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        assets.FindLockedAsync(asset, cancellationToken);

    /// <inheritdoc cref="MediaUnitOfWork.RunAsync{T}"/>
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunAsync(attempt, cancellationToken);

    /// <summary>Where <paramref name="row"/>'s files belong, on the entered site and from its own bytes.</summary>
    public string FolderFor(MediaAsset row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return MediaDerivatives.Folder(siteContext.Required, row.Id, row.ContentHash);
    }

    /// <summary>What is already kept in <paramref name="folder"/> on the entered site.</summary>
    public Task<IReadOnlyCollection<string>> KeptAsync(string folder, CancellationToken cancellationToken) =>
        files.ListAsync(siteContext.Required, folder, cancellationToken);

    /// <summary>
    /// Makes <paramref name="wanted"/> from <paramref name="asset"/>'s normalized copy on the entered site, or null when no
    /// copy is kept. <paramref name="expected"/> is the size the photo is recorded at, which <paramref name="wanted"/> was
    /// planned from, so a copy of any other size is refused rather than stretched.
    /// </summary>
    public async Task<PhotoRendering?> RenderAsync(
        MediaAssetId asset,
        PhotoSize expected,
        IReadOnlyList<DerivativeVariant> wanted,
        CancellationToken cancellationToken)
    {
        if (await normalized.OpenAsync(siteContext.Required, asset, cancellationToken) is not { } copy)
        {
            return null;
        }

        await using (copy)
        {
            return await renderer.RenderAsync(copy, expected, wanted, cancellationToken);
        }
    }

    /// <summary>
    /// Keeps <paramref name="made"/> in <paramref name="folder"/> on the entered site, once, and says whether it was written
    /// now: one already kept there - by a delivery at the same time, from the same bytes under a name those bytes settled -
    /// is left exactly as it was, and is false.
    /// </summary>
    public async Task<bool> KeepAsync(string folder, RenderedDerivative made, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(made);
        return await files.KeepAsync(siteContext.Required, folder, made.Variant, made.Content, cancellationToken)
            == FileWrite.Written;
    }

    /// <summary>Removes everything kept in <paramref name="folder"/> on the entered site, if anything is.</summary>
    public Task RemoveAllAsync(string folder, CancellationToken cancellationToken) =>
        files.RemoveAllAsync(siteContext.Required, folder, cancellationToken);
}
