using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.ServiceDefaults.EdgeHardening;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// A site's photo library (MED-001; PP6.2). So far, uploading one: its bytes stream to private staging, where it waits for its
/// scan. Every member may upload, since an Author writes posts with photos too (SITE-010); the site comes from the route's
/// policy, never from the request (tenancy.md rule 4).
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class MediaController(IMediaUploadFacade uploads) : ApiControllerBase
{
    private const string Library = "sites/{" + SiteAuthorization.SlugRouteValue + "}/media";

    private const string Body =
        "The photo's own bytes, and nothing else: no form, no JSON. What the photo is - JPEG, PNG, WebP, or HEIC - is read "
        + "from its first bytes, whatever its name or Content-Type say. At most 20 MiB (20,971,520 bytes). Send fileName "
        + "once, as UTF-8, percent-encoded (encodeURIComponent): a plus sign is read as a space, and bytes that are not UTF-8 "
        + "become a replacement character.";

    private const string NotRepeatable =
        "Not safe to repeat: no Idempotency-Key is taken (one sent is ignored), and every upload that succeeds is another "
        + "photo, since a site may hold the same file twice. A retry after a lost answer makes a second photo. The photo starts "
        + "staged: it is not offered anywhere, and no route reads it, until its scan passes it. Its file's hash and where it "
        + "is kept are never answered.";

    private const string Invalid =
        "validation-failed: fileName is missing or only white space, longer than 255 characters, holds a slash or a "
        + "backslash (a folder, not a name), or holds a control character, a line break, a character that reverses the "
        + "text's direction, or half of a surrogate pair. Checked before any of the file is read.";

    private const string TooLarge =
        "photo-too-large: the photo is over 20 MiB (20,971,520 bytes) - its Content-Length says so, refused before any of it "
        + "is read, or it declared none and went past that while it was read. Nothing was kept. request-too-large: from "
        + "ApiService or the gateway, the declared Content-Length is over the route's whole body ceiling (22,020,096 bytes), "
        + "refused before anything reads it.";

    private const string StoreAway =
        "photo-storage-unavailable: the photo store could not take the photo just now. Nothing was kept; try again after "
        + "Retry-After.";

    private const string NotAPhoto =
        "photo-type-unsupported: the file's first bytes are not a JPEG, PNG, WebP, or HEIC photo (an AVIF, GIF, SVG, "
        + "document, archive, page, or program, or an empty or cut-short file). Nothing was kept.";

    /// <summary>
    /// Uploads a photo to the site's library, made by the caller. Send its bytes as the body and its file name in
    /// <c>fileName</c>.
    /// </summary>
    /// <param name="fileName">
    /// The file's name as the device called it, kept exactly, to tell photos apart: a name, never a path. Sent once, as UTF-8,
    /// percent-encoded (encodeURIComponent): a plus sign is read as a space, and bytes that are not UTF-8 become a replacement
    /// character.
    /// </param>
    [HttpPost(Library)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PhotoUpload)]
    [RequestSizeLimit(RequestLimits.PhotoUploadBodyBytes)]
    [BinaryBody(Body, "fileName")]
    [DisableFormBinding]
    [CreatedWithoutLocation]
    [EndpointDescription(NotRepeatable)]
    [ProducesResponseType<MediaUploaded>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = Invalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge, ApiProblems.ContentType, Description = TooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType, ApiProblems.ContentType, Description = NotAPhoto)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, ApiProblems.ContentType, Description = StoreAway)]
    public async Task<IActionResult> Upload([FromQuery] string? fileName, CancellationToken cancellationToken)
    {
        if (!User.TryGetAccountId(out var account))
        {
            return Challenge();
        }

        var result = await uploads.UploadAsync(
            account,
            new MediaUploadRequest(fileName, Request.ContentLength),
            Request.Body,
            cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : Failure(result.Error);
    }
}
