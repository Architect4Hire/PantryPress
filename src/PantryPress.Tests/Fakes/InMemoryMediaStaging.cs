using System.Collections.Concurrent;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Fakes;

// The in-memory fake for photo staging (external.md; PP6.2): keeps each staged file by the name the real store would, never
// replaces one, and keeps nothing when reading the upload throws - as Azure Blob Storage does, whose uncommitted blocks are
// no file. Azurite stands in for the real store in AzureBlobMediaStagingTests and the API's own tests.
internal sealed class InMemoryMediaStaging : IMediaStaging
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, byte[]> Files => _files;

    private int _removals;

    public int Removals => _removals;

    /// <summary>The next stage fails as the store's own failure does, keeping nothing.</summary>
    public bool FailNextStage { get; set; }

    /// <summary>The next remove fails as the store's own failure does, removing nothing.</summary>
    public bool FailNextRemove { get; set; }

    /// <summary>The next stage reads only this many bytes and returns, as no real store does - a bug to be caught.</summary>
    public int? StopNextStageAfter { get; set; }

    public async Task StageAsync(SiteId site, MediaAssetId asset, Stream content, CancellationToken cancellationToken)
    {
        if (FailNextStage)
        {
            FailNextStage = false;
            throw new MediaStorageUnavailableException();
        }

        var name = MediaAsset.OriginalBlobName(site, asset);
        if (_files.ContainsKey(name))
        {
            throw new InvalidOperationException("A staged file is already kept under this photo's id.");
        }

        // In small reads, as a block upload reads, so a limit is met partway through rather than in one gulp.
        using var copy = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        var stopAfter = StopNextStageAfter;
        StopNextStageAfter = null;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length >= stopAfter)
            {
                break;
            }
        }

        if (!_files.TryAdd(name, copy.ToArray()))
        {
            throw new InvalidOperationException("A staged file is already kept under this photo's id.");
        }
    }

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

    /// <summary>The next open fails as the store's own failure does.</summary>
    public bool FailNextOpen { get; set; }

    /// <summary>
    /// A file's version, as the real store's ETag: the same until <see cref="Replace"/> writes it again. A file staged through
    /// <see cref="StageAsync"/> is at its first version.
    /// </summary>
    public string VersionOf(SiteId site, MediaAssetId asset) =>
        _versions.GetValueOrDefault(MediaAsset.OriginalBlobName(site, asset), 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Writes a staged file again, as nothing in PantryPress does: its version moves on.</summary>
    public void Replace(SiteId site, MediaAssetId asset, byte[] bytes)
    {
        var name = MediaAsset.OriginalBlobName(site, asset);
        _files[name] = bytes;
        _versions.AddOrUpdate(name, 2, (_, version) => version + 1);
    }

    private readonly ConcurrentDictionary<string, int> _versions = new(StringComparer.Ordinal);

    public Task<StagedFileRead> OpenAsync(SiteId site, MediaAssetId asset, string? expectedVersion, CancellationToken cancellationToken)
    {
        if (FailNextOpen)
        {
            FailNextOpen = false;
            throw new MediaStorageUnavailableException();
        }

        if (!_files.TryGetValue(MediaAsset.OriginalBlobName(site, asset), out var bytes))
        {
            return Task.FromResult(StagedFileRead.Missing);
        }

        var version = VersionOf(site, asset);
        return Task.FromResult(expectedVersion is not null && expectedVersion != version
            ? StagedFileRead.Changed
            : StagedFileRead.Opened(new MemoryStream(bytes, writable: false), version));
    }
}
