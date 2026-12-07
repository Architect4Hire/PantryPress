using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what a photo's preview reads (ARCH-002; MED-003; PP6.9a): the photo's row, through its repository, and one file
/// readers are sent, from the public store. Nothing is written.
/// <para>
/// The file's site is the entered one, read here and never taken from a caller (tenancy.md rule 8), and its folder is settled
/// here from that site, the row's own id, and the row's own hash, so no caller can name another site's file or another
/// photo's. The store's own failure is answered as <see cref="PreviewOpen.StoreUnavailable"/>, which the facade can read
/// without naming a gateway.
/// </para>
/// </summary>
internal sealed class MediaPreviewDataLayer(MediaAssetRepository assets, IMediaPublic files, ISiteContext siteContext)
{
    /// <summary>The site's photo with that id, untracked, or null - for another site's id too, which the filter hides.</summary>
    public Task<MediaAsset?> FindAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        assets.FindAsync(photo, cancellationToken);

    /// <summary>
    /// What names <paramref name="variant"/> of <paramref name="row"/>'s files on the entered site: its folder and its name,
    /// which together name one file for good (PP6.5) - so the tag changes exactly when the file would.
    /// </summary>
    public string TagFor(MediaAsset row, string variant)
    {
        ArgumentNullException.ThrowIfNull(row);
        return $"{MediaDerivatives.Folder(siteContext.Required, row.Id, row.ContentHash)}-{variant}";
    }

    /// <summary>
    /// Opens <paramref name="variant"/> of <paramref name="row"/>'s files on the entered site: the stream, nothing when it is
    /// not kept, or that the store could not be read.
    /// </summary>
    public async Task<PreviewOpen> OpenAsync(MediaAsset row, string variant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        var site = siteContext.Required;
        try
        {
            return new PreviewOpen(
                await files.OpenAsync(site, MediaDerivatives.Folder(site, row.Id, row.ContentHash), variant, cancellationToken),
                StoreUnavailable: false);
        }
        catch (MediaStorageUnavailableException)
        {
            return new PreviewOpen(null, StoreUnavailable: true);
        }
    }
}

/// <summary>What opening a preview came to (PP6.9a): the file, none, or a store that could not be read.</summary>
internal sealed record PreviewOpen(Stream? File, bool StoreUnavailable);
