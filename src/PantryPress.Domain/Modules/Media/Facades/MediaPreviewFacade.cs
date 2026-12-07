using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <inheritdoc cref="IMediaPreviewFacade"/>
/// <remarks>
/// Every member may see every photo of the site, as every member lists and reads them (PP6.6). Only a
/// <see cref="MediaStatus.Ready"/> photo has files, and only its planned JPEG is ever opened
/// (<see cref="MediaDerivatives.PreviewName"/>): never the original, never its normalized copy, so nothing a scan has not
/// passed and nothing with its metadata still in it is ever sent. Nothing is saved or audited.
/// </remarks>
internal sealed class MediaPreviewFacade(MediaPreviewDataLayer data) : IMediaPreviewFacade
{
    public async Task<Result<MediaPreview>> OpenPreviewAsync(
        MediaAssetId photo,
        IReadOnlyCollection<string> known,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(known);
        if (await data.FindAsync(photo, cancellationToken) is not { } row)
        {
            return MediaErrors.PhotoNotFound;
        }

        if (row.Status != MediaStatus.Ready || row.Width is not { } width)
        {
            return MediaErrors.PhotoPreviewNotReady;
        }

        var variant = MediaDerivatives.PreviewName(width);
        var tag = data.TagFor(row, variant);

        // Everything above is asked anew each time; a copy the caller already holds needs nothing more read.
        if (known.Contains(tag, StringComparer.Ordinal))
        {
            return new MediaPreview(null, MediaPreview.Jpeg, tag);
        }

        var opened = await data.OpenAsync(row, variant, cancellationToken);
        if (opened.StoreUnavailable)
        {
            return MediaErrors.PhotoPreviewUnavailable;
        }

        return opened.File is { } file ? new MediaPreview(file, MediaPreview.Jpeg, tag) : MediaErrors.PhotoPreviewNotReady;
    }
}
