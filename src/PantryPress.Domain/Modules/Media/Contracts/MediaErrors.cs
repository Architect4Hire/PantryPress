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

    /// <summary>
    /// The photo would take the site's library past its storage allowance (MED-005; PP6.8): refused before any of it is read
    /// when the request said its size, or found when its row is saved, under the site's lock, with its file taken back out.
    /// Nothing was kept. Deleting photos makes room at once; a refused photo already counts for nothing.
    /// </summary>
    public static readonly Error StorageFull = new(
        ErrorKind.Conflict,
        "storage-full",
        "Your photo storage is full. Delete photos you no longer need to make room.");

    /// <summary>
    /// No such photo on this site (PP6.6): never made, deleted, or another site's, which are one answer, so an id says
    /// nothing about whose it is.
    /// </summary>
    public static readonly Error PhotoNotFound = new(
        ErrorKind.NotFound,
        "photo-not-found",
        "We couldn't find that photo. It may have been deleted.");

    /// <summary>
    /// An Author asked to change or delete a photo someone else uploaded (SITE-010; PP6.6). Answered only once the photo is
    /// found on the caller's own site, so it says nothing another member could not already read.
    /// </summary>
    public static readonly Error PhotoNotYours = new(
        ErrorKind.Forbidden,
        "photo-not-yours",
        "Only an editor or owner can change a photo someone else uploaded.");

    /// <summary>
    /// The photo is the site's, and there is nothing to show of it yet (PP6.9a): it is still being checked or prepared, it was
    /// refused, or it is ready and the files readers are sent were not made - not yet, or never (its <c>problem</c> says when
    /// that is so). Told only for a photo of this site, so it says nothing the library does not already.
    /// </summary>
    public static readonly Error PhotoPreviewNotReady = new(
        ErrorKind.NotFound,
        "photo-preview-not-ready",
        "This photo can't be shown.");

    /// <summary>
    /// The photo store could not be read just now (PP6.9a), so the photo's preview could not be shown. Nothing about the photo
    /// changed; trying again shortly is the remedy, so the answer says when.
    /// </summary>
    public static readonly Error PhotoPreviewUnavailable = new(
        ErrorKind.Unavailable,
        "photo-preview-unavailable",
        "We couldn't show this photo just now. Please try again in a moment.")
    {
        RetryAfter = TimeSpan.FromSeconds(30),
    };

    /// <summary>The photo was changed since the caller read it (PP6.6): nothing was saved, never last-write-wins.</summary>
    public static readonly Error PhotoChanged = new(
        ErrorKind.Conflict,
        "photo-changed",
        "This photo was changed just now, maybe in another tab. Reload it and try again.");

    /// <summary>The code of <see cref="PhotoInUse"/>, which is made anew for each answer.</summary>
    public const string PhotoInUseCode = "photo-in-use";

    /// <summary>
    /// <see cref="PhotoInUse"/> without its uses: the kind, code, and title every answer shares, held as a field so the
    /// problem-code catalogue reads it as it reads every other error.
    /// </summary>
    public static readonly Error PhotoInUseTemplate = new(
        ErrorKind.Conflict,
        PhotoInUseCode,
        "This photo is still used on your blog. Take it out of those places first, then delete it.");

    /// <summary>The problem document's member that lists where the photo is used.</summary>
    public const string UsesExtension = "uses";

    /// <summary>
    /// The photo is still named by something of the site's (MED-004; PP6.6), so it was not deleted; <paramref name="uses"/>
    /// says where, as the caller may be told of it.
    /// </summary>
    public static Error PhotoInUse(IReadOnlyList<PhotoUse> uses) => PhotoInUseTemplate with
    {
        Extensions = new Dictionary<string, object>(StringComparer.Ordinal) { [UsesExtension] = uses },
    };
}
