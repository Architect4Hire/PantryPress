using FluentValidation;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Domain.Modules.Sites.DataLayer;

namespace PantryPress.Domain.Modules.Sites.Facades;

/// <inheritdoc cref="ISiteReviewPolicyFacade"/>
/// <remarks>
/// Who may publish on the site is a security setting, so a change is audited, staged immediately before the save, and a
/// repeat records nothing (backend.md, PP1.11). The site row is the tenant root's: only this module writes it, and only the
/// one column changes.
/// </remarks>
internal sealed class SiteReviewPolicyFacade(
    IValidator<SetReviewPolicyRequest> validator,
    SitesDataLayer data,
    ISiteMembershipFacade memberships,
    ISiteContext siteContext,
    IAuditLog audit) : ISiteReviewPolicyFacade
{
    public async Task<Result<SiteReviewPolicy>> SetAsync(
        AccountId account,
        string siteSlug,
        SetReviewPolicyRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // The route's Owner policy already decided and entered the site; asking again reads the request's cached answer.
        if (await memberships.FindAsync(account, siteSlug, cancellationToken) is not { } membership)
        {
            return SiteErrors.SiteNotFound;
        }

        if (membership.Role != SiteRole.Owner)
        {
            return SiteErrors.SiteRoleRequired;
        }

        var site = siteContext.Required;
        if (membership.SiteId != site)
        {
            throw new InvalidOperationException("The request's site is not the one its route names.");
        }

        var wanted = request.ReviewRequired!.Value;
        if (await data.FindForChangeAsync(site, cancellationToken) is not { } row)
        {
            return SiteErrors.SiteNotFound;
        }

        // Already so: nothing changes, and nothing is recorded, so a retry with or without its key is safe.
        if (row.ReviewRequired == wanted)
        {
            return new SiteReviewPolicy(wanted, Changed: false);
        }

        audit.Record(SiteAudit.ReviewPolicySet(account, site, row.ReviewRequired, wanted), SiteScope.Current);
        SitesDataLayer.StageReviewPolicy(row, wanted);
        return await data.SaveReviewPolicyAsync(site, wanted, cancellationToken)
            ? new SiteReviewPolicy(wanted, Changed: true)
            : SiteErrors.SiteChanged;
    }
}
