namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// How much a site may keep in its photo library (MED-005, BILL-003; PP6.8), bound from <c>Media:Quota</c> in ApiService: one
/// number for every site until PP14's entitlements say each site's own. Limits live in configuration, not code (billing.md);
/// the default here is only what a host with no setting gets.
/// </summary>
public sealed class MediaQuotaOptions
{
    /// <summary>The configuration section ApiService binds.</summary>
    public const string Section = "Media:Quota";

    /// <summary>
    /// The bytes of originals one site may keep (PP6.8, owner-approved): two gibibytes by default, the smallest plan's "2 GB"
    /// (requirements 2.3), so a site no plan has named yet gets the least any plan gives. Counted as
    /// <see cref="Business.MediaStorageRules"/> says.
    /// </summary>
    public long SiteBytes { get; set; } = 2L * 1024 * 1024 * 1024;
}

/// <summary>
/// How many bytes of originals the entered site may keep (MED-005; PP6.8). Media asks this and never a plan (ARCH-010): today
/// it is one configured number (<see cref="ConfiguredMediaStorageAllowance"/>); PP14.10 answers it from the entitlements
/// facade instead, and decides there whether an account's sites share one allowance.
/// </summary>
internal interface IMediaStorageAllowance
{
    /// <summary>The entered site's allowance, in bytes; always positive.</summary>
    ValueTask<long> SiteBytesAsync(CancellationToken cancellationToken);
}

/// <summary>The allowance until PP14 (PP6.8): <see cref="MediaQuotaOptions.SiteBytes"/>, the same for every site.</summary>
internal sealed class ConfiguredMediaStorageAllowance(Microsoft.Extensions.Options.IOptions<MediaQuotaOptions> options)
    : IMediaStorageAllowance
{
    public ValueTask<long> SiteBytesAsync(CancellationToken cancellationToken) => ValueTask.FromResult(options.Value.SiteBytes);
}
