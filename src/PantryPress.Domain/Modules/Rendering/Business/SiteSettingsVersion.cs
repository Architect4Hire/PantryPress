using System.Security.Cryptography;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// Which of a site's settings page data was built from (ARCH-004; PP7.1). It is content-addressed, a SHA-256 of what of
/// the settings reaches page data - the applied theme snapshot's <c>settingsHash</c>, or its own content hash if PP11.4
/// decides the derived tokens must count too (customization spec 3.3) - so a Revert that restores a snapshot exactly
/// (CUS-T12) names the same settings again. Until any setting reaches page data (PP10.4, PP11.4) it is
/// <see cref="None"/>, which is also the default.
/// </summary>
internal readonly struct SiteSettingsVersion : IEquatable<SiteSettingsVersion>
{
    private readonly string? hash;

    private SiteSettingsVersion(string hash) => this.hash = hash;

    /// <summary>No settings yet: a site with no applied theme snapshot.</summary>
    public static SiteSettingsVersion None => default;

    /// <summary>Whether this is <see cref="None"/>.</summary>
    public bool IsNone => hash is null;

    /// <summary>The settings named by a theme snapshot's <c>settingsHash</c>, a SHA-256.</summary>
    public static SiteSettingsVersion FromSettingsHash(ReadOnlySpan<byte> settingsHash)
    {
        if (settingsHash.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settingsHash), settingsHash.Length, "A site's settings hash is a SHA-256.");
        }

        return new SiteSettingsVersion(Convert.ToHexStringLower(settingsHash));
    }

    /// <summary>How the version is written into a page-data version's canonical text: <c>none</c>, or lower-case hex.</summary>
    public override string ToString() => hash ?? "none";

    public bool Equals(SiteSettingsVersion other) => string.Equals(hash, other.hash, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is SiteSettingsVersion other && Equals(other);

    public override int GetHashCode() => hash is null ? 0 : StringComparer.Ordinal.GetHashCode(hash);

    public static bool operator ==(SiteSettingsVersion left, SiteSettingsVersion right) => left.Equals(right);

    public static bool operator !=(SiteSettingsVersion left, SiteSettingsVersion right) => !left.Equals(right);
}
