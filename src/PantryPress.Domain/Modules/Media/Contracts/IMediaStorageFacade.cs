using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// How much of its photo storage the entered site uses (MED-005; PP6.8), so the library can show it before an upload is
/// refused. Takes no site: the one the route's policy entered is the only one it counts (tenancy.md rule 8).
/// </summary>
public interface IMediaStorageFacade
{
    /// <summary>
    /// The bytes of originals the site keeps - every photo but a refused one, as an upload counts them - and the most it may
    /// keep. Used may be past the limit when a smaller allowance came after the photos (BILL-004): nothing is removed, and
    /// only a new upload is refused.
    /// </summary>
    Task<Result<MediaStorageUsage>> GetUsageAsync(CancellationToken cancellationToken);
}

/// <summary>A site's photo storage (PP6.8), in bytes.</summary>
/// <param name="UsedBytes">The originals the site keeps, as an upload counts them.</param>
/// <param name="LimitBytes">The most the site may keep; an upload that would pass it is refused (<c>storage-full</c>).</param>
public sealed record MediaStorageUsage(long UsedBytes, long LimitBytes);
