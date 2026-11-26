using System.Buffers.Binary;
using System.Buffers.Text;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The cursor of a post's revision history (api-contract.md: cursor-based pagination; PP5.4): the number of the last
/// revision on a page, opaque to the client so its shape can change. History is never rewritten, so a page never shifts
/// under a cursor and nothing is ever missed or shown twice. It names a position, never a post or a site: a cursor from
/// another post's history only positions this one.
/// </summary>
internal static class PostRevisionCursor
{
    /// <inheritdoc cref="PostLimits.DefaultRevisionPageSize"/>
    public const int DefaultLimit = PostLimits.DefaultRevisionPageSize;

    /// <inheritdoc cref="PostLimits.MaxRevisionPageSize"/>
    public const int MaxLimit = PostLimits.MaxRevisionPageSize;

    private const int Length = sizeof(int);

    /// <summary>The cursor that continues the history after revision <paramref name="number"/>.</summary>
    public static string After(int number)
    {
        Span<byte> bytes = stackalloc byte[Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, number);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// The revision number a cursor continues after, when it is one <see cref="After"/> made: exactly those bytes, in that
    /// one spelling, naming a number a revision could have. Anything else is not a cursor here.
    /// </summary>
    public static bool TryRead(string? cursor, out int number)
    {
        number = 0;
        if (cursor is not { Length: > 0 and <= 16 } || !Base64Url.IsValid(cursor, out var decodedLength) || decodedLength != Length)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[Length];
        if (!Base64Url.TryDecodeFromChars(cursor, bytes, out var written) || written != Length)
        {
            return false;
        }

        var read = BinaryPrimitives.ReadInt32BigEndian(bytes);
        if (read < 1 || !string.Equals(After(read), cursor, StringComparison.Ordinal))
        {
            return false;
        }

        number = read;
        return true;
    }
}
