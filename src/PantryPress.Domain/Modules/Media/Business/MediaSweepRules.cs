namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>One file kept for readers, as a listing gives it (PP6.7): its name in its folder, and when it was written.</summary>
internal sealed record KeptFile(string Name, DateTimeOffset KeptAt);

/// <summary>One of a photo's folders of files readers are sent, as the sweep found it (PP6.7).</summary>
/// <param name="Folder">Its name, a digest settled by its photo and its specification (<see cref="MediaDerivatives"/>).</param>
/// <param name="Current">Whether today's specification names it; every other is an earlier one's.</param>
/// <param name="Files">What is kept in it.</param>
internal sealed record SweptFolder(string Folder, bool Current, IReadOnlyList<KeptFile> Files);

/// <summary>Where the photo a sweep looks at stands (PP6.7).</summary>
internal enum SweptPhotoState
{
    /// <summary>No row of its id on the site: deleted, so nothing of it is anyone's.</summary>
    Gone,

    /// <summary>Refused for good: it owes readers nothing.</summary>
    Refused,

    /// <summary>Staged or accepted: no files are owed yet, and none are swept.</summary>
    NotReady,

    /// <summary>Ready: its current plan's files are kept, and only what the plan no longer names is swept.</summary>
    Ready,
}

/// <summary>What a sweep looks at for one photo (PP6.7).</summary>
/// <param name="Plan">For a ready photo, the names its current plan makes (<see cref="MediaDerivatives.Plan"/>); otherwise none.</param>
/// <param name="LastMoved">For a ready photo, when its focal point last moved, or the latest time it can have.</param>
internal sealed record SweepInput(
    DateTimeOffset Now,
    TimeSpan Grace,
    SweptPhotoState State,
    IReadOnlySet<string> Plan,
    DateTimeOffset? LastMoved,
    IReadOnlyList<SweptFolder> Folders);

/// <summary>One file a sweep removes.</summary>
internal sealed record SweptFile(string Folder, string Name);

/// <summary>What one sweep removes, and when to look again for what was not yet due (none when nothing waits).</summary>
internal sealed record SweepDecision(IReadOnlyList<SweptFile> Remove, DateTimeOffset? LookAgainAt);

/// <summary>
/// What the sweep removes of one photo's files readers are sent (MED-004; PP6.7), pure. A file is removed only when no plan
/// names it and the grace period has passed since it became unused - never earlier, so a page built before a move, a delete,
/// or a new specification keeps every file it names for at least that long:
/// <list type="bullet">
/// <item>A photo gone or refused: every file of every folder, each once the grace has passed since it was written - after
/// which it cannot have become unused any later than its photo's end, which the message staging this sweep already
/// waited the grace for.</item>
/// <item>A ready photo: in today's folder, a file its plan no longer names - a pin a moved focal point left - once the grace
/// has passed since both its writing and the point's last move. In an earlier specification's folder, every file, once
/// today's folder holds the whole plan and the grace has passed since the last of it was written, which is when pages could
/// begin to name today's files instead.</item>
/// <item>A photo not ready yet: nothing.</item>
/// </list>
/// What is not yet due is looked at again at the earliest moment any of it is. An earlier folder beside an unfinished today's is
/// left, and not looked at again: a new specification owes a backfill that stages every ready photo's making and a sweep held
/// past it (recorded at PP6.7; nothing stages one while the first specification is today's).
/// </summary>
internal static class MediaSweepRules
{
    public static SweepDecision Decide(SweepInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThan(input.Grace, TimeSpan.Zero);
        var remove = new List<SweptFile>();
        DateTimeOffset? lookAgain = null;

        void Consider(SweptFolder folder, KeptFile file, DateTimeOffset unusedSince)
        {
            var due = unusedSince + input.Grace;
            if (due <= input.Now)
            {
                remove.Add(new SweptFile(folder.Folder, file.Name));
            }
            else if (lookAgain is null || due < lookAgain)
            {
                lookAgain = due;
            }
        }

        switch (input.State)
        {
            case SweptPhotoState.Gone or SweptPhotoState.Refused:
                foreach (var folder in input.Folders)
                {
                    foreach (var file in folder.Files)
                    {
                        Consider(folder, file, file.KeptAt);
                    }
                }

                break;

            case SweptPhotoState.Ready:
                var lastMoved = input.LastMoved
                    ?? throw new ArgumentException("A ready photo's sweep needs when its focal point last moved.", nameof(input));
                var current = input.Folders.Where(f => f.Current).ToList();
                if (current.Count != 1)
                {
                    throw new ArgumentException("A ready photo has exactly one current folder.", nameof(input));
                }

                foreach (var file in current[0].Files.Where(f => !input.Plan.Contains(f.Name)))
                {
                    Consider(current[0], file, Later(file.KeptAt, lastMoved));
                }

                // An earlier specification's files stay until today's are all there, and for the grace after the last of them.
                var planned = current[0].Files.Where(f => input.Plan.Contains(f.Name)).ToList();
                if (input.Plan.Count > 0 && planned.Count == input.Plan.Count)
                {
                    var complete = planned.Max(f => f.KeptAt);
                    foreach (var folder in input.Folders.Where(f => !f.Current))
                    {
                        foreach (var file in folder.Files)
                        {
                            Consider(folder, file, Later(file.KeptAt, complete));
                        }
                    }
                }

                break;

            case SweptPhotoState.NotReady:
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(input), input.State, null);
        }

        return new SweepDecision(
            [.. remove.OrderBy(f => f.Folder, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal)],
            lookAgain);
    }

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;
}
