using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media.DataLayer;

/// <summary>
/// Composes what the malware scan gate reads and writes (ARCH-002; MED-001, PSEC-006; PP6.3): the photo's row, through its
/// repository and the module's unit of work; the scan's result; the staged file; the original; and, for a refusal's removal,
/// the normalized copy (PP6.4) and anything kept for readers (PP6.5).
/// <para>
/// Every file's site is the entered one, read here and never taken from a caller or a scan result (tenancy.md rule 8): the
/// Worker's delivery entered the site its message was staged under, so a result is only ever read, and a file only ever
/// copied or removed, under that site's folder and the photo's own id. The store's own failure leaves as
/// <see cref="MediaStorageUnavailableException"/>, which the outbox retries; nothing here decides anything.
/// </para>
/// </summary>
internal sealed class MediaScanDataLayer(
    MediaAssetRepository assets,
    MediaUnitOfWork unitOfWork,
    IMediaStaging staging,
    IMediaOriginals originals,
    IMediaNormalized normalized,
    IMediaPublic files,
    IMediaScanVerdicts verdicts,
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

    /// <summary>What the scan says of <paramref name="asset"/>'s staged file on the entered site.</summary>
    public Task<MediaScanVerdict> ReadVerdictAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        verdicts.ReadAsync(siteContext.Required, asset, cancellationToken);

    /// <summary>
    /// Opens the version <paramref name="version"/> of <paramref name="asset"/>'s staged file on the entered site - the one
    /// a clean result was about - or says why it cannot. The caller disposes the content.
    /// </summary>
    public async Task<StagedOriginal> OpenStagedAsync(MediaAssetId asset, string version, CancellationToken cancellationToken)
    {
        var read = await staging.OpenAsync(siteContext.Required, asset, version, cancellationToken);
        return read.State switch
        {
            StagedFileState.Opened => new StagedOriginal(StagedOriginalState.Opened, read.Content),
            StagedFileState.Changed => new StagedOriginal(StagedOriginalState.Changed),
            _ => new StagedOriginal(StagedOriginalState.Missing),
        };
    }

    /// <summary>
    /// Keeps <paramref name="content"/> as <paramref name="asset"/>'s original on the entered site, once: false when a file
    /// was already kept there, which is left as it was. What reading <paramref name="content"/> threw leaves as it was thrown.
    /// </summary>
    public async Task<bool> KeepOriginalAsync(MediaAssetId asset, Stream content, CancellationToken cancellationToken) =>
        await originals.KeepAsync(siteContext.Required, asset, content, cancellationToken) == FileWrite.Written;

    /// <summary>Opens <paramref name="asset"/>'s original on the entered site, or null when none is kept.</summary>
    public Task<Stream?> OpenOriginalAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        originals.OpenAsync(siteContext.Required, asset, cancellationToken);

    /// <summary>Removes <paramref name="asset"/>'s original on the entered site, if there is one.</summary>
    public Task RemoveOriginalAsync(MediaAssetId asset, CancellationToken cancellationToken) =>
        originals.RemoveAsync(siteContext.Required, asset, cancellationToken);

    /// <summary>
    /// Removes <paramref name="asset"/>'s staged file on the entered site once its original is kept, as far as the store lets
    /// it: one left behind is removed by staging's own rule within a week, and that is no failure of the scan's.
    /// </summary>
    public async Task TidyStagedFileAsync(MediaAssetId asset)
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
    /// Removes every file of <paramref name="row"/>'s on the entered site - the staged upload, any original, any normalized
    /// copy (PP6.4), and anything kept for readers (PP6.5) - if they are there. The last of those is found from the row's own
    /// id and bytes, which a refusal leaves on it, and belongs to that one photo: another row of the site holding the same
    /// file has a folder of its own, and keeps it. Safe to repeat; the store's own failure leaves as
    /// <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    public Task RemoveFilesAsync(MediaAsset row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RemoveFilesAsync(row.Id, row.ContentHash, cancellationToken);
    }

    /// <summary>
    /// As <see cref="RemoveFilesAsync(MediaAsset, CancellationToken)"/>, for a photo whose row is gone (PP6.6): from its id and
    /// its original's hash, which the delete's message carries. Every name still follows from the entered site, so nothing
    /// outside that site's folders is reached whatever the message holds.
    /// </summary>
    public async Task RemoveFilesAsync(MediaAssetId asset, byte[] contentHash, CancellationToken cancellationToken)
    {
        await staging.RemoveAsync(siteContext.Required, asset, cancellationToken);
        await originals.RemoveAsync(siteContext.Required, asset, cancellationToken);
        await normalized.RemoveAsync(siteContext.Required, asset, cancellationToken);
        await files.RemoveAllAsync(
            siteContext.Required,
            MediaDerivatives.Folder(siteContext.Required, asset, contentHash),
            cancellationToken);
    }
}

/// <summary>What opening a staged file for its copy found (PP6.3).</summary>
internal enum StagedOriginalState
{
    /// <summary>The version the clean result was about is there, and open.</summary>
    Opened,

    /// <summary>There is no staged file.</summary>
    Missing,

    /// <summary>The file was written again since its result: the next look decides.</summary>
    Changed,
}

/// <summary>A staged file opened for its copy into the originals, or why not. <see cref="Content"/> is set exactly when opened.</summary>
internal sealed record StagedOriginal(StagedOriginalState State, Stream? Content = null);
