using System.Collections.Concurrent;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Fakes;

// The scan's result as a test says it is (external.md: no live call in default CI; PP6.3). Keyed by the file's name - the
// entered site's folder and the photo's id, as the real reader is - so a result set for one site's file is never read for
// another's. A file with no result set is clean at the staged file's current version, or missing when staging has none,
// as the development stand-in answers; Pending, Malicious, and NotChecked are set by the test.
internal sealed class ScriptedScanVerdicts(InMemoryMediaStaging staging) : IMediaScanVerdicts
{
    private readonly ConcurrentDictionary<string, MediaScanVerdict> _verdicts = new(StringComparer.Ordinal);
    private int _reads;

    /// <summary>How many results have been read, for any file.</summary>
    public int Reads => _reads;

    /// <summary>How many of the next reads fail as the store's own failure does.</summary>
    public int FailReads { get; set; }

    /// <summary>Runs before each read, for a test to make something happen in between.</summary>
    public Func<Task>? BeforeRead { get; set; }

    public void Set(SiteId site, MediaAssetId asset, MediaScanVerdict verdict) =>
        _verdicts[MediaAsset.OriginalBlobName(site, asset)] = verdict;

    public async Task<MediaScanVerdict> ReadAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        if (BeforeRead is { } before)
        {
            await before();
        }

        if (FailReads > 0)
        {
            FailReads--;
            throw new MediaStorageUnavailableException();
        }

        var name = MediaAsset.OriginalBlobName(site, asset);
        if (_verdicts.TryGetValue(name, out var verdict))
        {
            return verdict;
        }

        return staging.Files.ContainsKey(name) ? MediaScanVerdict.Clean(staging.VersionOf(site, asset)) : MediaScanVerdict.FileMissing;
    }
}
