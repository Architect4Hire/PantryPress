using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Sweeps one photo's files readers are sent, from the outbox, in the Worker (MED-004; PP6.7). The delivery's scope has
/// already entered the site the message was staged under, so the photo is read through the site filter and its folders are
/// named from that site. Idempotent without a record of its own: it decides from what is there each time.
/// <para>
/// Every file it removes - or in dry run would - is logged with the photo's id and the file's name, and counted
/// (<see cref="MediaSweepMetrics"/>). To read a dry run's report: the Worker's logs for <c>Photo sweep</c> lines with
/// <c>would remove</c>, or the counter by its <c>action</c>. The store's own failure is retried with the outbox's backoff and
/// poisoned at the last attempt; nothing about a photo is changed by a sweep, so a poisoned one costs only storage.
/// </para>
/// </summary>
internal sealed partial class MediaSweepDueHandler(
    MediaSweepFacade sweep,
    MediaSweepMetrics metrics,
    ILogger<MediaSweepDueHandler> logger) : IOutboxHandler<MediaSweepDueMessage>
{
    /// <summary>A SHA-256 in hex: two characters a byte.</summary>
    private const int HashTextLength = 64;

    public async Task HandleAsync(MediaSweepDueMessage message, OutboxDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(delivery);

        // A site message always carries its site; one without would read no photo at all, which retrying cannot change.
        if (delivery.SiteId is null)
        {
            throw new OutboxPermanentFailureException("A photo's sweep carries no site.");
        }

        // Written by the save that staged it as lower-case hex; anything else names no folder this server made.
        if (message.ContentHash is not { Length: HashTextLength } text
            || !text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            throw new OutboxPermanentFailureException("A photo's sweep carries no hash.");
        }

        var outcome = await sweep.SweepAsync(new MediaAssetId(message.AssetId), Convert.FromHexString(text), cancellationToken);
        if (outcome.Step == MediaSweepStep.NotThisPhoto)
        {
            throw new OutboxPermanentFailureException($"Photo {message.AssetId} holds other bytes than its sweep names.");
        }

        foreach (var file in outcome.Files)
        {
            if (outcome.Removed)
            {
                LogRemoved(logger, delivery.MessageId, message.AssetId, file.Folder, file.Name);
            }
            else
            {
                LogWouldRemove(logger, delivery.MessageId, message.AssetId, file.Folder, file.Name);
            }
        }

        metrics.Swept(outcome.Files.Count, outcome.Removed);
        LogSwept(logger, delivery.MessageId, message.AssetId, outcome.State, outcome.Files.Count, outcome.LookAgainAt);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Photo sweep {MessageId}: removed {Folder}/{File} of photo {AssetId}.")]
    private static partial void LogRemoved(ILogger logger, Guid messageId, Guid assetId, string folder, string file);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Photo sweep {MessageId}: would remove {Folder}/{File} of photo {AssetId} (dry run; nothing was removed).")]
    private static partial void LogWouldRemove(ILogger logger, Guid messageId, Guid assetId, string folder, string file);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Photo sweep {MessageId}: photo {AssetId} ({State}), {Count} file(s) past the grace period; next look {LookAgainAt}.")]
    private static partial void LogSwept(
        ILogger logger,
        Guid messageId,
        Guid assetId,
        Business.SweptPhotoState state,
        int count,
        DateTimeOffset? lookAgainAt);
}

/// <summary>
/// The sweep's telemetry (PP6.7): files removed, and files a dry run would have removed, tagged with that alone - never a
/// site, a photo, or a name - so the counter's cardinality is two.
/// </summary>
internal sealed class MediaSweepMetrics
{
    public const string Name = "PantryPress.Media";

    private readonly Counter<long> _files;

    public MediaSweepMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        _files = meterFactory.Create(Name).CreateCounter<long>(
            "pantrypress.media.sweep.files",
            "{file}",
            "Files the photo sweep removed, or in dry run would have.");
    }

    public void Swept(int files, bool removed)
    {
        if (files > 0)
        {
            _files.Add(files, new KeyValuePair<string, object?>("action", removed ? "removed" : "would-remove"));
        }
    }
}
