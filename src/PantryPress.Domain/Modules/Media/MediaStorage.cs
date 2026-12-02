namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// The blob containers the Media module keeps photos in (MED-001, MED-002), each private. The AppHost declares them locally
/// and the Terraform in Azure; a test reads both against these names.
/// </summary>
internal static class MediaStorage
{
    /// <summary>Uploads waiting for their scan (PP6.2). Nothing here is ever served or kept for good.</summary>
    public const string StagingContainer = "media-staging";

    /// <summary>
    /// How long a file may wait in staging before the store removes it by its own rule (Terraform's lifecycle policy): a week,
    /// far longer than any scan takes. A photo whose file is gone by the time it is scanned is refused (PP6.3).
    /// </summary>
    public const int StagingRetentionDays = 7;
}
