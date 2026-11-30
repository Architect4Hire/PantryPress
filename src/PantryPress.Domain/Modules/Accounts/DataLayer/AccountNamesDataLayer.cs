using PantryPress.Domain.Modules.Accounts.Repositories;

namespace PantryPress.Domain.Modules.Accounts.DataLayer;

/// <summary>
/// Composes the name repository for <c>IAccountNames</c> (ARCH-002; PP5.19). Apart from <see cref="AccountsDataLayer"/>, so a
/// host that only names accounts needs none of Identity.
/// </summary>
internal sealed class AccountNamesDataLayer(AccountNameRepository names)
{
    /// <summary>The display names of the accounts with these ids that have one.</summary>
    public Task<IReadOnlyDictionary<Guid, string>> FindAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        names.FindAsync(ids, cancellationToken);
}
