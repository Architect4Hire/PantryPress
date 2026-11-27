using System.Buffers.Binary;
using System.Buffers.Text;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>Where a page of posts ends: the last post's edit time and id, in the list's order.</summary>
public readonly record struct PostListPosition(DateTimeOffset UpdatedAt, PostId Post);

/// <summary>
/// The cursor of a site's post list (api-contract.md: cursor-based pagination; PP5.6): the last post of a page, by edit
/// time and then id, both descending, opaque to the client so its shape can change. A post saved while the list is being
/// paged moves to the top, so it may be missed or shown twice; nothing else moves. It names a position, never a site: a
/// cursor from another site's list only positions this one. It is bound to its list's filter: a cursor made under one
/// search, status, or tab is not a cursor under another, so a page never continues a different list.
/// </summary>
public static class PostListCursor
{
    /// <inheritdoc cref="PostLimits.DefaultPostPageSize"/>
    public const int DefaultLimit = PostLimits.DefaultPostPageSize;

    /// <inheritdoc cref="PostLimits.MaxPostPageSize"/>
    public const int MaxLimit = PostLimits.MaxPostPageSize;

    // Eight bytes of UTC ticks, big-endian, then the post's sixteen, then the filter's eight-byte fingerprint.
    private const int IdOffset = sizeof(long);
    private const int FilterOffset = IdOffset + 16;
    private const int Length = FilterOffset + sizeof(ulong);

    /// <summary>The cursor that continues the list <paramref name="filter"/> makes after <paramref name="position"/>.</summary>
    public static string After(PostListPosition position, PostListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Span<byte> bytes = stackalloc byte[Length];
        BinaryPrimitives.WriteInt64BigEndian(bytes, position.UpdatedAt.UtcTicks);
        if (!position.Post.Value.TryWriteBytes(bytes[IdOffset..FilterOffset]))
        {
            throw new InvalidOperationException("A post id is sixteen bytes.");
        }

        BinaryPrimitives.WriteUInt64BigEndian(bytes[FilterOffset..], filter.Fingerprint());
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// The position a cursor continues after, when it is one this made for the list <paramref name="filter"/> makes:
    /// exactly the bytes <see cref="After"/> writes, in its one spelling, under that filter. Anything else is not a cursor
    /// here.
    /// </summary>
    public static bool TryRead(string? cursor, PostListFilter filter, out PostListPosition position)
    {
        ArgumentNullException.ThrowIfNull(filter);
        position = default;
        if (cursor is not { Length: > 0 and <= 64 } || !Base64Url.IsValid(cursor, out var decodedLength) || decodedLength != Length)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[Length];
        if (!Base64Url.TryDecodeFromChars(cursor, bytes, out var written) || written != Length)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        if (ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        var read = new PostListPosition(new DateTimeOffset(ticks, TimeSpan.Zero), new PostId(new Guid(bytes[IdOffset..FilterOffset])));
        if (!string.Equals(After(read, filter), cursor, StringComparison.Ordinal))
        {
            return false;
        }

        position = read;
        return true;
    }
}
