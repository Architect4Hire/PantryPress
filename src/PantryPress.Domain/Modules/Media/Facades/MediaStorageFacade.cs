using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <inheritdoc cref="IMediaStorageFacade"/>
/// <remarks>
/// A read, with no lock: an upload in flight may land a moment later. What an upload is held to is counted again under the
/// site's storage lock when its row is saved (PP6.8).
/// </remarks>
internal sealed class MediaStorageFacade(
    MediaLibraryDataLayer data,
    IMediaStorageAllowance allowance,
    ISiteContext siteContext) : IMediaStorageFacade
{
    public async Task<Result<MediaStorageUsage>> GetUsageAsync(CancellationToken cancellationToken)
    {
        // Working on no site is a bug, never a library of no site.
        _ = siteContext.Required;
        var limit = await allowance.SiteBytesAsync(cancellationToken);
        var used = await data.StoredBytesAsync(cancellationToken);
        return new MediaStorageUsage(used, limit);
    }
}
