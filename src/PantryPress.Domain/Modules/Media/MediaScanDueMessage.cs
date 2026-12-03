using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Look for an uploaded photo's malware scan and act on it (MED-001, PSEC-006; PP6.3). Staged with the photo's row, under the
/// request's site (<c>SiteScope.Current</c>), and held for <see cref="MediaScanning.FirstLook"/>, so a photo is looked at if
/// and only if its row was saved. It carries the photo's id alone: the file it names follows from the delivery's site and
/// that id (<see cref="MediaAsset.OriginalBlobName"/>), so a scan result can only ever be read for this site's own file.
/// </summary>
internal sealed record MediaScanDueMessage(Guid AssetId) : IOutboxMessage
{
    public static string OutboxType => "media.scan-due";
}
