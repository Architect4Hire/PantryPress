using Microsoft.Extensions.Options;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// Sweeps one photo's files readers are sent (MED-004; PP6.7), run by the Worker from the outbox on the site the message was
/// staged under. What goes is decided by <see cref="MediaSweepRules"/> from the photo's row as it now stands and one listing of
/// each of its folders; nothing a plan names is ever touched, and nothing inside the grace period.
/// <para>
/// In dry run (<see cref="MediaSweepOptions.Remove"/> false, the default everywhere) it decides exactly as it would and removes
/// nothing, so what it reports is what removing would do - and what it reported is looked at again a grace period on, so turning
/// removing on later still takes it. A file not yet due is looked at again when it is: the sweep stages itself for then, in a
/// commit that holds nothing of the store's. A delivery whose commit landed and whose completion was lost stages that look
/// twice; each look decides from what is there, so a second changes nothing but a row.
/// </para>
/// <para>
/// Every step is safe to repeat - a removal of a file already gone is no failure, and a second delivery decides again from
/// what is there - so two Workers sweeping one photo at once remove each file once between them. A file a making writes while
/// this looks is younger than the grace, or not in the listing at all, so it is kept. A focal point moved back to where it was
/// while this looked can make a pin it removed current again: the row is read once more after removing, and such a pin is made
/// again (<see cref="MediaDerivativesDueMessage"/>), as any missing file is.
/// </para>
/// </summary>
internal sealed class MediaSweepFacade(
    MediaSweepDataLayer data,
    IOutbox outbox,
    IClock clock,
    IOptions<MediaSweepOptions> options)
{
    /// <summary>Sweeps <paramref name="asset"/>, whose original was hashed <paramref name="contentHash"/>, on the entered site.</summary>
    public async Task<MediaSweepOutcome> SweepAsync(MediaAssetId asset, byte[] contentHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contentHash);
        var now = clock.UtcNow;

        // Through the site filter: another site's id - or one never made - is no photo here, so it reads as gone, and the
        // folders below are named from the entered site, where that photo has none.
        var row = await data.FindAsync(asset, cancellationToken);
        if (row is not null && !row.ContentHash.AsSpan().SequenceEqual(contentHash))
        {
            // The message names bytes this photo is not: it was staged for no photo of this id, which no retry can mend.
            return MediaSweepOutcome.NotThisPhoto;
        }

        var state = row switch
        {
            null => SweptPhotoState.Gone,
            { Status: MediaStatus.Rejected } => SweptPhotoState.Refused,
            { Status: MediaStatus.Ready } => SweptPhotoState.Ready,
            _ => SweptPhotoState.NotReady,
        };
        if (state == SweptPhotoState.NotReady)
        {
            return new MediaSweepOutcome(MediaSweepStep.Swept, state, [], Removed: false, LookAgainAt: null);
        }

        var folders = new List<SweptFolder>();
        foreach (var (folder, current) in data.FoldersFor(asset, contentHash))
        {
            folders.Add(new SweptFolder(folder, current, await data.ListKeptAsync(folder, now, cancellationToken)));
        }

        // A point that has never moved since PP6.7 has no date; the row's last change is no earlier than any move.
        var ready = state == SweptPhotoState.Ready;
        var decision = MediaSweepRules.Decide(new SweepInput(
            now,
            MediaSweep.GracePeriod,
            state,
            ready ? PlanOf(row!) : new HashSet<string>(),
            ready ? row!.FocalMovedAt ?? row.UpdatedAt : null,
            folders));

        var remove = options.Value.Remove;

        // In dry run nothing due is removed, so it is looked at again a grace period on: once an operator turns removing on,
        // what the dry run reported goes within a week, and nothing a dry run saw is left for good.
        var lookAgainAt = decision.LookAgainAt;
        if (!remove && decision.Remove.Count > 0)
        {
            var next = now + MediaSweep.GracePeriod;
            lookAgainAt = lookAgainAt is { } due && due < next ? due : next;
        }

        if (remove)
        {
            foreach (var file in decision.Remove)
            {
                await data.RemoveAsync(file.Folder, file.Name, cancellationToken);
            }
        }

        // Read again once anything is removed: a pin removed that the photo's plan names again - its point moved back while
        // this looked - is made again, and the making makes only what is missing.
        var remake = false;
        if (remove && state == SweptPhotoState.Ready && decision.Remove.Count > 0
            && await data.FindAsync(asset, cancellationToken) is { Status: MediaStatus.Ready } again)
        {
            var current = folders.Single(f => f.Current).Folder;
            var plan = PlanOf(again);
            remake = decision.Remove.Any(file => file.Folder == current && plan.Contains(file.Name));
        }

        if (remake || lookAgainAt is not null)
        {
            var hash = Convert.ToHexStringLower(contentHash);
            await data.RunAsync(
                _ =>
                {
                    if (remake)
                    {
                        outbox.Enqueue(new MediaDerivativesDueMessage(asset.Value), SiteScope.Current);
                    }

                    if (lookAgainAt is { } at)
                    {
                        outbox.Enqueue(new MediaSweepDueMessage(asset.Value, hash), SiteScope.Current, at);
                    }

                    return Task.CompletedTask;
                },
                cancellationToken);
        }

        return new MediaSweepOutcome(MediaSweepStep.Swept, state, decision.Remove, remove, lookAgainAt, remake);
    }

    /// <summary>The names a ready photo's current plan makes: what its size and focal point owe readers now.</summary>
    private static HashSet<string> PlanOf(MediaAsset row) =>
        MediaDerivatives.Plan(row.Width!.Value, row.Height!.Value, row.FocalX, row.FocalY)
            .Select(variant => variant.Name)
            .ToHashSet(StringComparer.Ordinal);
}

/// <summary>What one delivery's sweep came to (PP6.7).</summary>
internal enum MediaSweepStep
{
    /// <summary>Decided: <see cref="MediaSweepOutcome.Files"/> are what it removed, or in dry run would have.</summary>
    Swept,

    /// <summary>The photo of that id holds other bytes than the message names: staged for no photo here. Nothing was done.</summary>
    NotThisPhoto,
}

/// <summary>What a sweep decided, and did.</summary>
/// <param name="Files">The files no plan names whose grace has passed: removed when <paramref name="Removed"/>, else only reported.</param>
/// <param name="Removed">Whether they were removed, or this was a dry run.</param>
/// <param name="LookAgainAt">When the sweep looks again for files not yet due, or none.</param>
/// <param name="Remade">Whether a making was staged for a pin removed that the photo's plan names again.</param>
internal sealed record MediaSweepOutcome(
    MediaSweepStep Step,
    SweptPhotoState State,
    IReadOnlyList<SweptFile> Files,
    bool Removed,
    DateTimeOffset? LookAgainAt,
    bool Remade = false)
{
    public static MediaSweepOutcome NotThisPhoto { get; } =
        new(MediaSweepStep.NotThisPhoto, SweptPhotoState.NotReady, [], Removed: false, LookAgainAt: null);
}
