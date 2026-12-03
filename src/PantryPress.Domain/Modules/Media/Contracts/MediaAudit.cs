using PantryPress.Domain.Managers.Audit;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// The Media module's audited actions (PP1.11, OPS-006), each recorded with the change it describes and the site it happened
/// on. The codes are stable: the operator console reads them.
/// </summary>
public static class MediaAudit
{
    /// <summary>
    /// The malware scan found something in an uploaded file, and the photo was refused for good (PSEC-006; PP6.3). Recorded by
    /// PantryPress itself, on the photo, with the site it was uploaded to. Who uploaded it is on the photo's row, and the
    /// scan's own finding is in Defender for Cloud's alert: the entry names neither.
    /// </summary>
    public const string MalwareFound = "media.malware-found";

    /// <summary>The target kind for a photo.</summary>
    public const string TargetKind = "media-asset";

    public static AuditTarget Target(MediaAssetId asset) => new(TargetKind, asset.Value.ToString("D"));

    /// <summary>The scan refusing a photo as malware.</summary>
    public static AuditEvent Malware(MediaAssetId asset) => new(MalwareFound, AuditActor.System, Target(asset));
}
