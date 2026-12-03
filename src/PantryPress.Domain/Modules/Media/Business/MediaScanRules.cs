namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>What the malware scan says of a staged file (MED-001, PSEC-006; PP6.3), in the module's own words.</summary>
internal enum MediaScanVerdictKind
{
    /// <summary>No result yet: the scan has not finished, or the file changed while it was being asked about.</summary>
    Pending,

    /// <summary>Scanned, and nothing was found.</summary>
    Clean,

    /// <summary>Scanned, and something was found.</summary>
    Malicious,

    /// <summary>
    /// The scan ended without saying the file is clean: it failed, timed out, skipped the file (the month's cap included), or
    /// said something this module does not know.
    /// </summary>
    NotChecked,

    /// <summary>There is no staged file to scan: staging's own rule removed it, or it was never there.</summary>
    FileMissing,
}

/// <summary>
/// The scan's result for one staged file. <paramref name="FileVersion"/> is the version of the file the result is about -
/// set exactly when it is <see cref="MediaScanVerdictKind.Clean"/> - so the bytes kept are the very ones that were scanned:
/// the copy reads that version or nothing. <paramref name="Detail"/> is a short fixed code for the logs, never anything from
/// the file or a person.
/// </summary>
internal sealed record MediaScanVerdict(MediaScanVerdictKind Kind, string? FileVersion = null, string? Detail = null)
{
    public static MediaScanVerdict Pending { get; } = new(MediaScanVerdictKind.Pending);

    public static MediaScanVerdict Malicious { get; } = new(MediaScanVerdictKind.Malicious);

    public static MediaScanVerdict FileMissing { get; } = new(MediaScanVerdictKind.FileMissing);

    public static MediaScanVerdict Clean(string fileVersion) =>
        string.IsNullOrEmpty(fileVersion)
            ? throw new ArgumentException("A clean result names the version of the file it is about.", nameof(fileVersion))
            : new(MediaScanVerdictKind.Clean, fileVersion);

    public static MediaScanVerdict NotChecked(string detail) => new(MediaScanVerdictKind.NotChecked, Detail: detail);
}

/// <summary>Why the scan refused a photo (PP6.3). Refusal is final whichever it was: the blogger uploads it again.</summary>
internal enum MediaScanRefusal
{
    /// <summary>The scan found something.</summary>
    Malicious,

    /// <summary>The scan ended without saying the file is clean.</summary>
    NotChecked,

    /// <summary>No result came in time (<see cref="MediaScanning.WaitLimit"/>).</summary>
    TimedOut,

    /// <summary>The staged file was gone.</summary>
    FileMissing,

    /// <summary>The bytes found were not the ones uploaded: another size or another SHA-256 than the row settled.</summary>
    Differs,
}

/// <summary>
/// How the malware scan gate decides (MED-001, PSEC-006; PP6.3). It fails closed: only a clean result for the very file that
/// was uploaded lets a photo on, and anything else - found, failed, skipped, too late, gone, or different - refuses it.
/// </summary>
internal static class MediaScanRules
{
    /// <summary>The refusal a result is, or null for a result that refuses nothing by itself (clean, or not yet known).</summary>
    public static MediaScanRefusal? Refusal(MediaScanVerdictKind kind) => kind switch
    {
        MediaScanVerdictKind.Clean or MediaScanVerdictKind.Pending => null,
        MediaScanVerdictKind.Malicious => MediaScanRefusal.Malicious,
        MediaScanVerdictKind.FileMissing => MediaScanRefusal.FileMissing,

        // An unknown kind is no clean result either.
        _ => MediaScanRefusal.NotChecked,
    };

    /// <summary>
    /// Whether a photo with no result yet has been waited for long enough: <see cref="MediaScanning.WaitLimit"/> since it was
    /// uploaded, or the outbox's last attempt, whichever comes first - so its message is never poisoned while it still waits.
    /// </summary>
    public static bool StopsWaiting(DateTimeOffset uploadedAt, DateTimeOffset now, bool lastAttempt) =>
        lastAttempt || now - uploadedAt >= MediaScanning.WaitLimit;

    /// <summary>Whether the bytes found are exactly the ones uploaded: the size and the SHA-256 the row settled at upload.</summary>
    public static bool IsTheUploadedFile(long size, ReadOnlySpan<byte> sha256, long uploadedSize, ReadOnlySpan<byte> uploadedSha256) =>
        size == uploadedSize && sha256.SequenceEqual(uploadedSha256);
}
