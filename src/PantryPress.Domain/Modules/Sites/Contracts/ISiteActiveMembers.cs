using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Sites.Contracts;

/// <summary>
/// Which accounts are active members of the site a scope entered (SITE-010; PP5.19), by id and nothing else: no role, no
/// standing, no address, no date. Posts reads it to offer an Owner or Editor the people a post may be by (POST-004). It
/// takes no site, so it can never be pointed at another one: a scope that has entered no site is a bug, and throws. It
/// decides nothing about who may ask: the caller's role is the asking facade's to check, and the member list, with roles
/// and addresses, stays the Owner's alone (<see cref="ISiteMembersFacade"/>).
/// </summary>
public interface ISiteActiveMembers
{
    /// <summary>
    /// Up to <paramref name="take"/> of the entered site's active members after <paramref name="after"/>, in the database's
    /// own order of their ids, so an order that says nothing about who joined when. A deleted site has none.
    /// </summary>
    Task<IReadOnlyList<AccountId>> ListForEnteredSiteAsync(AccountId? after, int take, CancellationToken cancellationToken);
}
