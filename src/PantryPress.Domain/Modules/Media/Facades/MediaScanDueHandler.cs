using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Looks for an uploaded photo's malware scan, from the outbox, in the Worker (MED-001, PSEC-006; PP6.3). The delivery's scope
/// has already entered the site the upload was saved under, so the photo is read through the site filter and its file is
/// named from that site and its id. Idempotent without a record of its own: the gate acts only on a staged photo, and its
/// decision moves the photo off staged in the same commit. A scan not finished yet is retried with the outbox's backoff, by
/// throwing <see cref="MediaScanPendingException"/>, until it finishes or the photo has waited long enough to be refused.
/// </summary>
internal sealed partial class MediaScanDueHandler(
    MediaScanFacade gate,
    IOptions<OutboxOptions> outboxOptions,
    ILogger<MediaScanDueHandler> logger) : IOutboxHandler<MediaScanDueMessage>
{
    public async Task HandleAsync(MediaScanDueMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);

        // A site message always carries its site; one without would read no photo at all, which retrying cannot change.
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A photo's scan carries no site.");
        }

        var asset = new MediaAssetId(message.AssetId);
        var outcome = await gate.CheckAsync(asset, OutboxRules.IsLastAttempt(delivery.Attempt, outboxOptions.Value), cancellationToken);
        switch (outcome.Step)
        {
            case MediaScanStep.Accepted:
                LogAccepted(logger, delivery.MessageId, message.AssetId);
                break;
            case MediaScanStep.Refused when outcome.Refusal == MediaScanRefusal.Malicious:
                LogMalware(logger, delivery.MessageId, message.AssetId);
                break;
            case MediaScanStep.Refused:
                LogRefused(logger, delivery.MessageId, message.AssetId, outcome.Refusal!.Value);
                break;
            case MediaScanStep.Waiting:
                LogWaiting(logger, delivery.MessageId, message.AssetId, delivery.Attempt);
                throw new MediaScanPendingException();
            default:
                LogNothingToDo(logger, delivery.MessageId, message.AssetId, outcome.Step);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Photo scan {MessageId}: photo {AssetId} was scanned clean and accepted.")]
    private static partial void LogAccepted(ILogger logger, Guid messageId, Guid assetId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Photo scan {MessageId}: malware was found in photo {AssetId}, which was refused and its files removed.")]
    private static partial void LogMalware(ILogger logger, Guid messageId, Guid assetId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Photo scan {MessageId}: photo {AssetId} was refused ({Refusal}).")]
    private static partial void LogRefused(ILogger logger, Guid messageId, Guid assetId, MediaScanRefusal refusal);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Photo scan {MessageId}: photo {AssetId} has no result yet on attempt {Attempt}; looking again later.")]
    private static partial void LogWaiting(ILogger logger, Guid messageId, Guid assetId, int attempt);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Photo scan {MessageId}: nothing to do for photo {AssetId} ({Step}).")]
    private static partial void LogNothingToDo(ILogger logger, Guid messageId, Guid assetId, MediaScanStep step);
}

/// <summary>
/// The malware scan has not answered yet (PP6.3): thrown by <see cref="MediaScanDueHandler"/> so the outbox looks again after
/// its backoff. Never let out anywhere else. The outbox stores only its type.
/// </summary>
internal sealed class MediaScanPendingException : Exception
{
    public MediaScanPendingException()
        : base("The photo's malware scan has not answered yet.")
    {
    }
}
