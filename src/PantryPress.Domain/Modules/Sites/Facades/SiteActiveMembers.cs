using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Domain.Modules.Sites.DataLayer;

namespace PantryPress.Domain.Modules.Sites.Facades;

/// <inheritdoc cref="ISiteActiveMembers"/>
internal sealed class SiteActiveMembers(SiteMembershipDataLayer data, ISiteContext site) : ISiteActiveMembers
{
    // Required: the site is the one the route's policy entered, and the question is never about any other.
    public Task<IReadOnlyList<AccountId>> ListForEnteredSiteAsync(
        AccountId? after,
        int take,
        CancellationToken cancellationToken) =>
        data.ListActiveAsync(site.Required, after, take, cancellationToken);
}
