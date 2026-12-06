using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// Uploads a photo to the entered site's library (MED-001; PP6.2). The bytes go to private staging and the photo is made
/// <see cref="MediaStatus.Staged"/>: the library lists and reads it (PP6.6), but nothing can name it until the scan passes it
/// (PP6.3) and it is read as a photo (PP6.4).
/// </summary>
public interface IMediaUploadFacade
{
    /// <summary>
    /// Reads <paramref name="content"/> once, to its end, into staging under a name that follows from the entered site and a
    /// new id alone, and keeps a row of what it was found to be: its type from its own first bytes - never its name or what
    /// the request said - its size, and its SHA-256, none of which ever changes. Takes no site: the one the route's policy
    /// entered is the only one it writes to (tenancy.md rule 8).
    /// <para>
    /// Refuses a name that is no name (<see cref="Error.Validation"/>), a declared size over
    /// <see cref="MediaLimits.MaxUploadBytes"/> (<see cref="MediaErrors.PhotoTooLarge"/>) before a byte is read, bytes that
    /// are not a JPEG, PNG, WebP, or HEIC photo (<see cref="MediaErrors.PhotoTypeUnsupported"/>) before anything is written,
    /// and more than the limit read when none was declared (<see cref="MediaErrors.PhotoTooLarge"/>) with nothing kept. Not safe to
    /// repeat: each call that succeeds is another photo, which a site may hold twice.
    /// </para>
    /// </summary>
    /// <param name="uploader">Who uploaded it, kept so a later rule can tell an Author's own photos apart (SITE-010).</param>
    Task<Result<MediaUploaded>> UploadAsync(
        AccountId uploader,
        MediaUploadRequest request,
        Stream content,
        CancellationToken cancellationToken);
}

/// <summary>What an upload says about itself besides its bytes (PP6.2).</summary>
/// <param name="FileName">
/// The file's name as the blogger's device called it, to tell photos apart in the library: kept exactly, never part of where
/// the file is kept, and never a path.
/// </param>
/// <param name="DeclaredSize">
/// How many bytes the request said it carries, when it said (its <c>Content-Length</c>): one over the limit is refused before
/// any of it is read. Never trusted for the size kept, which is what was read.
/// </param>
public sealed record MediaUploadRequest(string? FileName, long? DeclaredSize = null);

/// <summary>
/// A photo just uploaded (PP6.2). Neither its hash nor where its file is kept is ever answered: one names the file across
/// sites, and the other is the server's own business.
/// </summary>
/// <param name="Id">The photo's id (a <see cref="MediaAssetId"/>), plain, as every answer writes an id.</param>
public sealed record MediaUploaded(
    Guid Id,
    string FileName,
    MediaType Type,
    long SizeBytes,
    MediaStatus Status,
    DateTimeOffset CreatedAt);
