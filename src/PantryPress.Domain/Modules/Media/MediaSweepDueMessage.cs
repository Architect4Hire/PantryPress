using PantryPress.Domain.Managers.Outbox;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// Look at one photo's files readers are sent and remove what no plan names any more (MED-004; PP6.7). Held until the grace
/// period has passed since what made a file unused: staged by a focal point's move (with that save) and by a photo's delete
/// (with that save, a third look after <see cref="MediaPhotoDeletedMessage"/>'s two), and by the sweep itself for what was
/// not yet due. Under the site of the save that staged it (<c>SiteScope.Current</c>).
/// <para>
/// It carries the original's SHA-256 in lower-case hex beside the photo's id, as <see cref="MediaPhotoDeletedMessage"/> does:
/// a deleted photo's folder is named from them, and the row that held the hash is gone.
/// </para>
/// </summary>
internal sealed record MediaSweepDueMessage(Guid AssetId, string ContentHash) : IOutboxMessage
{
    public static string OutboxType => "media.sweep-due";
}
