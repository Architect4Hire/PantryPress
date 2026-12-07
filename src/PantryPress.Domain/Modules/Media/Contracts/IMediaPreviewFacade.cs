using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// A photo as its blogger sees it in the library (MED-003; PP6.9a): one of the files already made for readers (PP6.5), read
/// for the site's own members while nothing serves those files to readers (open item O-04), so the library and the picker
/// show the photo and its focal point can be set by looking at it. Works on the site the route's policy entered and takes
/// none (tenancy.md rule 4): an id of another site, or of nothing, is <see cref="MediaErrors.PhotoNotFound"/> alike.
/// </summary>
public interface IMediaPreviewFacade
{
    /// <summary>
    /// Opens the photo's preview: a JPEG of about <c>640</c> pixels wide, or the photo's own width when it is narrower. Refuses
    /// a photo that is not there (<see cref="MediaErrors.PhotoNotFound"/>), one with nothing to show yet - not ready, or ready
    /// with its files not made, or never made (<see cref="MediaErrors.PhotoPreviewNotReady"/>) - and a store that cannot be
    /// read just now (<see cref="MediaErrors.PhotoPreviewUnavailable"/>). The caller disposes what it is given.
    /// <para>
    /// Every refusal is decided first, on every call, so a browser's own copy is never shown again without the photo still
    /// being the site's and ready, and the caller still a member. Only then, when <paramref name="known"/> holds the preview's
    /// <see cref="MediaPreview.Tag"/>, nothing is opened and the answer has no <see cref="MediaPreview.Content"/>: the copy
    /// the caller already holds is the file.
    /// </para>
    /// </summary>
    /// <param name="known">The tags the caller already holds a copy for (a request's <c>If-None-Match</c>), unquoted.</param>
    Task<Result<MediaPreview>> OpenPreviewAsync(
        MediaAssetId photo,
        IReadOnlyCollection<string> known,
        CancellationToken cancellationToken);
}

/// <summary>
/// A photo's preview (PP6.9a): its bytes, read once, what they are, and the tag that names them. The same file for as long as
/// the photo is the same - a focal point moved changes a crop, never this - so its tag never changes and a browser may keep
/// it, asking each time whether it still may show it.
/// </summary>
/// <param name="Content">The file, from its start, which the caller disposes; none when the caller already holds it.</param>
/// <param name="ContentType">What the file is served as: always <see cref="Jpeg"/> today.</param>
/// <param name="Tag">
/// What names this file and no other, unquoted: settled from the photo's folder and the file's name, never its bytes, so it is
/// known without opening the file.
/// </param>
public sealed record MediaPreview(Stream? Content, string ContentType, string Tag)
{
    /// <summary>The type every preview is: the fallback every browser reads.</summary>
    public const string Jpeg = "image/jpeg";
}
