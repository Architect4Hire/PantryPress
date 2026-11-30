using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// Publishes a post whose time has come, from the outbox, in the Worker (PP5.16). The outbox held the message until its
/// time, claims it for one Worker, and retries it on failure, and the delivery's scope has already entered the site it was
/// staged under. Idempotent without a record of its own: the publish acts only while the post is still set for exactly this
/// time, and a publish moves it off it in the same commit, so a second delivery - or a late one after a cancel - does
/// nothing. A schedule stale or missed is logged and completes; it is never retried, since nothing a retry sees differs.
/// </summary>
internal sealed partial class PostScheduleDueHandler(
    IPostScheduledPublishing publishing,
    ILogger<PostScheduleDueHandler> logger) : IOutboxHandler<PostScheduleDueMessage>
{
    public async Task HandleAsync(PostScheduleDueMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);

        // A site message always carries its site; one without would read no post at all, which retrying cannot change.
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A scheduled publish carries no site.");
        }

        var outcome = await publishing.PublishDueAsync(message, cancellationToken);
        switch (outcome)
        {
            case ScheduledPublishOutcome.Published:
                LogPublished(logger, delivery.MessageId, message.PostId);
                break;
            case ScheduledPublishOutcome.Stale:
                LogStale(logger, delivery.MessageId, message.PostId);
                break;
            default:
                LogMissed(logger, delivery.MessageId, message.PostId, outcome);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Scheduled publish {MessageId} published post {PostId}.")]
    private static partial void LogPublished(ILogger logger, Guid messageId, Guid postId);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Scheduled publish {MessageId} for post {PostId} no longer stands (cancelled, moved, or published); nothing was done.")]
    private static partial void LogStale(ILogger logger, Guid messageId, Guid postId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Scheduled publish {MessageId} for post {PostId} was missed ({Outcome}); the post stays set for its passed time.")]
    private static partial void LogMissed(ILogger logger, Guid messageId, Guid postId, ScheduledPublishOutcome outcome);
}
