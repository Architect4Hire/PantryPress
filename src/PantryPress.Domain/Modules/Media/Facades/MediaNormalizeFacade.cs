using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Reads an accepted photo's original into its normalized copy and makes the photo ready (MED-001, MED-002; PP6.4), run by
/// the Worker from the outbox on the site its acceptance was saved under. It fails closed: a photo moves from
/// <see cref="MediaStatus.Accepted"/> to <see cref="MediaStatus.Ready"/> only once its normalized copy is kept, with the size
/// it is seen at; a photo that cannot be read, is larger than may be read, or has lost its original is refused for good, with
/// its files' removal staged in the same commit. A photo made ready stages the making of what readers are sent (PP6.5) in
/// that same commit.
/// <para>
/// No call to the store or the photo reader is made inside a database transaction (Template G): the copy is made and kept
/// first, and only then is the decision saved, under the row's lock. Every step is safe to repeat - a second delivery finds the
/// photo decided, or its copy already kept and reads its size from it - so a crash anywhere costs a reading, never a second
/// effect. Nothing here names a post, and the only lock taken is the photo row's own.
/// </para>
/// </summary>
internal sealed class MediaNormalizeFacade(MediaNormalizeDataLayer data, IOutbox outbox, IClock clock)
{
    /// <summary>Normalizes <paramref name="asset"/> on the entered site, if it is waiting to be.</summary>
    public async Task<MediaNormalizeOutcome> NormalizeAsync(MediaAssetId asset, CancellationToken cancellationToken)
    {
        // Through the site filter: another site's id - or one never made - is no photo here, and nothing is read for it. A
        // reading is staged by its photo's acceptance, so one found missing was deleted (PP6.6): a copy an earlier delivery
        // kept just as it was deleted, and failed to take back out (below), is removed now, by a name that follows from the
        // entered site and the id alone.
        if (await data.FindAsync(asset, cancellationToken) is not { } row)
        {
            await data.RemoveNormalizedAsync(asset, cancellationToken);
            return MediaNormalizeOutcome.NotFound;
        }

        switch (row.Status)
        {
            case MediaStatus.Ready:
                return MediaNormalizeOutcome.AlreadyDecided;
            case MediaStatus.Rejected:
                // A refused photo keeps no copy. One may be left by a delivery that kept it just as the photo was refused, and
                // failed to take it back out (below); removing is safe to repeat, so a redelivery finishes the job.
                await data.RemoveNormalizedAsync(asset, cancellationToken);
                return MediaNormalizeOutcome.AlreadyDecided;
            case MediaStatus.Accepted:
                break;
            default:
                // Staged: its acceptance stages this message, so none is ever delivered before it.
                return MediaNormalizeOutcome.NotAccepted;
        }

        var size = await KeptSizeAsync(asset, cancellationToken);
        if (size is null)
        {
            var read = await data.NormalizeOriginalAsync(asset, row.Type, cancellationToken);
            if (PhotoNormalizing.Refusal(read?.Step) is { } refusal)
            {
                return await RefuseAsync(asset, refusal, cancellationToken);
            }

            // No refusal is a photo read, with its copy and its size. One kept already, by a delivery at the same time, is from
            // the same original by the same reader: the same size.
            var normalized = read!;
            await data.KeepNormalizedAsync(asset, normalized.Content!, cancellationToken);
            size = normalized.Size!.Value;
        }

        var ready = size.Value;
        var (madeReady, standing) = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(asset, token) is not { } current)
                {
                    return (false, (MediaStatus?)null);
                }

                if (current.Status != MediaStatus.Accepted)
                {
                    return (false, current.Status);
                }

                current.MakeReady(ready.Width, ready.Height);
                current.UpdatedAt = clock.UtcNow;

                // Make what readers are sent next (PP6.5), if and only if this photo became usable.
                outbox.Enqueue(new MediaDerivativesDueMessage(asset.Value), SiteScope.Current);
                return (true, current.Status);
            },
            cancellationToken);

        if (madeReady)
        {
            return MediaNormalizeOutcome.Ready;
        }

        if (standing != MediaStatus.Ready)
        {
            // Refused or deleted meanwhile: the copy just kept is not to be kept either. A removal that fails here is retried,
            // and the redelivery finds the photo refused or gone and removes it then (above).
            await data.RemoveNormalizedAsync(asset, cancellationToken);
        }

        return MediaNormalizeOutcome.AlreadyDecided;
    }

    /// <summary>
    /// The size of a normalized copy an earlier delivery kept and went no further with, or null when none is kept. A file
    /// there that is not one - cut short, say - is removed, to be made again.
    /// </summary>
    private async Task<PhotoSize?> KeptSizeAsync(MediaAssetId asset, CancellationToken cancellationToken)
    {
        if (await data.ReadNormalizedHeaderAsync(asset, cancellationToken) is not { } header)
        {
            return null;
        }

        if (NormalizedHeader.Read(header) is { } size)
        {
            return size;
        }

        await data.RemoveNormalizedAsync(asset, cancellationToken);
        return null;
    }

    /// <summary>
    /// Refuses the photo for good, with its files' removal staged in the same commit, only while it is still accepted: a photo
    /// decided meanwhile is left as it was decided. Not audited: a photo that will not read is no security event.
    /// </summary>
    private async Task<MediaNormalizeOutcome> RefuseAsync(
        MediaAssetId asset,
        MediaNormalizeRefusal refusal,
        CancellationToken cancellationToken)
    {
        var refused = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(asset, token) is not { Status: MediaStatus.Accepted } row)
                {
                    return false;
                }

                row.Reject(MediaPhotoRules.ForReading(refusal));
                row.UpdatedAt = clock.UtcNow;
                outbox.Enqueue(new MediaFileRemovalMessage(asset.Value), SiteScope.Current);
                return true;
            },
            cancellationToken);

        return refused ? MediaNormalizeOutcome.Refused(refusal) : MediaNormalizeOutcome.AlreadyDecided;
    }
}

/// <summary>What one delivery's reading came to (PP6.4).</summary>
internal enum MediaNormalizeStep
{
    /// <summary>Its normalized copy is kept and the photo is ready.</summary>
    Ready,

    /// <summary>Refused for good; <see cref="MediaNormalizeOutcome.Refusal"/> says why.</summary>
    Refused,

    /// <summary>No such photo on the site the message was staged under.</summary>
    NotFound,

    /// <summary>Not accepted yet: never so for a message its acceptance staged.</summary>
    NotAccepted,

    /// <summary>Already ready or refused, by an earlier delivery or another at the same time.</summary>
    AlreadyDecided,
}

/// <summary>A reading's step, and the refusal when it refused.</summary>
internal readonly record struct MediaNormalizeOutcome(MediaNormalizeStep Step, MediaNormalizeRefusal? Refusal = null)
{
    public static MediaNormalizeOutcome Ready { get; } = new(MediaNormalizeStep.Ready);

    public static MediaNormalizeOutcome NotFound { get; } = new(MediaNormalizeStep.NotFound);

    public static MediaNormalizeOutcome NotAccepted { get; } = new(MediaNormalizeStep.NotAccepted);

    public static MediaNormalizeOutcome AlreadyDecided { get; } = new(MediaNormalizeStep.AlreadyDecided);

    public static MediaNormalizeOutcome Refused(MediaNormalizeRefusal refusal) => new(MediaNormalizeStep.Refused, refusal);
}
