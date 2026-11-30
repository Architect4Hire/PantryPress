using Microsoft.AspNetCore.Identity;

namespace PantryPress.Domain.Modules.Accounts;

/// <summary>
/// A PantryPress account (ACCT-001). Platform data with no <c>SiteId</c>: one account can belong to many sites, and
/// site roles come from membership, not Identity roles. The key is a <see cref="Guid"/> because Identity's stores
/// convert keys to and from strings; a typed id arrives at the Accounts contracts when another module needs one.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>
    /// What this person is called on what they write (POST-004; PP5.19a), exactly as they typed it; null until they say. The
    /// same on every blog they write for, and never taken from their address. Personal data: never logged or audited.
    /// </summary>
    public string? DisplayName { get; set; }
}
