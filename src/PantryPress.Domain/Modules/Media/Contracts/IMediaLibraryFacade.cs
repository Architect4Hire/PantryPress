using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// A site's photo library (MED-003, MED-004; PP6.6): its photos a page at a time, one photo, the blogger's words and focal
/// point for one, and deleting one no post uses. Works on the site the route's policy entered and takes none (tenancy.md
/// rule 4): an id of another site, or of nothing, is <see cref="MediaErrors.PhotoNotFound"/> alike.
/// <para>
/// Every member lists and reads every photo, since any member may name any of the site's photos in a post (PP6.1a). An
/// Owner or Editor changes and deletes any; an Author only the ones they uploaded (SITE-010), and is told
/// <see cref="MediaErrors.PhotoNotYours"/> only once the photo is found, so it says nothing they could not already read.
/// </para>
/// </summary>
public interface IMediaLibraryFacade
{
    /// <summary>
    /// The site's photos, most recently uploaded first, narrowed by status and by whether the caller uploaded them. A
    /// <c>validation-failed</c> names a limit outside 1 to <see cref="MediaLimits.MaxPhotoPageSize"/>, a status that is
    /// not one, or a cursor this list did not write.
    /// </summary>
    Task<Result<MediaPhotoPage>> ListAsync(AccountId account, ListMediaQuery query, CancellationToken cancellationToken);

    /// <summary>The photo, or <see cref="MediaErrors.PhotoNotFound"/>.</summary>
    Task<Result<MediaPhoto>> GetAsync(MediaAssetId photo, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the blogger's words for the photo and its focal point (MED-003), all sent back as read: a word left out is
    /// cleared. Refuses, in order, a request that breaks a rule (<c>validation-failed</c>), a photo that is not there
    /// (<see cref="MediaErrors.PhotoNotFound"/>), one an Author did not upload (<see cref="MediaErrors.PhotoNotYours"/>),
    /// and a version that is not the photo's own (<see cref="MediaErrors.PhotoChanged"/>). A focal point moved on a ready
    /// photo has the files readers are sent made again for it, staged with the same save. Saving what is already there
    /// changes nothing and answers the photo, whatever version was sent - before the version is looked at - so a retry of
    /// a save that landed is never told it conflicts with itself. Safe to repeat.
    /// </summary>
    Task<Result<MediaPhoto>> UpdateAsync(
        AccountId account,
        string siteSlug,
        MediaAssetId photo,
        UpdateMediaPhotoRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the photo and, after the save, every file kept for it (MED-004). Refuses a photo that is not there
    /// (<see cref="MediaErrors.PhotoNotFound"/>), one an Author did not upload (<see cref="MediaErrors.PhotoNotYours"/>), and
    /// one a post still names (<see cref="MediaErrors.PhotoInUse"/>), with the list of where.
    /// </summary>
    Task<Result> DeleteAsync(AccountId account, string siteSlug, MediaAssetId photo, CancellationToken cancellationToken);
}

/// <summary>A page of the library (PP6.6).</summary>
/// <param name="Limit">How many photos at most, 1 to <see cref="MediaLimits.MaxPhotoPageSize"/>; none means <see cref="MediaLimits.DefaultPhotoPageSize"/>.</param>
/// <param name="Cursor">The <see cref="MediaPhotoPage.NextCursor"/> of the page before, sent with the same filters.</param>
/// <param name="Status">
/// Only the photos that have come this far, by a <see cref="MediaStatus"/>'s wire name (<c>staged</c>, <c>accepted</c>,
/// <c>ready</c>, <c>rejected</c>); none for any. Text, read here by name alone, so a number or a list of names - which the
/// framework's own enum binding would take, and would combine into another status - is refused rather than misread.
/// </param>
/// <param name="Mine">True for only the photos the caller uploaded.</param>
public sealed record ListMediaQuery(int? Limit = null, string? Cursor = null, string? Status = null, bool? Mine = null);

/// <summary>A page of a site's photos; <paramref name="NextCursor"/> is null on the last.</summary>
public sealed record MediaPhotoPage(IReadOnlyList<MediaPhoto> Items, string? NextCursor);

/// <summary>
/// A photo of the library (PP6.6), with the names an upload answers with (<see cref="MediaUploaded"/>) and the rest of what
/// the blogger may know of it. Neither the original's hash nor where any file is kept is ever answered.
/// </summary>
/// <param name="Id">The photo's id (a <see cref="MediaAssetId"/>), plain, as every answer writes an id.</param>
/// <param name="Problem">What went wrong with it, when something did: why it was refused, or why a ready photo was not prepared for readers.</param>
/// <param name="Width">How wide it is as it is seen, once it is ready.</param>
/// <param name="Height">How tall it is as it is seen, once it is ready.</param>
/// <param name="FocalX">How far across its subject is, in thousandths of its width from the left.</param>
/// <param name="FocalY">How far down its subject is, in thousandths of its height from the top.</param>
/// <param name="UploaderId">The account that uploaded it, or none for one no person uploaded by hand or whose account is gone.</param>
/// <param name="Version">To send back with the next change, so a change made meanwhile is never saved over.</param>
public sealed record MediaPhoto(
    Guid Id,
    string FileName,
    MediaType Type,
    long SizeBytes,
    MediaStatus Status,
    DateTimeOffset CreatedAt,
    MediaPhotoProblem? Problem,
    int? Width,
    int? Height,
    string? AltText,
    string? Caption,
    string? Credit,
    int FocalX,
    int FocalY,
    Guid? UploaderId,
    DateTimeOffset UpdatedAt,
    string Version);

/// <summary>
/// The blogger's words for a photo and its focal point (MED-003; PP6.6), all sent back as read. A word that is none or empty
/// is none; anything else is kept exactly as written, never trimmed.
/// </summary>
/// <param name="Version">The <see cref="MediaPhoto.Version"/> the change was made from.</param>
/// <param name="AltText">What the photo shows, for someone who cannot see it: offered wherever a post uses it.</param>
/// <param name="Caption">The words shown under it.</param>
/// <param name="Credit">Who took it, or where it is from.</param>
/// <param name="FocalX">How far across its subject is, 0 to 1000 thousandths of its width from the left.</param>
/// <param name="FocalY">How far down its subject is, 0 to 1000 thousandths of its height from the top.</param>
public sealed record UpdateMediaPhotoRequest(
    string? Version,
    string? AltText,
    string? Caption,
    string? Credit,
    int? FocalX,
    int? FocalY);
