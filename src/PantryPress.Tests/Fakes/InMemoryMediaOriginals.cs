using System.Collections.Concurrent;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Fakes;

// The in-memory fake for kept originals (external.md; PP6.3): keeps each file by the name the real store would, never replaces
// one (the second write is AlreadyThere), and keeps nothing when reading the content throws - as Azure Blob Storage does.
// Azurite stands in for the real store in AzureBlobMediaScanTests.
internal sealed class InMemoryMediaOriginals : IMediaOriginals
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private int _removals;

    public IReadOnlyDictionary<string, byte[]> Files => _files;

    public int Removals => _removals;

    /// <summary>The next keep fails as the store's own failure does, keeping nothing.</summary>
    public bool FailNextKeep { get; set; }

    /// <summary>The next remove fails as the store's own failure does, removing nothing.</summary>
    public bool FailNextRemove { get; set; }

    /// <summary>Runs before each keep's read, for a test to make something happen in between.</summary>
    public Func<CancellationToken, Task>? BeforeKeep { get; set; }

    /// <summary>Puts a file where an original would be kept, as an earlier delivery that went no further would have.</summary>
    public void Put(SiteId site, MediaAssetId asset, byte[] bytes) => _files[MediaAsset.OriginalBlobName(site, asset)] = bytes;

    public async Task<OriginalWrite> KeepAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        if (BeforeKeep is { } before)
        {
            await before(cancellationToken);
        }

        if (FailNextKeep)
        {
            FailNextKeep = false;
            throw new MediaStorageUnavailableException();
        }

        var name = MediaAsset.OriginalBlobName(site, asset);
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, 8192, cancellationToken);
        return _files.TryAdd(name, copy.ToArray()) ? OriginalWrite.Written : OriginalWrite.AlreadyThere;
    }

    public Task<Stream?> OpenAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken) =>
        Task.FromResult<Stream?>(_files.TryGetValue(MediaAsset.OriginalBlobName(site, asset), out var bytes)
            ? new MemoryStream(bytes, writable: false)
            : null);

    public Task RemoveAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _removals);
        if (FailNextRemove)
        {
            FailNextRemove = false;
            throw new MediaStorageUnavailableException();
        }

        _files.TryRemove(MediaAsset.OriginalBlobName(site, asset), out _);
        return Task.CompletedTask;
    }
}
