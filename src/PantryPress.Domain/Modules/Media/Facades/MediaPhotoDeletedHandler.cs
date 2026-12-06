using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Removes a deleted photo's files, from the outbox, in the Worker (MED-004; PP6.6): the staged upload, any original and
/// normalized copy, and everything kept for readers, each named from the delivery's site, the photo's id, and its original's
/// hash. Only while no photo of that id is on the site; removing is safe to repeat, and a store that cannot be reached is
/// retried with the outbox's backoff.
/// </summary>
internal sealed partial class MediaPhotoDeletedHandler(
    MediaScanFacade gate,
    ILogger<MediaPhotoDeletedHandler> logger) : IOutboxHandler<MediaPhotoDeletedMessage>
{
    /// <summary>A SHA-256 in hex: two characters a byte.</summary>
    private const int HashTextLength = 64;

    public async Task HandleAsync(MediaPhotoDeletedMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A deleted photo's file removal carries no site.");
        }

        // Written by the delete as lower-case hex; anything else names no folder this server made, and a retry cannot mend it.
        if (message.ContentHash is not { Length: HashTextLength } text
            || !text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            throw new OutboxPermanentFailureException("A deleted photo's file removal carries no hash.");
        }

        if (await gate.RemoveDeletedFilesAsync(new MediaAssetId(message.AssetId), Convert.FromHexString(text), cancellationToken))
        {
            LogRemoved(logger, delivery.MessageId, message.AssetId);
        }
        else
        {
            LogStillThere(logger, delivery.MessageId, message.AssetId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "File removal {MessageId}: deleted photo {AssetId}'s files were removed.")]
    private static partial void LogRemoved(ILogger logger, Guid messageId, Guid assetId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "File removal {MessageId}: photo {AssetId} is still on this site; nothing was removed.")]
    private static partial void LogStillThere(ILogger logger, Guid messageId, Guid assetId);
}
