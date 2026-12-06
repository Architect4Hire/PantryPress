namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// What went wrong with a photo, kept on its row (PP6.6): why it was refused, or - for a ready photo - why nothing readers are
/// sent could be made of it. An operator reads the exact reason; a blogger is told one of a few plain ones
/// (<see cref="Contracts.MediaPhotoProblem"/>), never anything about malware beyond "not safe", nor about bytes or limits.
/// Stored as these numbers, so they never change; numbered from one, so a value nobody set is refused by the table.
/// </summary>
public enum MediaProblem
{
    /// <summary>The malware scan found something (PP6.3).</summary>
    Malicious = 1,

    /// <summary>The scan ended without saying the file is clean: it failed, skipped it, or answered something unknown (PP6.3).</summary>
    NotChecked = 2,

    /// <summary>No scan result came in time (PP6.3).</summary>
    ScanTimedOut = 3,

    /// <summary>The staged upload was gone before it could be scanned (PP6.3).</summary>
    StagedFileMissing = 4,

    /// <summary>The bytes found were not the ones uploaded: another size or another SHA-256 (PP6.3).</summary>
    NotTheUpload = 5,

    /// <summary>Not a photo of its type that can be read (PP6.4).</summary>
    Unreadable = 6,

    /// <summary>More pixels, or a longer side, than a photo may have (PP6.4).</summary>
    TooLarge = 7,

    /// <summary>Its original was gone before it could be read (PP6.4).</summary>
    OriginalMissing = 8,

    /// <summary>
    /// Ready, but its normalized copy is more bytes than may be read to make what readers are sent
    /// (<see cref="Contracts.MediaLimits.MaxNormalizedBytes"/>; PP6.5): the one an operator can act on.
    /// </summary>
    CopyTooLarge = 9,

    /// <summary>Ready, but its normalized copy is gone or cannot be used to make what readers are sent (PP6.5).</summary>
    CopyUnusable = 10,
}
