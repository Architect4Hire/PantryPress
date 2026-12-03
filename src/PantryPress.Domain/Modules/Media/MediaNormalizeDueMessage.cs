using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Read an accepted photo's original into its normalized copy and make the photo ready (MED-001, MED-002; PP6.4). Staged by
/// the scan's acceptance in the same commit, under that delivery's site (<c>SiteScope.Current</c>), so a photo is normalized
/// if and only if its acceptance was saved. It carries the photo's id alone: both files follow from the delivery's site and
/// that id (<see cref="MediaAsset.OriginalBlobName"/>).
/// </summary>
internal sealed record MediaNormalizeDueMessage(Guid AssetId) : IOutboxMessage
{
    public static string OutboxType => "media.normalize-due";
}
