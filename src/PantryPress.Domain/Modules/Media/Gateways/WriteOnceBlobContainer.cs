using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using PantryPress.Domain.Modules.Media.Business;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// A container whose files are written once and never replaced, each under a name its caller settles from the site and what
/// the file is of (<see cref="MediaAsset.OriginalBlobName"/>, <see cref="Business.MediaDerivatives.BlobName"/>): the originals
/// (PP6.3), their normalized copies (PP6.4), and what readers are sent (PP6.5). Written as staging writes - only where nothing
/// is - with the headers its caller gives, which for the private containers is never anything a browser would show. The
/// store's own failure, after the SDK's retries, leaves as <see cref="MediaStorageUnavailableException"/>; no Azure type
/// leaves this class (external.md).
/// </summary>
internal sealed class WriteOnceBlobContainer(BlobServiceClient service, string container)
{
    /// <summary>
    /// How a file nobody may ever be sent is kept: of no type a browser acts on, and as a download if anything ever did serve
    /// it. The originals and their normalized copies are kept this way.
    /// </summary>
    internal static BlobHttpHeaders Private { get; } = new()
    {
        ContentType = "application/octet-stream",
        ContentDisposition = "attachment",
    };

    /// <summary>
    /// Writes <paramref name="content"/>, read once to its end, as <paramref name="name"/>, only where nothing is. Nothing is
    /// kept when reading <paramref name="content"/> throws, and that exception leaves as it was.
    /// </summary>
    public async Task<FileWrite> KeepAsync(string name, Stream content, BlobHttpHeaders headers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            await Blob(name).UploadAsync(
                content,
                new BlobUploadOptions
                {
                    // Only where nothing is: a file here is written once and never replaced (PP6.1).
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                    HttpHeaders = headers,
                    TransferOptions = AzureBlobMediaStaging.Transfer,
                },
                cancellationToken);
            return FileWrite.Written;
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobAlreadyExists
            || failure.ErrorCode == BlobErrorCode.ConditionNotMet)
        {
            return FileWrite.AlreadyThere;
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

    /// <summary>Opens <paramref name="name"/> from its start, or null when there is none.</summary>
    public async Task<Stream?> OpenAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            return new BlobReadStream((await Blob(name).DownloadStreamingAsync(cancellationToken: cancellationToken)).Value.Content);
        }
        catch (RequestFailedException failure) when (failure.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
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

    /// <summary>Removes <paramref name="name"/>, if there is one.</summary>
    public async Task RemoveAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await Blob(name).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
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
    /// The names kept under <paramref name="prefix"/>, each with that prefix taken off, in one listing rather than a question
    /// per name. An empty answer is a folder with nothing in it, which is no failure.
    /// </summary>
    public async Task<IReadOnlyCollection<string>> ListAsync(string prefix, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        var names = new List<string>();
        try
        {
            await foreach (var blob in service.GetBlobContainerClient(container)
                .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
            {
                names.Add(blob.Name[prefix.Length..]);
            }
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

        return names;
    }

    /// <summary>
    /// The files kept under <paramref name="prefix"/>, each with that prefix taken off and when it was written (PP6.7), in one
    /// listing. A file is written once, so when it was made and when it was last changed are the same moment; one the store
    /// gives no time for is dated <paramref name="now"/>, so nothing is ever thought older than it is.
    /// </summary>
    public async Task<IReadOnlyList<KeptFile>> ListKeptAsync(string prefix, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        var files = new List<KeptFile>();
        try
        {
            await foreach (var blob in service.GetBlobContainerClient(container)
                .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
            {
                files.Add(new KeptFile(blob.Name[prefix.Length..], blob.Properties.CreatedOn ?? blob.Properties.LastModified ?? now));
            }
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

        return files;
    }

    private BlobClient Blob(string name) => service.GetBlobContainerClient(container).GetBlobClient(name);
}
