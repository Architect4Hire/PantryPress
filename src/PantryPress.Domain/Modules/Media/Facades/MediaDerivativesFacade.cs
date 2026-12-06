using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Makes the files readers are sent of a ready photo (MED-002, RND-006; PP6.5), run by the Worker from the outbox on the
/// site the photo was made ready under. The photo was already found clean and readable (PP6.3, PP6.4), so nothing here can
/// make it more or less usable, and a store or a library that will not work is the host's trouble, never the photo's. The
/// one thing it writes to the row is whether the photo could be prepared for readers (PP6.6): a copy that cannot be used is
/// kept as the photo's problem, so the blogger is told, and a making that succeeds later clears it.
/// <para>
/// Every step is safe to repeat. What a photo owes follows from its size, its focal point, and its bytes
/// (<see cref="MediaDerivatives.Plan"/>); what is already there is one listing; and what is left is made and kept, each
/// under a name its own bytes settled, so a file kept twice is the same file and is left as it was. A crash anywhere costs
/// some encoding, never a second effect, and the next delivery makes only what is still missing.
/// </para>
/// <para>
/// A photo refused or deleted while its files were being made would keep files nothing removes, since its removal may have
/// run before they were kept (PP6.5's review): so once they are kept the row is read again, and a photo no longer ready has
/// them taken back out here. Its removal runs after the commit that refused or deleted it, so one of the two always sees the
/// files.
/// </para>
/// <para>
/// Nothing here names a post, and the only lock taken is the photo row's own, alone, so PP6.1a's order - a post's lock
/// before a photo's - is never at stake.
/// </para>
/// </summary>
internal sealed class MediaDerivativesFacade(MediaDerivativesDataLayer data, IClock clock)
{
    /// <summary>Makes whatever <paramref name="asset"/> still owes on the entered site.</summary>
    public async Task<MediaDerivativesOutcome> BuildAsync(MediaAssetId asset, CancellationToken cancellationToken)
    {
        // Through the site filter: another site's id - or one never made - is no photo here, and nothing is read for it.
        if (await data.FindAsync(asset, cancellationToken) is not { } row)
        {
            return MediaDerivativesOutcome.NotFound;
        }

        var folder = data.FolderFor(row);
        if (row.Status != MediaStatus.Ready)
        {
            if (row.Status == MediaStatus.Rejected)
            {
                // A refused photo keeps no files. Any left here were kept by a delivery that got there just as the photo was
                // refused; removing is safe to repeat, so this finishes the job its own refusal's removal began.
                await data.RemoveAllAsync(folder, cancellationToken);
                return MediaDerivativesOutcome.Refused;
            }

            // Staged, or accepted with no copy read yet (a poisoned reading): a photo no reader may be sent owes no files,
            // and the reading that makes it ready stages this again.
            return MediaDerivativesOutcome.NotReady;
        }

        // A ready photo has been seen, so its size is known; a focal point is always a whole thousandth.
        var size = new PhotoSize(row.Width!.Value, row.Height!.Value);
        var plan = MediaDerivatives.Plan(size.Width, size.Height, row.FocalX, row.FocalY);
        var kept = await data.KeptAsync(folder, cancellationToken);
        var missing = plan.Where(variant => !kept.Contains(variant.Name)).ToList();
        if (missing.Count == 0)
        {
            await MarkPreparedAsync(row, row, cancellationToken);
            return MediaDerivativesOutcome.Built(0);
        }

        var rendering = await data.RenderAsync(asset, size, missing, cancellationToken);
        if (rendering is null)
        {
            // A ready photo's copy was kept before it was made ready, so it can only have been taken away from under it: an
            // operator's to look at, never this photo's fault and never a reason to take a photo readers may be seeing away.
            return await UnusableAsync(asset, MediaDerivativeTrouble.CopyMissing, cancellationToken);
        }

        if (rendering.Step != PhotoRenderStep.Rendered)
        {
            return await UnusableAsync(
                asset,
                rendering.Step switch
                {
                    PhotoRenderStep.TooManyPixels => MediaDerivativeTrouble.CopyTooManyPixels,
                    PhotoRenderStep.TooManyBytes => MediaDerivativeTrouble.CopyTooManyBytes,
                    PhotoRenderStep.NotTheSizeRecorded => MediaDerivativeTrouble.CopyNotTheSizeRecorded,
                    _ => MediaDerivativeTrouble.CopyUnreadable,
                },
                cancellationToken);
        }

        var written = 0;
        foreach (var made in rendering.Variants!)
        {
            if (await data.KeepAsync(folder, made, cancellationToken))
            {
                written++;
            }
        }

        // Read again once the files are kept: a photo refused or deleted meanwhile keeps none of them (above).
        switch (await data.FindAsync(asset, cancellationToken))
        {
            case null:
                await data.RemoveAllAsync(folder, cancellationToken);
                return MediaDerivativesOutcome.NotFound;
            case { Status: not MediaStatus.Ready }:
                await data.RemoveAllAsync(folder, cancellationToken);
                return MediaDerivativesOutcome.Refused;
            case { } now:
                await MarkPreparedAsync(now, row, cancellationToken);
                return MediaDerivativesOutcome.Built(written);
        }
    }

    /// <summary>
    /// A ready photo's copy cannot be used: kept as its problem (PP6.6), so the blogger is told it was not prepared, and only
    /// while it is still ready. The photo stays ready; the outcome still reports it, for an operator. A photo deleted or
    /// refused meanwhile - whose copy its removal took, which is what the reading then found - is no broken copy: it owes
    /// nothing, and is reported as gone or refused rather than poisoning the message.
    /// </summary>
    private async Task<MediaDerivativesOutcome> UnusableAsync(
        MediaAssetId asset,
        MediaDerivativeTrouble trouble,
        CancellationToken cancellationToken)
    {
        var problem = trouble == MediaDerivativeTrouble.CopyTooManyBytes ? MediaProblem.CopyTooLarge : MediaProblem.CopyUnusable;
        var standing = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(asset, token) is not { } row)
                {
                    return (MediaStatus?)null;
                }

                if (row.Status == MediaStatus.Ready && row.Problem != problem)
                {
                    row.MarkNotPrepared(problem);
                    row.UpdatedAt = clock.UtcNow;
                }

                return row.Status;
            },
            cancellationToken);
        return standing switch
        {
            null => MediaDerivativesOutcome.NotFound,
            MediaStatus.Ready => MediaDerivativesOutcome.CopyUnusable(trouble),
            _ => MediaDerivativesOutcome.Refused,
        };
    }

    /// <summary>
    /// Everything a ready photo owes is kept: one that was told it was not prepared is told so no longer (PP6.6). Asks for no
    /// lock when nothing was the matter, which is nearly always. Only while its focal point is still the one this making
    /// planned from: a point moved meanwhile has a making of its own staged, which may yet find the copy unusable, and this
    /// one must not clear what that one finds.
    /// </summary>
    /// <param name="seen">The photo as last read, whose problem says whether anything is to be cleared.</param>
    /// <param name="planned">The photo as the making planned from, whose focal point it made the files for.</param>
    private async Task MarkPreparedAsync(MediaAsset seen, MediaAsset planned, CancellationToken cancellationToken)
    {
        if (seen.Problem is null)
        {
            return;
        }

        await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(seen.Id, token) is { Status: MediaStatus.Ready, Problem: not null } row
                    && row.FocalX == planned.FocalX
                    && row.FocalY == planned.FocalY)
                {
                    row.MarkPrepared();
                    row.UpdatedAt = clock.UtcNow;
                }

                return true;
            },
            cancellationToken);
    }
}

/// <summary>What one delivery's making came to (PP6.5).</summary>
internal enum MediaDerivativesStep
{
    /// <summary>Everything the photo owes is kept; <see cref="MediaDerivativesOutcome.Made"/> says how many this delivery wrote.</summary>
    Built,

    /// <summary>Not ready: no files are owed, and the reading that makes it ready stages this again.</summary>
    NotReady,

    /// <summary>Refused for good, so any files left for it were removed.</summary>
    Refused,

    /// <summary>No such photo on the site the message was staged under.</summary>
    NotFound,

    /// <summary>
    /// Its normalized copy is gone or will not read, which no retry can mend and which says nothing against the photo:
    /// <see cref="MediaDerivativesOutcome.Trouble"/> says which, for an operator.
    /// </summary>
    CopyUnusable,
}

/// <summary>What is the matter with a ready photo's normalized copy (PP6.5). For an operator: no blogger is told.</summary>
internal enum MediaDerivativeTrouble
{
    /// <summary>It is not kept any more, though the photo was made ready from it.</summary>
    CopyMissing,

    /// <summary>It is kept but is no longer a copy that can be read.</summary>
    CopyUnreadable,

    /// <summary>It claims more pixels than may be read, though it was within them when it was written.</summary>
    CopyTooManyPixels,

    /// <summary>
    /// It is more bytes than a copy may be read at - which a very large see-through photo's lossless copy can be. The one of
    /// these an operator can act on, so it is told apart from the others (<see cref="MediaLimits.MaxNormalizedBytes"/>).
    /// </summary>
    CopyTooManyBytes,

    /// <summary>It is not the size the photo is recorded at, so it cannot be the copy this photo was made ready from.</summary>
    CopyNotTheSizeRecorded,
}

/// <summary>A making's step, how many files it made, and what was the matter when the copy could not be used.</summary>
internal readonly record struct MediaDerivativesOutcome(
    MediaDerivativesStep Step,
    int Made = 0,
    MediaDerivativeTrouble? Trouble = null)
{
    public static MediaDerivativesOutcome NotReady { get; } = new(MediaDerivativesStep.NotReady);

    public static MediaDerivativesOutcome Refused { get; } = new(MediaDerivativesStep.Refused);

    public static MediaDerivativesOutcome NotFound { get; } = new(MediaDerivativesStep.NotFound);

    public static MediaDerivativesOutcome Built(int made) => new(MediaDerivativesStep.Built, made);

    public static MediaDerivativesOutcome CopyUnusable(MediaDerivativeTrouble trouble) =>
        new(MediaDerivativesStep.CopyUnusable, Trouble: trouble);
}
