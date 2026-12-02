using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>The Media module's expected failures. Codes are stable (api-contract.md); titles are what a blogger reads.</summary>
public static class MediaErrors
{
    /// <summary>
    /// The file's own first bytes are not a JPEG, PNG, WebP, or HEIC photo (MED-001; PP6.2), whatever its name or the
    /// request said. Nothing was kept.
    /// </summary>
    public static readonly Error PhotoTypeUnsupported = new(
        ErrorKind.UnsupportedContent,
        "photo-type-unsupported",
        "That file isn't a photo we can use. Upload a JPEG, PNG, WebP, or HEIC photo.");

    /// <summary>
    /// The photo is larger than <see cref="MediaLimits.MaxUploadBytes"/> (PP6.2): it said so (its declared size), and is
    /// refused before any of it is read, or it said nothing and went past the limit while it was read. Nothing was kept. A
    /// declared size past the route's whole body ceiling - a mebibyte higher - never reaches the facade: the edge's own
    /// <c>request-too-large</c> answers it.
    /// </summary>
    public static readonly Error PhotoTooLarge = new(
        ErrorKind.TooLarge,
        "photo-too-large",
        "That photo is too large. Upload one under 20 MB.");

    /// <summary>
    /// The photo store could not take the photo just now (PP6.2): unreachable, slow past its retries, or refusing. Nothing was
    /// kept, and trying again shortly is the remedy, so the answer says when.
    /// </summary>
    public static readonly Error PhotoStorageUnavailable = new(
        ErrorKind.Unavailable,
        "photo-storage-unavailable",
        "We couldn't save your photo just now. Please try again in a moment.")
    {
        RetryAfter = TimeSpan.FromSeconds(30),
    };
}
