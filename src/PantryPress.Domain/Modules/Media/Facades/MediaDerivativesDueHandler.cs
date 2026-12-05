using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Makes the files readers are sent of a ready photo, from the outbox, in the Worker (MED-002, RND-006; PP6.5). The
/// delivery's scope has already entered the site the photo was made ready under, so the photo is read through the site
/// filter and its files are named from that site and its own bytes. Idempotent without a record of its own: it makes only
/// what is missing, and a file is written only where nothing is.
/// <para>
/// The store's own failure, and the image library's own, are retried with the outbox's backoff and poisoned at the last
/// attempt, with the photo left ready - a host that cannot make files takes no photo away. A normalized copy that is gone or
/// will not read is poisoned at once, because no retry can mend it; the photo is still left ready, because readers may
/// already be seeing it and the fault is not its own.
/// </para>
/// </summary>
internal sealed partial class MediaDerivativesDueHandler(
    MediaDerivativesFacade derivatives,
    ILogger<MediaDerivativesDueHandler> logger) : IOutboxHandler<MediaDerivativesDueMessage>
{
    public async Task HandleAsync(
        MediaDerivativesDueMessage message,
        OutboxDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);

        // A site message always carries its site; one without would read no photo at all, which retrying cannot change.
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A photo's derivatives carry no site.");
        }

        var outcome = await derivatives.BuildAsync(new MediaAssetId(message.AssetId), cancellationToken);
        switch (outcome.Step)
        {
            case MediaDerivativesStep.Built:
                LogBuilt(logger, delivery.MessageId, message.AssetId, outcome.Made);
                break;
            case MediaDerivativesStep.CopyUnusable:
                LogCopyUnusable(logger, delivery.MessageId, message.AssetId, outcome.Trouble!.Value);
                throw new OutboxPermanentFailureException(
                    $"Photo {message.AssetId}'s normalized copy cannot be used ({outcome.Trouble!.Value}).");
            default:
                LogNothingToDo(logger, delivery.MessageId, message.AssetId, outcome.Step);
                break;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Photo derivatives {MessageId}: photo {AssetId} has everything it owes ({Made} made now).")]
    private static partial void LogBuilt(ILogger logger, Guid messageId, Guid assetId, int made);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Photo derivatives {MessageId}: photo {AssetId} is ready but its normalized copy cannot be used ({Trouble}); it is left ready for an operator.")]
    private static partial void LogCopyUnusable(ILogger logger, Guid messageId, Guid assetId, MediaDerivativeTrouble trouble);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Photo derivatives {MessageId}: nothing to do for photo {AssetId} ({Step}).")]
    private static partial void LogNothingToDo(ILogger logger, Guid messageId, Guid assetId, MediaDerivativesStep step);
}
