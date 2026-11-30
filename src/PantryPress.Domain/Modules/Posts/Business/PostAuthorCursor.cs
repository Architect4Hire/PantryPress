using System.Buffers.Text;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The cursor of the people a post may be by (api-contract.md: cursor-based pagination; PP5.19): the last one's id and
/// nothing else, so it carries nothing the page did not already show - the member list's own cursor holds the day someone
/// joined, which is the Owner's alone. It names a position, never a site: one from another site only positions this one's
/// list among its own members.
/// </summary>
internal static class PostAuthorCursor
{
    /// <inheritdoc cref="PostLimits.DefaultAuthorPageSize"/>
    public const int DefaultLimit = PostLimits.DefaultAuthorPageSize;

    private const int Length = 16;

    /// <summary>The cursor that continues the list after <paramref name="account"/>.</summary>
    public static string After(AccountId account) => Base64Url.EncodeToString(account.Value.ToByteArray());

    /// <summary>
    /// The position a cursor continues after, when it is one <see cref="After"/> made, in its one spelling. Anything else,
    /// nobody's id included, is not a cursor here.
    /// </summary>
    public static bool TryRead(string? cursor, out AccountId account)
    {
        account = default;
        if (cursor is not { Length: > 0 and <= 32 }
            || !Base64Url.IsValid(cursor, out var decodedLength)
            || decodedLength != Length)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[Length];
        if (!Base64Url.TryDecodeFromChars(cursor, bytes, out var written) || written != Length)
        {
            return false;
        }

        var read = new AccountId(new Guid(bytes));
        if (read.Value == Guid.Empty || !string.Equals(After(read), cursor, StringComparison.Ordinal))
        {
            return false;
        }

        account = read;
        return true;
    }
}
