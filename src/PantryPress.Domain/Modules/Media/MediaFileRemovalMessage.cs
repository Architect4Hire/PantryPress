using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Remove a refused photo's files (MED-001; PP6.1, PP6.3): its staged upload and any original kept for it. Staged with the save
/// that refuses it, under that save's site (<c>SiteScope.Current</c>), so the files go if and only if the refusal was saved -
/// after a crash too. It carries the photo's id alone; both files follow from the delivery's site and that id. Removing is
/// safe to repeat, and is done only while the photo is still refused.
/// </summary>
internal sealed record MediaFileRemovalMessage(Guid AssetId) : IOutboxMessage
{
    public static string OutboxType => "media.file-removal";
}
