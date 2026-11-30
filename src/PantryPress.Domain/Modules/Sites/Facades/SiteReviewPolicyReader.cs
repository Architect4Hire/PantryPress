using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Domain.Modules.Sites.DataLayer;

namespace PantryPress.Domain.Modules.Sites.Facades;

/// <inheritdoc cref="ISiteReviewPolicy"/>
internal sealed class SiteReviewPolicyReader(SiteMembershipDataLayer data, ISiteContext site) : ISiteReviewPolicy
{
    // Required: the site is the one the route's policy or the outbox delivery entered, and the question is never about any
    // other.
    public Task<bool> RequiredForEnteredSiteAsync(CancellationToken cancellationToken) =>
        data.IsReviewRequiredAsync(site.Required, cancellationToken);
}
