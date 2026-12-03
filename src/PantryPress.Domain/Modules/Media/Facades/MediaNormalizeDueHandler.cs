using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Reads an accepted photo into its normalized copy, from the outbox, in the Worker (MED-001, MED-002; PP6.4). The delivery's
/// scope has already entered the site the acceptance was saved under, so the photo is read through the site filter and its
/// files are named from that site and its id. Idempotent without a record of its own: it acts only on an accepted photo, and
/// its decision moves the photo off accepted in the same commit. The store's own failure is retried with the outbox's backoff;
/// a store that never comes back poisons the message with the photo left accepted, never ready.
/// </summary>
internal sealed partial class MediaNormalizeDueHandler(
    MediaNormalizeFacade normalizer,
    ILogger<MediaNormalizeDueHandler> logger) : IOutboxHandler<MediaNormalizeDueMessage>
{
    public async Task HandleAsync(MediaNormalizeDueMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);

        // A site message always carries its site; one without would read no photo at all, which retrying cannot change.
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A photo's normalizing carries no site.");
        }

        var outcome = await normalizer.NormalizeAsync(new MediaAssetId(message.AssetId), cancellationToken);
        switch (outcome.Step)
        {
            case MediaNormalizeStep.Ready:
                LogReady(logger, delivery.MessageId, message.AssetId);
                break;
            case MediaNormalizeStep.Refused:
                LogRefused(logger, delivery.MessageId, message.AssetId, outcome.Refusal!.Value);
                break;
            default:
                LogNothingToDo(logger, delivery.MessageId, message.AssetId, outcome.Step);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Photo normalizing {MessageId}: photo {AssetId} was read and is ready.")]
    private static partial void LogReady(ILogger logger, Guid messageId, Guid assetId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Photo normalizing {MessageId}: photo {AssetId} was refused ({Refusal}).")]
    private static partial void LogRefused(ILogger logger, Guid messageId, Guid assetId, MediaNormalizeRefusal refusal);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Photo normalizing {MessageId}: nothing to do for photo {AssetId} ({Step}).")]
    private static partial void LogNothingToDo(ILogger logger, Guid messageId, Guid assetId, MediaNormalizeStep step);
}
