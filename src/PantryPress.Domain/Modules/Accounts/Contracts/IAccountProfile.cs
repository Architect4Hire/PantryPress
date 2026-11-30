using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Accounts.Contracts;

/// <summary>
/// What a signed-in person is called where their writing is named (POST-004; PP5.19a). One name per account, the same on
/// every blog it writes for. Each call is about the caller's own account alone. The name is never logged or audited, and
/// changing it ends no session.
/// </summary>
public interface IAccountProfileFacade
{
    /// <summary>The account's profile, or <see cref="AccountErrors.AccountNotFound"/>.</summary>
    Task<Result<AccountProfile>> GetAsync(AccountId account, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the account's profile. A name is kept exactly as sent; none clears it. Setting what the account already
    /// holds saves nothing. Otherwise a validation error, <see cref="AccountErrors.AccountNotFound"/>, or
    /// <see cref="AccountErrors.ChangedElsewhere"/> when the account changed at the same moment.
    /// </summary>
    Task<Result<AccountProfile>> SetAsync(
        AccountId account,
        SetAccountProfileRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// The display names of accounts another module already holds by id, for naming whose writing something is (POST-004;
/// PP5.19). It answers only for the ids it is given, never searches, and says nothing else about an account - above all not
/// its address (<see cref="IAccountDirectory"/>). It does not decide who may ask: the asking facade does. A name is the
/// person's own current one, read when it is shown and never held in a cache or a revision. The one copy kept is a retried
/// write's stored answer, which says what the write answered then, for as long as idempotency keeps it.
/// </summary>
public interface IAccountNames
{
    /// <summary>The most ids one call answers for: a page of a list, at its largest.</summary>
    public const int MaxAccounts = 100;

    /// <summary>
    /// The name of each of <paramref name="accounts"/> that has one, as its owner typed it. An account with no name, and one
    /// with no row, are both missing from the answer. More than <see cref="MaxAccounts"/> ids is a bug, and throws.
    /// </summary>
    Task<IReadOnlyDictionary<AccountId, string>> FindNamesAsync(
        IReadOnlyCollection<AccountId> accounts,
        CancellationToken cancellationToken);
}

/// <summary>An account's profile, replaced whole.</summary>
/// <param name="DisplayName">
/// What to call this person on what they write, up to 100 characters on one line, kept exactly as sent; missing or null to
/// have no name.
/// </param>
public sealed record SetAccountProfileRequest(string? DisplayName);

/// <summary>An account's profile, as its owner sees it.</summary>
/// <param name="DisplayName">What this person is called on what they write; null until they say.</param>
public sealed record AccountProfile(string? DisplayName);
