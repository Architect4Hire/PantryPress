using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.ServiceDefaults.EdgeHardening;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// A site's photo library (MED-001, MED-003, MED-004, MED-005; PP6.2, PP6.6, PP6.8, PP6.9a): uploading a photo, whose bytes
/// stream to private staging to wait for its scan, within the site's storage; the library a page at a time; how much storage
/// it uses; one photo; its picture; its words and focal point; and deleting one no post uses.
/// Every member uploads, lists, and reads, since an Author writes posts with photos too and may name any of the site's;
/// an Author changes and deletes only the photos they uploaded (SITE-010), which the facade decides. The site comes from the
/// route's policy, never from the request (tenancy.md rule 4), and a photo is named by its id within that site alone.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class MediaController(
    IMediaUploadFacade uploads,
    IMediaLibraryFacade library,
    IMediaStorageFacade storage,
    IMediaPreviewFacade previews)
    : ApiControllerBase
{
    private const string Library = "sites/{" + SiteAuthorization.SlugRouteValue + "}/media";

    // The id is a GUID, so no word of this surface's own beside it is ever read as one.
    private const string One = Library + "/{mediaId:guid}";

    private const string StorageUsage = Library + "/storage";

    private const string PreviewOf = One + "/preview";

    /// <summary>
    /// How a browser keeps a preview (PP6.9a): in its own cache alone, and never shown again without asking. Each showing comes
    /// back through the site's policy and the photo's status, so someone signed out, removed, or suspended, or a photo deleted
    /// or refused since, is never drawn from a copy; a copy still good is a 304 with no file read.
    /// </summary>
    private const string PreviewCaching = "private, no-cache";

    private const string PhotoIdDescription = "The photo's id, as id in an upload, the list, or the photo gives it.";

    private const string PhotoMissing =
        "photo-not-found: no photo on this site has that id - unknown, deleted, or another site's - one answer.";

    private const string NotYours =
        "photo-not-yours: an author may change or delete only the photos they uploaded; an editor or owner any. Told only "
        + "for a photo of this site.";

    private const string KeyInvalid = "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string KeyInUse = "idempotency-key-in-use: the first request with this key is still running.";

    private const string Body =
        "The photo's own bytes, and nothing else: no form, no JSON. What the photo is - JPEG, PNG, WebP, or HEIC - is read "
        + "from its first bytes, whatever its name or Content-Type say. At most 20 MiB (20,971,520 bytes). Send fileName "
        + "once, as UTF-8, percent-encoded (encodeURIComponent): a plus sign is read as a space, and bytes that are not UTF-8 "
        + "become a replacement character.";

    private const string NotRepeatable =
        "Not safe to repeat: no Idempotency-Key is taken (one sent is ignored), and every upload that succeeds is another "
        + "photo, since a site may hold the same file twice. A retry after a lost answer makes a second photo. The photo starts "
        + "staged. Its file's hash and where it is kept are never answered. Until its scan passes it, no post can use it: it "
        + "can be listed and read back - at the Location the answer gives - and only a ready photo may be named in a post.";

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

    private const string Full =
        "storage-full: the photo would take the site's photo storage past its limit (GET .../media/storage says how much is "
        + "used of how much). Refused before any of it is read when Content-Length says its size; otherwise found once it "
        + "has been read, counting every upload that finished first. Nothing was kept. Deleting photos makes room at once, "
        + "and a refused photo counts for nothing.";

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
    [EndpointDescription(NotRepeatable)]
    [ProducesResponseType<MediaUploaded>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = Invalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ApiProblems.ContentType, Description = Full)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge, ApiProblems.ContentType, Description = TooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType, ApiProblems.ContentType, Description = NotAPhoto)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, ApiProblems.ContentType, Description = StoreAway)]
    public async Task<IActionResult> Upload(string siteSlug, [FromQuery] string? fileName, CancellationToken cancellationToken)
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
        return CreatedOr(result, photo => Where(siteSlug, photo.Id));
    }

    /// <summary>
    /// The site's photos, most recently uploaded first, a page at a time: every photo, or those that have come one status
    /// far, and everyone's or the caller's own.
    /// </summary>
    [HttpGet(Library)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PhotoRead)]
    [EndpointDescription(
        "Every member sees every photo of the site, whoever uploaded it, since any member may use any of them in a post. A "
        + "photo uploaded while the list is being paged is at its top, so it is not on a later page; a photo deleted "
        + "meanwhile is simply not there. A cursor names a position in the list it came from and nothing else - not a site, "
        + "and not who may read it - so send the same status and mine with it. status=ready is the photos a post may use. "
        + "problem says what went wrong with a photo, when something did: unsafe, not-checked, unreadable, or too-large for "
        + "one that was refused - upload it again, or another - and not-prepared for one that is ready but could not be "
        + "prepared for readers. A photo refused before problems were kept has none.")]
    [ProducesResponseType<MediaPhotoPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: limit is not a whole number from 1 to 100; status is not exactly one of staged, "
            + "accepted, ready, or rejected (never a number or a list); mine is not true or false; or cursor is not one this "
            + "list wrote, or names a different list. errors names which.")]
    public Task<IActionResult> List(
        [FromQuery, Description("How many photos at most, 1 to 100. Missing means 50.")] int? limit,
        [FromQuery, Description("The nextCursor of the page before, as given, with the same filters; missing for the first page.")] string? cursor,
        [FromQuery, Description("Only the photos that have come this far: staged, accepted, ready, or rejected, by name. Missing for any.")] string? status,
        [FromQuery, Description("True for only the photos the caller uploaded; missing or false for the site's.")] bool? mine,
        CancellationToken cancellationToken) =>
        ForAccount(account => library.ListAsync(account, new ListMediaQuery(limit, cursor, status, mine), cancellationToken), OkOr);

    /// <summary>How much of its photo storage the site uses, and the most it may keep, in bytes.</summary>
    [HttpGet(StorageUsage)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PhotoRead)]
    [EndpointDescription(
        "usedBytes is the size of every photo the site keeps as it was uploaded - those still being checked or prepared "
        + "included, and a refused one not - which is what an upload is measured against; what PantryPress makes from a "
        + "photo for readers does not count. An upload that would take usedBytes past limitBytes is refused (storage-full). "
        + "usedBytes may be past limitBytes when the limit became smaller after the photos were uploaded: nothing is removed, "
        + "and only new uploads are refused until photos are deleted. Read as it stands: an upload finishing meanwhile may "
        + "count a moment later.")]
    [ProducesResponseType<MediaStorageUsage>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Storage(CancellationToken cancellationToken) =>
        OkOr(await storage.GetUsageAsync(cancellationToken));

    /// <summary>The photo, with the version to send back with the next change.</summary>
    [HttpGet(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PhotoRead)]
    [ProducesResponseType<MediaPhoto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PhotoMissing)]
    public async Task<IActionResult> Get([Description(PhotoIdDescription)] Guid mediaId, CancellationToken cancellationToken) =>
        OkOr(await library.GetAsync(new MediaAssetId(mediaId), cancellationToken));

    /// <summary>The photo as its blogger sees it in the library: a JPEG about 640 pixels wide.</summary>
    [HttpGet(PreviewOf)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PhotoPreview)]
    [EndpointDescription(
        "Every member may see every photo of the site, as every member lists them. The picture is one of the files made for "
            + "readers from the photo, as it was checked and prepared - never the file as it was uploaded - about 640 pixels "
            + "wide, or the photo's own width when it is narrower, and the same picture whatever its focal point. It is the "
            + "same for as long as the photo is, and its ETag says so: the browser keeps it (private, no-cache) and asks again "
            + "with If-None-Match each time, which answers 304 with nothing more read while the caller is still a member and "
            + "the photo still ready - and the refusals below otherwise. It is for the site's members only, never for "
            + "readers. A photo has one only once it is ready and its files are made, a few seconds after that.")]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, MediaPreview.Jpeg)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status404NotFound,
        ApiProblems.ContentType,
        Description = PhotoMissing + " photo-preview-not-ready: the photo is the site's, and there is nothing to show of it: "
            + "still being checked or prepared, refused, or ready with its files not made yet or never. Read the photo "
            + "(GET .../media/{mediaId}) to know which: ask again only while its status is staged or accepted, or ready with "
            + "no problem.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status503ServiceUnavailable,
        ApiProblems.ContentType,
        Description = "photo-preview-unavailable: the photo store could not be read just now; nothing about the photo "
            + "changed. Try again after Retry-After.")]
    public async Task<IActionResult> Preview([Description(PhotoIdDescription)] Guid mediaId, CancellationToken cancellationToken)
    {
        var result = await previews.OpenPreviewAsync(new MediaAssetId(mediaId), KnownTags(), cancellationToken);
        if (!result.IsSuccess)
        {
            return Failure(result.Error);
        }

        var preview = result.Value;
        Response.Headers.CacheControl = PreviewCaching;
        Response.Headers.ETag = new EntityTagHeaderValue($"\"{preview.Tag}\"").ToString();
        return preview.Content is { } content
            ? File(content, preview.ContentType)
            : StatusCode(StatusCodes.Status304NotModified);
    }

    /// <summary>
    /// The tags the request says its browser already holds, unquoted (RFC 9110: a weak tag compares as its strong one for
    /// If-None-Match). <c>*</c> is never taken as a match, since it says nothing about which file is held.
    /// </summary>
    private string[] KnownTags() =>
        EntityTagHeaderValue.TryParseList([.. Request.Headers.IfNoneMatch.OfType<string>()], out var tags)
            ? [.. tags.Where(t => t.Tag.Length > 2 && !t.Equals(EntityTagHeaderValue.Any)).Select(t => t.Tag.Value![1..^1])]
            : [];

    /// <summary>
    /// Saves the photo's words - its alt text, caption, and credit - and its focal point, if it is still the version the
    /// caller read. Send all of them back as read: a word left out is cleared.
    /// </summary>
    [HttpPut(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PhotoChange)]
    [EndpointDescription(
        "A word that is null or empty is none; anything else is kept exactly as sent, never trimmed. The alt text is what "
        + "a post offers for the photo, and each post keeps its own words for it, so changing it here changes no post. The "
        + "focal point is the photo's subject, in thousandths across and down from its top left, and is what a crop keeps "
        + "in view: moving it on a ready photo has what readers are sent made again. Sending exactly what the photo already "
        + "holds saves nothing and answers 200 with its current version, whatever version was sent, so a retry is safe "
        + "without a key; send an Idempotency-Key anyway, and the version from the answer with the next change.")]
    [ProducesResponseType<MediaPhoto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a photo gave; altText or caption is longer than 500 "
            + "characters, or credit longer than 200; a word is only white space, or holds a control character other than "
            + "a tab or half of a surrogate pair; or focalX or focalY is missing or not a whole number from 0 to 1000. "
            + "errors names which. " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ApiProblems.ContentType, Description = NotYours)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PhotoMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "photo-changed: the photo was changed since this version was read - by someone else, or in another "
            + "tab; nothing was saved - read it again and try again with a new Idempotency-Key, since this answer is "
            + "replayed for the old one. " + KeyInUse)]
    public Task<IActionResult> Update(
        string siteSlug,
        [Description(PhotoIdDescription)] Guid mediaId,
        UpdateMediaPhotoRequest request,
        CancellationToken cancellationToken) =>
        ForAccount(account => library.UpdateAsync(account, siteSlug, new MediaAssetId(mediaId), request, cancellationToken), OkOr);

    /// <summary>
    /// Deletes the photo, and every file kept for it, unless a post still uses it - in which case nothing is deleted and the
    /// answer says where it is used.
    /// </summary>
    [HttpDelete(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PhotoDelete)]
    [EndpointDescription(
        "A photo is used by a post that names it - as its featured or pinnable image, or in its words - in the trash too, "
        + "and by a post readers see whose published version names it, whatever its words have become since. Its files go "
        + "a moment after the answer. Deleting is for good: there is no trash for photos. Send an Idempotency-Key: a retry "
        + "with the same key gets the first answer back, while one without a key after a delete that landed is told "
        + "photo-not-found.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ApiProblems.ContentType, Description = NotYours)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PhotoMissing)]
    [ProducesResponseType<PhotoInUseProblem>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "photo-in-use: a post still uses the photo, so nothing was deleted. uses lists each post, most "
            + "recently saved first: kind post; its id and title, or neither for a post the caller may not open (an "
            + "author's view of someone else's); inTrash; and places, among featured-image, pinnable-image, body, and "
            + "published (what readers see). Take the photo out of each, then delete it with a new Idempotency-Key, since "
            + "this answer is replayed for the old one. " + KeyInUse)]
    public Task<IActionResult> Delete(
        string siteSlug,
        [Description(PhotoIdDescription)] Guid mediaId,
        CancellationToken cancellationToken) =>
        ForAccount(account => library.DeleteAsync(account, siteSlug, new MediaAssetId(mediaId), cancellationToken), NoContentOr);

    /// <summary>Where the photo is read in this API.</summary>
    private static string Where(string siteSlug, Guid photo) => $"/{ApiSurfaces.AdminV1Route}/sites/{siteSlug}/media/{photo:D}";

    private async Task<IActionResult> ForAccount<TResult>(
        Func<AccountId, Task<TResult>> call,
        Func<TResult, IActionResult> map) =>
        User.TryGetAccountId(out var account) ? map(await call(account)) : Challenge();
}
