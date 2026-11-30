using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Sites.Contracts;

/// <summary>
/// The Owner turning the review policy on or off (POST-010; PP5.17), on the site the route's Owner policy entered. Setting
/// the value the site already holds changes nothing and records nothing; a change is audited. Turning it off leaves any
/// post waiting for review waiting: an Editor or Owner can still approve or return it, and its Author can now publish it.
/// </summary>
public interface ISiteReviewPolicyFacade
{
    /// <summary>
    /// Sets the policy. <see cref="SiteErrors.SiteNotFound"/> or <see cref="SiteErrors.SiteRoleRequired"/> as the policy
    /// answers; <see cref="SiteErrors.SiteChanged"/> when another change to the site landed at the same moment and nothing
    /// was set; a missing value is a field error.
    /// </summary>
    Task<Result<SiteReviewPolicy>> SetAsync(
        AccountId account,
        string siteSlug,
        SetReviewPolicyRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Turn the review policy on or off.</summary>
/// <param name="ReviewRequired">Required: true to ask for Authors' posts to be reviewed before they go live.</param>
public sealed record SetReviewPolicyRequest(bool? ReviewRequired);

/// <summary>What setting the review policy did.</summary>
/// <param name="ReviewRequired">The policy as it now stands.</param>
/// <param name="Changed">False when the site already held that value, and nothing was done.</param>
public sealed record SiteReviewPolicy(bool ReviewRequired, bool Changed);
