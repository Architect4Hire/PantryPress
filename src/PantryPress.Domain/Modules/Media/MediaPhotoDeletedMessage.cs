using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Remove a deleted photo's files (MED-004; PP6.6): its staged upload, any original and normalized copy, and everything kept
/// for readers. Staged with the save that deletes its row, under that save's site (<c>SiteScope.Current</c>), so the files
/// go if and only if the delete was saved, after a crash too.
/// <para>
/// It carries the photo's id and its original's SHA-256 in lower-case hex: the row is gone by the time it is delivered, and
/// the folder of what readers are sent is named from the site, the id, and that hash
/// (<see cref="Business.MediaDerivatives.Folder"/>), so it cannot be found again from the id alone. Removing is safe to repeat,
/// and is done only while no photo of that id is on the delivery's site.
/// </para>
/// </summary>
internal sealed record MediaPhotoDeletedMessage(Guid AssetId, string ContentHash) : IOutboxMessage
{
    /// <summary>
    /// When the delete's second removal is held until (PP6.6): past the outbox's five-minute lease, three times over, so any
    /// making of the photo's files that was under way when it was deleted has kept what it will keep - or given up its lease
    /// - first. That making reads the row again and removes its own files, but a removal that fails there is retried with the
    /// photo gone, when nothing can name its folder any more; this second look is what takes them then.
    /// </summary>
    public static readonly TimeSpan SecondLook = TimeSpan.FromMinutes(15);

    public static string OutboxType => "media.photo-deleted";
}
