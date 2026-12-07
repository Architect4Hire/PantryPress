using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what an upload writes (ARCH-002; PP6.2): the staged file, through the staging gateway, and the photo's row,
/// through its repository and the module's unit of work. Apart from <see cref="MediaDataLayer"/>, which a host with no blob
/// store - the Worker - resolves too.
/// <para>
/// The file's site is always the entered one, read here and never taken from a caller (tenancy.md rule 8), so nothing above
/// can point a staged file at another site's folder. The store's own failure is an outcome here, never an exception the
/// facade would have to name a gateway to catch.
/// </para>
/// </summary>
internal sealed class MediaUploadDataLayer(
    MediaAssetRepository assets,
    MediaUnitOfWork unitOfWork,
    IMediaStaging staging,
    ISiteContext siteContext)
{
    /// <summary>
    /// Stages <paramref name="content"/> as <paramref name="asset"/>'s file on the entered site (<see cref="IMediaStaging.StageAsync"/>).
    /// <see cref="StagingOutcome.StoreUnavailable"/> when the store could not take it, with nothing kept; whatever reading
    /// <paramref name="content"/> threw leaves as it was thrown.
    /// </summary>
    public async Task<StagingOutcome> StageFileAsync(MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        try
        {
            await staging.StageAsync(siteContext.Required, asset, content, cancellationToken);
            return StagingOutcome.Staged;
        }
        catch (MediaStorageUnavailableException)
        {
            return StagingOutcome.StoreUnavailable;
        }
    }

    /// <summary>
    /// Takes <paramref name="asset"/>'s staged file on the entered site back out, as far as the store lets it. A store that
    /// cannot be reached leaves the file for staging's own rule to remove within a week, and that is no failure of the
    /// caller's: the failure it is cleaning up after is the one it reports. Never cancelled with the request.
    /// </summary>
    public async Task RemoveStagedFileAsync(MediaAssetId asset)
    {
        try
        {
            await staging.RemoveAsync(siteContext.Required, asset, CancellationToken.None);
        }
        catch (MediaStorageUnavailableException)
        {
        }
    }

    /// <summary>
    /// After a save of <paramref name="asset"/>'s row failed: removes its staged file only once the row is known not to be
    /// there. A commit can land and lose its answer, and a row whose file was taken out would name nothing; so when the row
    /// is there, or the database cannot be asked, the file stays - a file no row names is removed by staging's own rule
    /// within a week.
    /// </summary>
    public async Task RemoveStagedFileUnlessSavedAsync(MediaAssetId asset)
    {
        try
        {
            if (await assets.FindAsync(asset, CancellationToken.None) is not null)
            {
                return;
            }
        }
        catch (Exception)
        {
            // Not knowing is not knowing it is absent. The save's own failure is the one the caller hears.
            return;
        }

        await RemoveStagedFileAsync(asset);
    }

    /// <inheritdoc cref="MediaAssetRepository.StoredBytesAsync"/>
    public Task<long> StoredBytesAsync(CancellationToken cancellationToken) => assets.StoredBytesAsync(cancellationToken);

    /// <summary>
    /// Saves a new photo's row (PP6.2), once, with whatever <paramref name="stageWithRow"/> stages beside it in the same
    /// commit - the scan's message (PP6.3) - when it fits within <paramref name="limitBytes"/> (PP6.8). An attempt run again
    /// after a commit that landed finds the row already there and adds nothing, neither row nor message, so the save is safe
    /// to retry with the same id; that row already counts, so it is never measured against itself.
    /// <para>
    /// Otherwise the site's storage is counted again under its storage lock (<see cref="MediaAssetRepository.LockStorageAsync"/>),
    /// held to the commit, with the same rule the facade asked before the file was read
    /// (<see cref="MediaStorageRules.Fits"/>): two uploads that each fit alone are saved one at a time, and the second counts
    /// the first. One that no longer fits stages nothing and is <see cref="MediaSaveOutcome.StorageFull"/>.
    /// </para>
    /// </summary>
    public Task<MediaSaveOutcome> AddAsync(
        MediaAsset asset,
        long limitBytes,
        Action stageWithRow,
        CancellationToken cancellationToken) =>
        unitOfWork.RunAsync(
            async token =>
            {
                if (await assets.FindAsync(asset.Id, token) is not null)
                {
                    return MediaSaveOutcome.Saved;
                }

                await assets.LockStorageAsync(token);
                if (!MediaStorageRules.Fits(await assets.StoredBytesAsync(token), asset.SizeBytes, limitBytes))
                {
                    return MediaSaveOutcome.StorageFull;
                }

                assets.StageAdded(asset);
                stageWithRow();
                return MediaSaveOutcome.Saved;
            },
            cancellationToken);
}

/// <summary>What saving an upload's row came to (PP6.8).</summary>
internal enum MediaSaveOutcome
{
    Saved,

    /// <summary>Counted under the site's storage lock, the photo no longer fits: nothing was staged.</summary>
    StorageFull,
}

/// <summary>What staging an upload's file came to (PP6.2).</summary>
internal enum StagingOutcome
{
    Staged,

    /// <summary>The store could not take it - unreachable, timed out after its retries, or refused - and nothing was kept.</summary>
    StoreUnavailable,
}
