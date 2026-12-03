namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// How long the malware scan is waited for (MED-001, PSEC-006; PP6.3). Defender for Storage scans a staged file as soon as
/// its upload is committed and says so in "near real time", so the first look is a few seconds after the upload; after that
/// the outbox's own backoff spaces the looks out.
/// </summary>
internal static class MediaScanning
{
    /// <summary>
    /// How long after its upload a photo's scan is first looked for: long enough that most scans have finished, so an upload
    /// is rarely looked at twice.
    /// </summary>
    public static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long after its upload a photo with no result yet is still waited for. Past it - or at the outbox's last attempt,
    /// whichever comes first - it is refused as not checked, so it never waits for ever and the blogger can upload it again.
    /// With the outbox's default settings its jittered retries span roughly 50 minutes to an hour and three quarters, so
    /// either may come first; the last attempt refuses too, so a poisoned message never ends the wait.
    /// </summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromHours(1);
}
