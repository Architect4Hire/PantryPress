using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// The caller's role on the site the route's policy entered (SITE-010): the one question both post facades ask before
/// deciding who may reach a post, so a post read through history and a post read on its own are decided the same way
/// (PP5.12). The policy found the membership moments ago in this request, and the lookup is cached for the request
/// (auth.md), so this asks the database nothing new.
/// </summary>
internal sealed class PostCaller(ISiteMembershipFacade memberships, ISiteContext siteContext)
{
    public async Task<Result<SiteRole>> RoleAsync(AccountId account, string siteSlug, CancellationToken cancellationToken)
    {
        if (await memberships.FindAsync(account, siteSlug, cancellationToken) is not { } membership)
        {
            return SiteErrors.SiteNotFound;
        }

        if (membership.SiteId != siteContext.Required)
        {
            throw new InvalidOperationException("The request's site is not the one its route names.");
        }

        return membership.Role;
    }
}
