using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Where an uploaded photo waits for its scan (MED-001, PSEC-006; PP6.2): a private store, never served, where each file is
/// named by its site's id and its own (<see cref="MediaAsset.OriginalBlobName"/>) and nothing else, so no file name and no
/// request ever chooses where bytes land, and one site's files are found under its own folder alone (tenancy.md rule 8).
/// <para>
/// Only the scan reads a staged file (PP6.3), to copy it into the originals once it passes. What is staged and never moved on
/// - a save that failed after its file landed, a photo never scanned - is removed by the store's own rule after
/// <see cref="MediaStorage.StagingRetentionDays"/> days, so staging never keeps a file for good.
/// </para>
/// </summary>
internal interface IMediaStaging
{
    /// <summary>
    /// Opens <paramref name="asset"/>'s staged file on <paramref name="site"/> for reading, once, from its start (PP6.3) - always
    /// the entered site, which only the Media data layers pass. With <paramref name="expectedVersion"/>, only that version of
    /// the file: one written since is <see cref="StagedFileState.Changed"/>, so what is read is exactly what a scan result was
    /// about. A file gone since may answer either <see cref="StagedFileState.Missing"/> or Changed (Azurite says the second):
    /// the gate waits on Changed, and its next look finds the file missing. The caller disposes the stream. The store's own
    /// failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task<StagedFileRead> OpenAsync(SiteId site, MediaAssetId asset, string? expectedVersion, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="content"/>, read once to its end, as <paramref name="asset"/>'s staged file on
    /// <paramref name="site"/> - always the entered site, which only <c>MediaUploadDataLayer</c> passes. Never replaces a
    /// file: another's already there under that name is a bug (each id is new), and throws; this call's own, landed by a
    /// retry that lost its answer, is no conflict. Nothing is kept when reading <paramref name="content"/> throws, and the
    /// exception it threw is the one that leaves. The store's own failure is <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task StageAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// Removes <paramref name="asset"/>'s staged file on <paramref name="site"/>, if there is one. In Azure the account keeps
    /// versions and soft-deleted blobs for a while (storage.tf), so the bytes stay recoverable to the operator until those
    /// rules expire them; nothing in PantryPress reads them. The store's own failure is
    /// <see cref="MediaStorageUnavailableException"/>.
    /// </summary>
    Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);
}
