namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// How far an uploaded photo has come (MED-001, PSEC-006; PP6.1). It fails closed: only <see cref="Ready"/> is a photo
/// anything may show, and a file starts where nothing but the scanner may read it. Stored as these numbers, so they never
/// change.
/// </summary>
public enum MediaStatus
{
    /// <summary>Uploaded to private staging (PP6.2) and not yet scanned: nothing decodes it, and no original is kept.</summary>
    Staged = 0,

    /// <summary>Scanned clean (PP6.3) and kept as the original, waiting to be read into its normalized copy (PP6.4).</summary>
    Accepted = 1,

    /// <summary>
    /// Read into its normalized copy - upright, in sRGB, with no metadata (PP6.4) - so its dimensions are known and it may be
    /// used. What readers are sent is made from that copy (PP6.5).
    /// </summary>
    Ready = 2,

    /// <summary>Refused: the scan did not pass it, or it could not be read as a photo. No original is kept.</summary>
    Rejected = 3,
}
