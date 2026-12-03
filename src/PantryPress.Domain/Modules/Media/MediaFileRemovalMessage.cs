using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Remove a refused photo's files (MED-001; PP6.1, PP6.3, PP6.4): its staged upload and any original and normalized copy kept
/// for it. Staged with the save that refuses it - at its scan or when it is read - under that save's site
/// (<c>SiteScope.Current</c>), so the files go if and only if the refusal was saved, after a crash too. It carries the photo's
/// id alone; every file follows from the delivery's site and that id. Removing is safe to repeat, and is done only while the
/// photo is still refused.
/// </summary>
internal sealed record MediaFileRemovalMessage(Guid AssetId) : IOutboxMessage
{
    public static string OutboxType => "media.file-removal";
}
