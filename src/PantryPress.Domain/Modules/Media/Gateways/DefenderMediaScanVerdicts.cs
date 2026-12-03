using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Microsoft Defender for Storage's on-upload malware scanning (MED-001, PSEC-006; PP6.3), read from the result it writes
/// into the staged file's blob index tags. Defender scans every file committed to <see cref="MediaStorage.StagingContainer"/>
/// (the Terraform excludes the other containers) and tags it with its result and when it scanned.
/// <para>
/// <b>Why the tags are believed.</b> Microsoft warns that tags are not tamper-resistant: anyone allowed to write a blob's
/// tags can change them. Here that is Defender's own scanner role and the operators who hold Owner, and no PantryPress
/// identity: ApiService and the Worker hold Storage Blob Data Contributor, which has no tag permission, and the Worker reads
/// tags through a role that reads them and does nothing else (storage.tf; a test keeps it so). Nothing in PantryPress
/// writes a tag, and a test keeps that too. A staged file is written once and never replaced, so the result is about the
/// file there now; the file's version is read before and after the tags, and a clean result is believed only for that
/// version, which the copy into the originals then reads or reads nothing.
/// </para>
/// <para>
/// The tag names and values are Defender's (on-upload malware scanning, December 2026). Anything else in the result tag is
/// no clean result: the photo is refused as not checked.
/// </para>
/// </summary>
internal sealed class DefenderMediaScanVerdicts(BlobServiceClient service) : IMediaScanVerdicts
{
    /// <summary>The blob index tag Defender writes its result into.</summary>
    internal const string ResultTag = "Malware Scanning scan result";

    /// <summary>Defender's result for a file it scanned and found nothing in.</summary>
    internal const string NoThreatsFound = "No threats found";

    /// <summary>Defender's result for a file it found malware in.</summary>
    internal const string Malicious = "Malicious";

    /// <summary>Defender's result for a scan that failed.</summary>
    internal const string Error = "Error";

    /// <summary>Defender's result for a file it did not scan: too large, unsupported, or past the month's cap.</summary>
    internal const string NotScanned = "Not scanned";

    public async Task<MediaScanVerdict> ReadAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        var blob = service.GetBlobContainerClient(MediaStorage.StagingContainer).GetBlobClient(MediaAsset.OriginalBlobName(site, asset));
        try
        {
            var before = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value.ETag;
            var tags = (await blob.GetTagsAsync(cancellationToken: cancellationToken)).Value.Tags;
            var after = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value.ETag;

            // Written again while it was being asked about, which nothing in PantryPress does: a later look decides.
            if (before != after)
            {
                return MediaScanVerdict.Pending;
            }

            return tags.TryGetValue(ResultTag, out var result) ? Verdict(result, before.ToString()) : MediaScanVerdict.Pending;
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return MediaScanVerdict.FileMissing;
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaStorageUnavailableException();
        }
    }

    /// <summary>
    /// What Defender's result tag says, in the module's words. Only its own words for a clean file, exactly as it writes them,
    /// are clean; the refusals are read loosely, since reading one too loosely can only refuse.
    /// </summary>
    internal static MediaScanVerdict Verdict(string result, string fileVersion) => result switch
    {
        NoThreatsFound => MediaScanVerdict.Clean(fileVersion),
        var r when r.Trim().Equals(Malicious, StringComparison.OrdinalIgnoreCase) => MediaScanVerdict.Malicious,
        var r when r.Trim().Equals(Error, StringComparison.OrdinalIgnoreCase) => MediaScanVerdict.NotChecked("scan-error"),
        var r when r.Trim().Equals(NotScanned, StringComparison.OrdinalIgnoreCase) => MediaScanVerdict.NotChecked("not-scanned"),
        _ => MediaScanVerdict.NotChecked("unknown-result"),
    };
}
