using FluentValidation;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <inheritdoc cref="IMediaUploadFacade"/>
/// <remarks>
/// In order: the name, the declared size, and whether it fits the site's storage (PP6.8), before a byte of the file is read;
/// the type, from the first bytes, before anything is written; then the file to staging and, only once it is all there, the row - so no row ever names a file that is not whole. A save that
/// fails takes the file back out, unless the row turns out to be there after all (a commit that landed and lost its
/// answer). A crash between the two leaves a file no row names, which the store removes after a week
/// (<see cref="MediaStorage.StagingRetentionDays"/>). The row's save also stages the scan's message (PP6.3), which is the
/// one thing sent through the outbox. The storage is counted again when the row is saved, under the site's storage lock and
/// with the bytes actually read, so two uploads that each fit alone cannot both be kept past the allowance, and one that
/// said no size is held to it too; one that no longer fits has its file taken back out. Nothing is audited: an upload changes nothing a reader sees, and a staged photo is no
/// use to anyone until it is scanned.
/// </remarks>
internal sealed class MediaUploadFacade(
    IValidator<MediaUploadRequest> validator,
    MediaUploadDataLayer data,
    IMediaStorageAllowance allowance,
    IOutbox outbox,
    ISiteContext siteContext,
    IClock clock) : IMediaUploadFacade
{
    public async Task<Result<MediaUploaded>> UploadAsync(
        AccountId uploader,
        MediaUploadRequest request,
        Stream content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (await validator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Before a byte is read: an upload working on no site is a bug, never a photo of no site. The data layer reads the
        // same entered site again for the file's name, so no site is ever handed down.
        _ = siteContext.Required;

        // Said to be larger than any photo may be: refused on its word, before a byte is read, with the same answer as one
        // found larger while it is read. The host's own ceiling, a mebibyte higher, answers anything past that first.
        if (request.DeclaredSize > MediaLimits.MaxUploadBytes)
        {
            return MediaErrors.PhotoTooLarge;
        }

        // Before a byte is read (PP6.8): the size it said, or - when it said none - any byte at all, so a full library reads
        // nothing. Not the last word: the row's save counts again under the site's lock, with what was really read.
        var limit = await allowance.SiteBytesAsync(cancellationToken);
        if (!MediaStorageRules.FitsBeforeReading(await data.StoredBytesAsync(cancellationToken), request.DeclaredSize, limit))
        {
            return MediaErrors.StorageFull;
        }

        var head = await ReadHeadAsync(content, cancellationToken);
        if (MediaSniffer.Sniff(head.Span) is not { } type)
        {
            return MediaErrors.PhotoTypeUnsupported;
        }

        // Minted here, never taken from the request, so the file's name follows from ids the server chose alone.
        var id = new MediaAssetId(Guid.NewGuid());
        await using var upload = new MeteredUpload(head, content, MediaLimits.MaxUploadBytes);
        try
        {
            if (await data.StageFileAsync(id, upload, cancellationToken) == StagingOutcome.StoreUnavailable)
            {
                return MediaErrors.PhotoStorageUnavailable;
            }
        }
        catch (Exception) when (upload.Exceeded)
        {
            return MediaErrors.PhotoTooLarge;
        }

        // Staging reads to the end; one that stopped short has stored a file whose size and hash are unknown, which is a bug.
        if (!upload.Finished)
        {
            await data.RemoveStagedFileAsync(id);
            throw new InvalidOperationException("Staging returned before reading the whole upload.");
        }

        var now = clock.UtcNow;
        var asset = new MediaAsset
        {
            Id = id,
            FileName = request.FileName!,
            Type = type,
            SizeBytes = upload.BytesRead,
            ContentHash = upload.Sha256(),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedByAccountId = uploader,
        };

        // Not cancelled with the request once the file is whole: a caller who goes away now leaves a photo, not half of one.
        // The scan is looked for with the row's own commit (PP6.3), so a saved photo is always looked at and an unsaved one
        // never is; held for a few seconds, since the scan has only just begun.
        MediaSaveOutcome saved;
        try
        {
            saved = await data.AddAsync(
                asset,
                limit,
                () => outbox.Enqueue(new MediaScanDueMessage(asset.Id.Value), SiteScope.Current, now + MediaScanning.FirstLook),
                CancellationToken.None);
        }
        catch
        {
            await data.RemoveStagedFileUnlessSavedAsync(id);
            throw;
        }

        // Counted under the site's lock, it no longer fits: no row was saved, so its file goes too.
        if (saved == MediaSaveOutcome.StorageFull)
        {
            await data.RemoveStagedFileAsync(id);
            return MediaErrors.StorageFull;
        }

        return new MediaUploaded(asset.Id.Value, asset.FileName, asset.Type, asset.SizeBytes, asset.Status, asset.CreatedAt);
    }

    /// <summary>The file's first bytes, as many as the sniffer reads or the whole file if it is shorter.</summary>
    private static async Task<ReadOnlyMemory<byte>> ReadHeadAsync(Stream content, CancellationToken cancellationToken)
    {
        var head = new byte[MediaSniffer.HeadLength];
        var filled = 0;
        while (filled < head.Length)
        {
            var read = await content.ReadAsync(head.AsMemory(filled), cancellationToken);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return head.AsMemory(0, filled);
    }
}
