using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// The malware scanning gate (MED-001, PSEC-006; PP6.3), run by the Worker from the outbox on the site the upload was saved
/// under. It fails closed: a photo moves from <see cref="MediaStatus.Staged"/> to <see cref="MediaStatus.Accepted"/> only on
/// a clean result for the very file that was uploaded, copied into the originals and found to be the same size and SHA-256
/// the upload settled; anything else refuses it for good (<see cref="MediaScanRules"/>).
/// <para>
/// No call to the store is made inside a database transaction (Template G): the result is read and the original kept first,
/// and only then is the decision saved, under the row's lock and its concurrency token, with the refusal's file removal and
/// audit entry in the same commit. Every step is safe to repeat - a second delivery finds the photo decided, or its own original already
/// kept and checks those bytes instead - so a crash anywhere costs a look, never a second effect.
/// </para>
/// <para>
/// Nothing here names a post, and the only lock taken is the photo row's own, alone, so PP6.1a's order - a post's lock
/// before a photo's - is never at stake.
/// </para>
/// </summary>
internal sealed class MediaScanFacade(MediaScanDataLayer data, IOutbox outbox, IAuditLog audit, IClock clock)
{
    /// <summary>
    /// Looks for the scan of <paramref name="asset"/> on the entered site and acts on it. <paramref name="lastAttempt"/> is
    /// the outbox's last delivery of the message, after which a photo still waiting would be poisoned rather than decided.
    /// </summary>
    public async Task<MediaScanOutcome> CheckAsync(MediaAssetId asset, bool lastAttempt, CancellationToken cancellationToken)
    {
        // Through the site filter: another site's id - or one never made - is no photo here, and nothing is read for it. A
        // photo's own message is staged with its row, so one found missing was deleted (PP6.6): an original an earlier
        // delivery kept just as it was deleted, and failed to take back out (below), is removed now. Its name follows from
        // the entered site and the id alone, so this reaches nothing of any other photo's or site's, and is safe to repeat.
        if (await data.FindAsync(asset, cancellationToken) is not { } row)
        {
            await data.RemoveOriginalAsync(asset, cancellationToken);
            return MediaScanOutcome.NotFound;
        }

        if (row.Status != MediaStatus.Staged)
        {
            // A refused photo keeps no original. One may be left by a delivery that kept it just as another refused the
            // photo, and failed to take it back out (below); removing is safe to repeat, so a redelivery finishes the job.
            if (row.Status == MediaStatus.Rejected)
            {
                await data.RemoveOriginalAsync(asset, cancellationToken);
            }

            return MediaScanOutcome.AlreadyDecided;
        }

        var verdict = await data.ReadVerdictAsync(asset, cancellationToken);
        if (MediaScanRules.Refusal(verdict.Kind) is { } refusal)
        {
            return await RefuseAsync(asset, refusal, cancellationToken);
        }

        if (verdict.Kind != MediaScanVerdictKind.Clean)
        {
            return await WaitAsync(row, lastAttempt, cancellationToken);
        }

        switch (await KeepOriginalAsync(row, verdict.FileVersion!, cancellationToken))
        {
            case KeptOriginal.Changed:
                return await WaitAsync(row, lastAttempt, cancellationToken);
            case KeptOriginal.Missing:
                return await RefuseAsync(asset, MediaScanRefusal.FileMissing, cancellationToken);
            case KeptOriginal.Kept:
                break;
            default:
                // Only bytes found to be the upload go on; anything else - other bytes, or an answer this switch does not
                // know - refuses.
                return await RefuseAsync(asset, MediaScanRefusal.Differs, cancellationToken);
        }

        // Under the row's lock: a delivery deciding the same photo at the same time waits, then sees this decision.
        var (accepted, standing) = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(asset, token) is not { } current)
                {
                    return (false, (MediaStatus?)null);
                }

                if (current.Status != MediaStatus.Staged)
                {
                    return (false, current.Status);
                }

                current.Accept();
                current.UpdatedAt = clock.UtcNow;

                // Read into its normalized copy next (PP6.4), if and only if this acceptance is saved.
                outbox.Enqueue(new MediaNormalizeDueMessage(asset.Value), SiteScope.Current);
                return (true, current.Status);
            },
            cancellationToken);

        if (!accepted && standing is MediaStatus.Rejected or null)
        {
            // Refused meanwhile by another delivery, or deleted (PP6.6): the original just kept is not to be kept either. A
            // removal that fails here is retried, and the redelivery finds the photo refused or gone and removes it then
            // (above). Only then: a photo accepted meanwhile may already be read and ready (PP6.4), and its original is the
            // one this delivery checked.
            await data.RemoveOriginalAsync(asset, cancellationToken);
            return MediaScanOutcome.AlreadyDecided;
        }

        // Accepted, here or by a delivery of the same look that got there first with the same bytes.
        await data.TidyStagedFileAsync(asset);
        return MediaScanOutcome.Accepted;
    }

    /// <summary>
    /// Removes a refused photo's files (PP6.3, PP6.4, PP6.5), from the message its refusal staged: only while it is still refused, which
    /// is for good, so a photo of another site or none at all has nothing removed. False when there was nothing to do.
    /// </summary>
    public async Task<bool> RemoveRefusedFilesAsync(MediaAssetId asset, CancellationToken cancellationToken)
    {
        if (await data.FindAsync(asset, cancellationToken) is not { Status: MediaStatus.Rejected } row)
        {
            return false;
        }

        await data.RemoveFilesAsync(row, cancellationToken);
        return true;
    }

    /// <summary>
    /// Removes a deleted photo's files (PP6.6), from the message its delete staged: only while no photo of that id is on the
    /// entered site, which once deleted is for good, since an id is never made twice. False when there was nothing to do.
    /// </summary>
    public async Task<bool> RemoveDeletedFilesAsync(MediaAssetId asset, byte[] contentHash, CancellationToken cancellationToken)
    {
        if (await data.FindAsync(asset, cancellationToken) is not null)
        {
            return false;
        }

        await data.RemoveFilesAsync(asset, contentHash, cancellationToken);
        return true;
    }

    /// <summary>
    /// Copies the staged file's scanned version into the originals, counted and hashed as it passes, and says whether what is
    /// kept is exactly the upload. A file already kept there - by an earlier delivery that went no further - is read again
    /// and judged the same way, never replaced.
    /// </summary>
    private async Task<KeptOriginal> KeepOriginalAsync(MediaAsset row, string version, CancellationToken cancellationToken)
    {
        // Kept already by an earlier delivery that went no further: judged where it is, rather than streamed again only for
        // the store to refuse the second copy once all of it has gone up.
        if (await data.OpenOriginalAsync(row.Id, cancellationToken) is { } already)
        {
            return await JudgeKeptOriginalAsync(row, already, cancellationToken);
        }

        var staged = await data.OpenStagedAsync(row.Id, version, cancellationToken);
        if (staged.State != StagedOriginalState.Opened)
        {
            return staged.State == StagedOriginalState.Missing ? KeptOriginal.Missing : KeptOriginal.Changed;
        }

        await using var content = staged.Content!;
        await using var metered = new MeteredUpload(ReadOnlyMemory<byte>.Empty, content, MediaLimits.MaxUploadBytes);
        bool written;
        try
        {
            written = await data.KeepOriginalAsync(row.Id, metered, cancellationToken);
        }
        catch (Exception) when (metered.Exceeded)
        {
            // Larger than any photo may be, so not the one uploaded; nothing was kept.
            return KeptOriginal.Differs;
        }

        if (!written)
        {
            // Another delivery kept it in the meantime. Gone again by now means a refusal's removal got there first: the
            // next look finds the photo decided.
            return await data.OpenOriginalAsync(row.Id, cancellationToken) is { } kept
                ? await JudgeKeptOriginalAsync(row, kept, cancellationToken)
                : KeptOriginal.Changed;
        }

        return IsTheUpload(metered, row);
    }

    /// <summary>Whether the bytes read through <paramref name="metered"/> were exactly the photo's upload.</summary>
    private static KeptOriginal IsTheUpload(MeteredUpload metered, MediaAsset row) =>
        metered.Finished && MediaScanRules.IsTheUploadedFile(metered.BytesRead, metered.Sha256(), row.SizeBytes, row.ContentHash)
            ? KeptOriginal.Kept
            : KeptOriginal.Differs;

    /// <summary>Reads an original already kept to its end, counted and hashed, and says whether it is exactly the upload.</summary>
    private static async Task<KeptOriginal> JudgeKeptOriginalAsync(MediaAsset row, Stream kept, CancellationToken cancellationToken)
    {
        await using (kept)
        {
            await using var metered = new MeteredUpload(ReadOnlyMemory<byte>.Empty, kept, MediaLimits.MaxUploadBytes);
            try
            {
                await metered.CopyToAsync(Stream.Null, cancellationToken);
            }
            catch (Exception) when (metered.Exceeded)
            {
                return KeptOriginal.Differs;
            }

            return IsTheUpload(metered, row);
        }
    }

    /// <summary>No result yet: keep waiting, unless the photo has waited long enough, when it is refused as never checked.</summary>
    private Task<MediaScanOutcome> WaitAsync(MediaAsset row, bool lastAttempt, CancellationToken cancellationToken) =>
        MediaScanRules.StopsWaiting(row.CreatedAt, clock.UtcNow, lastAttempt)
            ? RefuseAsync(row.Id, MediaScanRefusal.TimedOut, cancellationToken)
            : Task.FromResult(MediaScanOutcome.Waiting);

    /// <summary>
    /// Refuses the photo for good, with its files' removal staged in the same commit - and, for malware, the audit entry -
    /// only while it is still staged: a photo decided meanwhile is left as it was decided.
    /// </summary>
    private async Task<MediaScanOutcome> RefuseAsync(MediaAssetId asset, MediaScanRefusal refusal, CancellationToken cancellationToken)
    {
        var refused = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(asset, token) is not { } row || row.Status != MediaStatus.Staged)
                {
                    return false;
                }

                row.Reject(MediaPhotoRules.ForScan(refusal));
                row.UpdatedAt = clock.UtcNow;
                outbox.Enqueue(new MediaFileRemovalMessage(asset.Value), SiteScope.Current);
                if (refusal == MediaScanRefusal.Malicious)
                {
                    audit.Record(MediaAudit.Malware(asset), SiteScope.Current);
                }

                return true;
            },
            cancellationToken);

        return refused ? MediaScanOutcome.Refused(refusal) : MediaScanOutcome.AlreadyDecided;
    }

    private enum KeptOriginal
    {
        /// <summary>No answer: never one a copy gives, and refused if it ever were.</summary>
        Unknown,
        Kept,
        Missing,
        Changed,
        Differs,
    }
}

/// <summary>What one look at a photo's scan came to (PP6.3).</summary>
internal enum MediaScanStep
{
    /// <summary>Clean, kept as the original, and accepted.</summary>
    Accepted,

    /// <summary>Refused for good; <see cref="MediaScanOutcome.Refusal"/> says why.</summary>
    Refused,

    /// <summary>No result yet, and still within the wait: the outbox looks again.</summary>
    Waiting,

    /// <summary>No such photo on the site the message was staged under.</summary>
    NotFound,

    /// <summary>Already accepted or refused, by an earlier delivery or another one at the same time.</summary>
    AlreadyDecided,
}

/// <summary>A look's step, and the refusal when it refused.</summary>
internal readonly record struct MediaScanOutcome(MediaScanStep Step, MediaScanRefusal? Refusal = null)
{
    public static MediaScanOutcome Accepted { get; } = new(MediaScanStep.Accepted);

    public static MediaScanOutcome Waiting { get; } = new(MediaScanStep.Waiting);

    public static MediaScanOutcome NotFound { get; } = new(MediaScanStep.NotFound);

    public static MediaScanOutcome AlreadyDecided { get; } = new(MediaScanStep.AlreadyDecided);

    public static MediaScanOutcome Refused(MediaScanRefusal refusal) => new(MediaScanStep.Refused, refusal);
}
