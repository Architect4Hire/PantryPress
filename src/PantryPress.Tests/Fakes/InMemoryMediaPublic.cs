using System.Collections.Concurrent;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Fakes;

// What readers are sent, in memory (external.md; PP6.5): kept under the name the real store would, never replaced (the
// second write is AlreadyThere), and listed by the folder's prefix. Azurite stands in for the real store in
// MediaDerivativesWorkerTests' one real-store test.
internal sealed class InMemoryMediaPublic : IMediaPublic
{
    private readonly ConcurrentDictionary<string, Kept> _files = new(StringComparer.Ordinal);
    private int _lists;
    private int _keeps;
    private int _removals;

    public IReadOnlyDictionary<string, Kept> Files => _files;

    public int Lists => _lists;

    public int Keeps => _keeps;

    public int Removals => _removals;

    /// <summary>How many keeps from now on fail as the store's own failure does, keeping nothing.</summary>
    public int FailKeeps { get; set; }

    /// <summary>How many listings from now on fail as the store's own failure does.</summary>
    public int FailLists { get; set; }

    /// <summary>How many removals of one file from now on fail as the store's own failure does, removing nothing.</summary>
    public int FailRemoves { get; set; }

    /// <summary>When a file kept from now on is dated: the real store's own clock, which a test sets (PP6.7).</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => new DateTimeOffset(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Runs before each listing with times, for a test to make something happen while a sweep looks.</summary>
    public Func<CancellationToken, Task>? AfterListKept { get; set; }

    /// <summary>Runs before each keep, for a test to make something happen in between.</summary>
    public Func<CancellationToken, Task>? BeforeKeep { get; set; }

    /// <summary>Puts a file where one would be kept, as an earlier delivery that went no further would have.</summary>
    public void Put(SiteId site, string folder, string variant, byte[] content) =>
        _files[MediaDerivatives.BlobName(site, folder, variant)] = new Kept(content, "put", Clock());

    /// <summary>Puts a file written at <paramref name="keptAt"/>, as one kept long ago would be (PP6.7).</summary>
    public void Put(SiteId site, string folder, string variant, DateTimeOffset keptAt) =>
        _files[MediaDerivatives.BlobName(site, folder, variant)] = new Kept([1], "put", keptAt);

    /// <summary>The names kept for one site's photo, as a listing would give them.</summary>
    public IReadOnlyList<string> NamesIn(SiteId site, string folder)
    {
        var prefix = MediaDerivatives.Prefix(site, folder);
        return [.. _files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k[prefix.Length..]).Order(StringComparer.Ordinal)];
    }

    public Task<IReadOnlyCollection<string>> ListAsync(SiteId site, string folder, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _lists);
        if (FailLists > 0)
        {
            FailLists--;
            throw new MediaStorageUnavailableException();
        }

        return Task.FromResult<IReadOnlyCollection<string>>([.. NamesIn(site, folder)]);
    }

    /// <summary>How many openings from now on fail as the store's own failure does (PP6.9a).</summary>
    public int FailOpens { get; set; }

    public Task<Stream?> OpenAsync(SiteId site, string folder, string variant, CancellationToken cancellationToken)
    {
        if (FailOpens > 0)
        {
            FailOpens--;
            throw new MediaStorageUnavailableException();
        }

        return Task.FromResult<Stream?>(
            _files.TryGetValue(MediaDerivatives.BlobName(site, folder, variant), out var kept)
                ? new MemoryStream(kept.Content, writable: false)
                : null);
    }

    public async Task<FileWrite> KeepAsync(
        SiteId site,
        string folder,
        DerivativeVariant variant,
        byte[] content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (BeforeKeep is { } before)
        {
            await before(cancellationToken);
        }

        Interlocked.Increment(ref _keeps);
        if (FailKeeps > 0)
        {
            FailKeeps--;
            throw new MediaStorageUnavailableException();
        }

        return _files.TryAdd(
            MediaDerivatives.BlobName(site, folder, variant.Name),
            new Kept(content, MediaDerivatives.ContentType(variant.Format), Clock()))
            ? FileWrite.Written
            : FileWrite.AlreadyThere;
    }

    public Task RemoveAllAsync(SiteId site, string folder, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _removals);
        var prefix = MediaDerivatives.Prefix(site, folder);
        foreach (var name in _files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            _files.TryRemove(name, out _);
        }

        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<KeptFile>> ListKeptAsync(
        SiteId site,
        string folder,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _lists);
        if (FailLists > 0)
        {
            FailLists--;
            throw new MediaStorageUnavailableException();
        }

        var prefix = MediaDerivatives.Prefix(site, folder);
        List<KeptFile> kept =
        [
            .. _files
                .Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(f => new KeptFile(f.Key[prefix.Length..], f.Value.KeptAt))
                .OrderBy(f => f.Name, StringComparer.Ordinal),
        ];
        if (AfterListKept is { } after)
        {
            await after(cancellationToken);
        }

        return kept;
    }

    public Task RemoveAsync(SiteId site, string folder, string variant, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _removals);
        if (FailRemoves > 0)
        {
            FailRemoves--;
            throw new MediaStorageUnavailableException();
        }

        _files.TryRemove(MediaDerivatives.BlobName(site, folder, variant), out _);
        return Task.CompletedTask;
    }

    /// <summary>A file kept, with what the store would serve it as and when it was written.</summary>
    internal sealed record Kept(byte[] Content, string ContentType, DateTimeOffset KeptAt);
}
