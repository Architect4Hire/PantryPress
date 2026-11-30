using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Domain.Modules.Sites.DataLayer;

namespace PantryPress.Domain.Modules.Sites.Facades;

/// <inheritdoc cref="ISiteTimeZone"/>
internal sealed class SiteTimeZoneFacade(SitesDataLayer data, ISiteContext site) : ISiteTimeZone
{
    public async Task<string> ForEnteredSiteAsync(CancellationToken cancellationToken)
    {
        // Required: the site is the one the route's policy entered, and the question is never about any other.
        var entered = site.Required;
        return await data.FindTimeZoneAsync(entered, cancellationToken)
            ?? throw new InvalidOperationException("The request's site has no time zone: it entered a site that is not there.");
    }
}
