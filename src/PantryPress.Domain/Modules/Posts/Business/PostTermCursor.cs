using System.Buffers.Binary;
using System.Buffers.Text;
using System.Text;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>Where a page of a site's categories or tags ends: the last word's name and id, in the list's order.</summary>
public readonly record struct PostTermPosition(string Name, PostTermId Term);

/// <summary>
/// The cursor of a site's category or tag list (api-contract.md: cursor-based pagination; PP5.5): the last word of a page,
/// by name and then id, both ascending, opaque to the client so its shape can change. A word added or renamed while the
/// list is being paged moves in it, so it may be missed or shown twice; nothing else moves. It names a position, never a
/// site or a kind: a cursor from another list only positions this one, and a cursor from another site's list only
/// positions this site's.
/// </summary>
internal static class PostTermCursor
{
    /// <inheritdoc cref="PostTermLimits.DefaultPageSize"/>
    public const int DefaultLimit = PostTermLimits.DefaultPageSize;

    /// <inheritdoc cref="PostTermLimits.MaxPageSize"/>
    public const int MaxLimit = PostTermLimits.MaxPageSize;

    private const int IdLength = 16;
    private const int LengthPrefix = sizeof(ushort);

    /// <summary>A name is at most sixty UTF-16 units, so at most three bytes each in UTF-8.</summary>
    private const int MaxNameBytes = PostTermLimits.MaxNameLength * 3;

    private const int MaxLength = LengthPrefix + MaxNameBytes + IdLength;

    /// <summary>The longest text <see cref="After"/> can write: four Base64 characters per three bytes.</summary>
    private const int MaxTextLength = ((MaxLength + 2) / 3 * 4) + 4;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The cursor that continues the list after <paramref name="position"/>.</summary>
    public static string After(PostTermPosition position)
    {
        var name = Utf8.GetBytes(position.Name);
        if (name.Length > MaxNameBytes)
        {
            throw new InvalidOperationException("A name is at most sixty characters.");
        }

        var bytes = new byte[LengthPrefix + name.Length + IdLength];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)name.Length);
        name.CopyTo(bytes, LengthPrefix);
        if (!position.Term.Value.TryWriteBytes(bytes.AsSpan(LengthPrefix + name.Length)))
        {
            throw new InvalidOperationException("A term id is sixteen bytes.");
        }

        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// The position a cursor continues after, when it is one <see cref="After"/> made: exactly those bytes, in that one
    /// spelling, naming a name and an id a word could have. Anything else is not a cursor here.
    /// </summary>
    public static bool TryRead(string? cursor, out PostTermPosition position)
    {
        position = default;
        if (cursor is not { Length: > 0 } || cursor.Length > MaxTextLength
            || !Base64Url.IsValid(cursor, out var decodedLength)
            || decodedLength < LengthPrefix + IdLength
            || decodedLength > MaxLength)
        {
            return false;
        }

        var bytes = new byte[decodedLength];
        if (!Base64Url.TryDecodeFromChars(cursor, bytes, out var written) || written != decodedLength)
        {
            return false;
        }

        var nameLength = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        if (nameLength != decodedLength - LengthPrefix - IdLength)
        {
            return false;
        }

        string name;
        try
        {
            name = Utf8.GetString(bytes, LengthPrefix, nameLength);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        var read = new PostTermPosition(name, new PostTermId(new Guid(bytes.AsSpan(LengthPrefix + nameLength))));
        if (!string.Equals(After(read), cursor, StringComparison.Ordinal))
        {
            return false;
        }

        position = read;
        return true;
    }
}
