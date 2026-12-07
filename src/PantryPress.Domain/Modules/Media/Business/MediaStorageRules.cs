using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// What a site's photo library uses of its storage, and whether another photo fits (MED-005; PP6.8, owner-approved). Pure.
/// <para>
/// Only originals count, by the size each row settled when it was made (<see cref="MediaAsset.SizeBytes"/>), and only while
/// the photo has, or will have, a file: <see cref="MediaStatus.Staged"/>, <see cref="MediaStatus.Accepted"/>, and
/// <see cref="MediaStatus.Ready"/>. A <see cref="MediaStatus.Rejected"/> photo's file is gone or going, so it counts for
/// nothing, and a deleted photo has no row. The normalized copy (PP6.4) and what readers are sent (PP6.5) are PantryPress's
/// own working files, made once per photo and priced into the original's allowance, so they never count.
/// </para>
/// </summary>
internal static class MediaStorageRules
{
    /// <summary>The statuses whose originals count, in the order <see cref="MediaStatus"/> lists them.</summary>
    public static readonly IReadOnlyList<MediaStatus> CountedStatuses =
        [.. Enum.GetValues<MediaStatus>().Where(Counts)];

    /// <summary>Whether a photo of <paramref name="status"/> counts against its site's storage.</summary>
    public static bool Counts(MediaStatus status) => status != MediaStatus.Rejected;

    /// <summary>
    /// Whether an upload may be read at all (PP6.8): one that declared its size fits by that size, and one that declared none
    /// needs room for at least a byte, so a full library reads nothing of it. Never the last word - the save counts again
    /// with the bytes really read.
    /// </summary>
    public static bool FitsBeforeReading(long usedBytes, long? declaredBytes, long limitBytes) =>
        Fits(usedBytes, declaredBytes ?? 1, limitBytes);

    /// <summary>
    /// Whether <paramref name="sizeBytes"/> more fits beside <paramref name="usedBytes"/> within <paramref name="limitBytes"/>:
    /// a photo that takes the library exactly to its limit fits. A library already past it - kept through a smaller allowance
    /// (BILL-004) - fits nothing, and nothing in it is touched. Never overflows, whatever the numbers.
    /// </summary>
    public static bool Fits(long usedBytes, long sizeBytes, long limitBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(usedBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitBytes);
        return usedBytes <= limitBytes && sizeBytes <= limitBytes - usedBytes;
    }
}
