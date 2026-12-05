using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Make the files readers are sent of a photo (MED-002, RND-006; PP6.5). Staged by the reading that makes the photo
/// <c>Ready</c>, in that same commit and under its site (<c>SiteScope.Current</c>), so files are made if and only if the
/// photo became usable. It carries the photo's id alone: the copy to read follows from the delivery's site and that id
/// (<see cref="MediaAsset.OriginalBlobName"/>), and where the files go from that site and the photo's own bytes
/// (<see cref="Business.MediaDerivatives.Folder"/>).
/// <para>
/// Delivering it again makes only what is missing, so anything that changes which files a photo owes - a focal point moved
/// (PP6.6), a sweep that took an unused file (PP6.7) - stages it again rather than doing the work itself.
/// </para>
/// </summary>
internal sealed record MediaDerivativesDueMessage(Guid AssetId) : IOutboxMessage
{
    public static string OutboxType => "media.derivatives-due";
}
