using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Business;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Accounts.DataLayer;

namespace PantryPress.Domain.Modules.Accounts.Facades;

/// <inheritdoc cref="IAccountProfileFacade"/>
internal sealed class AccountProfileFacade(
    IValidator<SetAccountProfileRequest> validator,
    AccountsDataLayer data) : IAccountProfileFacade
{
    public async Task<Result<AccountProfile>> GetAsync(AccountId account, CancellationToken cancellationToken) =>
        await data.FindAsync(account) is { } user
            ? new AccountProfile(user.DisplayName)
            : AccountErrors.AccountNotFound;

    public async Task<Result<AccountProfile>> SetAsync(
        AccountId account,
        SetAccountProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (await data.FindAsync(account) is not { } user)
        {
            return AccountErrors.AccountNotFound;
        }

        // A repeat saves nothing, so a retry never meets a change of its own.
        if (string.Equals(user.DisplayName, request.DisplayName, StringComparison.Ordinal))
        {
            return new AccountProfile(user.DisplayName);
        }

        await data.SetDisplayNameAsync(user, request.DisplayName);
        return await data.SaveChangesAsync(cancellationToken) == SaveOutcome.Saved
            ? new AccountProfile(request.DisplayName)
            : AccountErrors.ChangedElsewhere;
    }
}
