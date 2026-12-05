namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// The blob containers the Media module keeps photos in (MED-001, MED-002), each private. The AppHost declares them locally
/// and the Terraform in Azure; a test reads both against these names.
/// </summary>
internal static class MediaStorage
{
    /// <summary>
    /// Uploads waiting for their scan (PP6.2). Nothing here is ever served or kept for good, and it is the one container the
    /// malware scan looks in (PP6.3): the Terraform excludes every other container from Defender's scanning.
    /// </summary>
    public const string StagingContainer = "media-staging";

    /// <summary>
    /// Originals the scan has passed (PP6.3), each the bytes exactly as uploaded under <see cref="MediaAsset.OriginalBlobName"/>,
    /// written once and never replaced. Private and never served: what readers are sent is made from them (PP6.5).
    /// </summary>
    public const string OriginalsContainer = "media-originals";

    /// <summary>
    /// Each original read once into its normalized copy (PP6.4): upright, in sRGB, with no metadata at all, a JPEG - or a PNG
    /// when the photo has transparency - under <see cref="MediaAsset.OriginalBlobName"/>, written once and never replaced.
    /// Private and never served: what readers are sent is made from it (PP6.5).
    /// </summary>
    public const string NormalizedContainer = "media-normalized";

    /// <summary>
    /// What readers are sent (PP6.5): every width and format a photo is offered at, plus its pin, under
    /// <see cref="Business.MediaDerivatives.BlobName"/> - the site's id, a folder its own bytes settled, and the file's name
    /// - written once and never replaced. Made from the normalized copies, never the originals, so no original's metadata
    /// can reach a reader. Private until the edge has a route to it (open item O-04), and kept with the type and the long
    /// lifetime it will be served with.
    /// </summary>
    public const string PublicContainer = "media-public";

    /// <summary>
    /// How long a file may wait in staging before the store removes it by its own rule (Terraform's lifecycle policy): a week,
    /// far longer than any scan takes. A photo whose file is gone by the time it is scanned is refused (PP6.3).
    /// </summary>
    public const int StagingRetentionDays = 7;
}
