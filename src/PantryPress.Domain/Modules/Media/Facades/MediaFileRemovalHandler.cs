using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Removes a refused photo's files, from the outbox, in the Worker (MED-001; PP6.1, PP6.3, PP6.4, PP6.5): the staged upload,
/// any original and normalized copy kept for it, and everything kept for readers, each named from the delivery's site and
/// the photo's id. Only while the photo is refused, which is for good;
/// removing is safe to repeat, and a store that cannot be reached is retried with the outbox's backoff.
/// </summary>
internal sealed partial class MediaFileRemovalHandler(
    MediaScanFacade gate,
    ILogger<MediaFileRemovalHandler> logger) : IOutboxHandler<MediaFileRemovalMessage>
{
    public async Task HandleAsync(MediaFileRemovalMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A photo's file removal carries no site.");
        }

        if (await gate.RemoveRefusedFilesAsync(new MediaAssetId(message.AssetId), cancellationToken))
        {
            LogRemoved(logger, delivery.MessageId, message.AssetId);
        }
        else
        {
            LogNotRefused(logger, delivery.MessageId, message.AssetId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "File removal {MessageId}: refused photo {AssetId}'s files were removed.")]
    private static partial void LogRemoved(ILogger logger, Guid messageId, Guid assetId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "File removal {MessageId}: photo {AssetId} is not a refused photo of this site; nothing was removed.")]
    private static partial void LogNotRefused(ILogger logger, Guid messageId, Guid assetId);
}
