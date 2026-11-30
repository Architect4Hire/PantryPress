using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Domain.Modules.Sites.Repositories;

namespace PantryPress.Domain.Modules.Sites.DataLayer;

/// <summary>
/// Composes the site and membership repositories to answer the caller's standing on the site a slug names (ARCH-002), and
/// what another module may ask of the site a scope entered: somebody's standing there, its review policy, and who its active
/// members are. A slug's site id is found first and handed back only together with an active membership.
/// </summary>
internal sealed class SiteMembershipDataLayer(SiteRepository sites, SiteMemberRepository members)
{
    public async Task<SiteMembership?> FindAsync(AccountId account, string slug, CancellationToken cancellationToken)
    {
        if (await sites.FindIdBySlugAsync(slug, cancellationToken) is not { } site)
        {
            return null;
        }

        return await members.FindActiveRoleAsync(site, account, cancellationToken) is { } role
            ? new SiteMembership(site, role)
            : null;
    }

    /// <summary>
    /// Whether the account is an active member of <paramref name="site"/>, which the scope has already entered. Keyed by
    /// the site and the account on the members' own key, so it reads one row and tells nothing else about either. A
    /// deleted site has no members, as the slug's resolution answers (tenancy.md, "Tenant root"): the Worker enters a site
    /// from a message that may have waited months for its time (PP5.16), and the site may be gone since.
    /// </summary>
    public async Task<bool> IsActiveMemberAsync(SiteId site, AccountId account, CancellationToken cancellationToken) =>
        await FindActiveRoleAsync(site, account, cancellationToken) is not null;

    /// <summary>
    /// The account's role as an active member of <paramref name="site"/>, which the scope has already entered, or null - as
    /// <see cref="IsActiveMemberAsync"/> answers, a deleted site having no members. For the Worker, which asks a scheduler's
    /// standing again when their schedule comes due (PP5.17).
    /// </summary>
    public async Task<SiteRole?> FindActiveRoleAsync(SiteId site, AccountId account, CancellationToken cancellationToken) =>
        await sites.FindAsync(site, cancellationToken) is null
            ? null
            : await members.FindActiveRoleAsync(site, account, cancellationToken);

    /// <summary>
    /// Up to <paramref name="take"/> of the active members of <paramref name="site"/>, which the scope has already entered,
    /// after <paramref name="after"/> in id order (PP5.19). A deleted site has none, as <see cref="FindActiveRoleAsync"/>
    /// answers.
    /// </summary>
    public async Task<IReadOnlyList<AccountId>> ListActiveAsync(
        SiteId site,
        AccountId? after,
        int take,
        CancellationToken cancellationToken) =>
        await sites.FindAsync(site, cancellationToken) is null
            ? []
            : await members.ListActiveIdsAsync(site, after, take, cancellationToken);

    /// <summary>
    /// Whether <paramref name="site"/>, which the scope has already entered, asks for Authors' posts to be reviewed before
    /// they go live (POST-010; PP5.17): the other half of who may publish there, beside each member's role. A site deleted
    /// since asks nothing, and has no members to publish anything.
    /// </summary>
    public async Task<bool> IsReviewRequiredAsync(SiteId site, CancellationToken cancellationToken) =>
        (await sites.FindAsync(site, cancellationToken))?.ReviewRequired ?? false;
}
