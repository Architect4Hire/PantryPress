using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace PantryPress.Domain.Modules.Rendering.Contracts;

/// <summary>
/// The name of one site's page data as a whole (ARCH-006; PP7.1): the SHA-256 of a page-data version's canonical text, as
/// 64 lower-case hex characters, so the same inputs always name the same version. It is meant to name the build's prefix
/// (<c>pp-pagedata/{siteId}/{version}/</c>) and the live pointer (PP7.11, PP7.12) once PP7.11 settles which of a build's
/// inputs the name must hold. A name read back from storage is believed only through <see cref="TryParse"/>, which takes the
/// canonical spelling alone; <c>default</c> names nothing and refuses to be written, so no path is ever built from it.
/// </summary>
public readonly record struct PageDataVersionId
{
    /// <summary>How many characters a name has: a SHA-256 in hex.</summary>
    public const int Length = SHA256.HashSizeInBytes * 2;

    private PageDataVersionId(string value) => Value = value;

    /// <summary>The name, 64 lower-case hex characters; <see langword="null"/> only for <c>default</c>.</summary>
    public string? Value { get; }

    /// <summary>The name of the version whose canonical text hashes to <paramref name="hash"/>.</summary>
    internal static PageDataVersionId FromHash(ReadOnlySpan<byte> hash)
    {
        if (hash.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(hash), hash.Length, "A page-data version is named by a SHA-256.");
        }

        return new PageDataVersionId(Convert.ToHexStringLower(hash));
    }

    /// <summary>
    /// Reads a name back. Only the canonical spelling is a name: exactly <see cref="Length"/> characters of <c>0-9</c> and
    /// <c>a-f</c>. Upper case, white space, a prefix, or any other length is refused, never tidied, so one version has one
    /// spelling in every key and path that holds it.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out PageDataVersionId version)
    {
        version = default;
        if (text is null || text.Length != Length)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        version = new PageDataVersionId(text);
        return true;
    }

    /// <summary>The name; a <c>default</c> id throws rather than write an empty segment into a path or key.</summary>
    public override string ToString() =>
        Value ?? throw new InvalidOperationException("A default page-data version id names no version.");
}
