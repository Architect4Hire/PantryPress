using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Tests.TwoSite;

/// <summary>
/// Account rows for tests whose seeded members need one (PP5.19): the harness's members are ids alone, so an address or a
/// name is somebody's only once a test says so.
/// </summary>
internal static class AccountRows
{
    /// <summary>An account with a confirmed address of its own, called <paramref name="name"/>, or nothing.</summary>
    public static ApplicationUser NewAccount(AccountId account, string? name)
    {
        var email = EmailOf(account);
        return new ApplicationUser
        {
            Id = account.Value,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            DisplayName = name,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString(),
        };
    }

    /// <summary>The address <see cref="NewAccount"/> gives an account, for proving no answer carries it.</summary>
    public static string EmailOf(AccountId account) => $"cook-{account.Value:N}@example.test";
}
