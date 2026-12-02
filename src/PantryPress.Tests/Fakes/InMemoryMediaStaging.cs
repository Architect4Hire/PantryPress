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
}
