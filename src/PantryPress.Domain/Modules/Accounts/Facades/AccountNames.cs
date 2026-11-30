using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Accounts.DataLayer;

namespace PantryPress.Domain.Modules.Accounts.Facades;

/// <inheritdoc cref="IAccountNames"/>
internal sealed class AccountNames(AccountNamesDataLayer data) : IAccountNames
{
    public async Task<IReadOnlyDictionary<AccountId, string>> FindNamesAsync(
        IReadOnlyCollection<AccountId> accounts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        if (accounts.Count > IAccountNames.MaxAccounts)
        {
            throw new ArgumentOutOfRangeException(
                nameof(accounts),
                accounts.Count,
                $"Ask for at most {IAccountNames.MaxAccounts} accounts at a time.");
        }

        var found = await data.FindAsync([.. accounts.Select(a => a.Value).Distinct()], cancellationToken);
        return found.ToDictionary(f => new AccountId(f.Key), f => f.Value);
    }
}
