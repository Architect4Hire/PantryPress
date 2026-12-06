using System.Buffers.Binary;
using System.Buffers.Text;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// Which of a site's photos a page of the library holds (PP6.6): every one, or those that have come one status far, and every
/// member's or the caller's own. Whose photos a member may see at all is not narrowed here: every member sees every photo.
/// </summary>
internal sealed record MediaListFilter(MediaStatus? Status, bool Mine)
{
    private static readonly Dictionary<string, MediaStatus> StatusNames = new(StringComparer.Ordinal)
    {
        ["staged"] = MediaStatus.Staged,
        ["accepted"] = MediaStatus.Accepted,
        ["ready"] = MediaStatus.Ready,
        ["rejected"] = MediaStatus.Rejected,
    };

    /// <summary>Whether <paramref name="status"/> is none or one status's wire name exactly.</summary>
    public static bool IsStatus(string? status) => status is null || StatusNames.ContainsKey(status);

    /// <summary>The filter a query asks for, whose status <see cref="IsStatus"/> has passed.</summary>
    public static MediaListFilter From(ListMediaQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new(query.Status is { } name ? StatusNames[name] : null, query.Mine ?? false);
    }

    /// <summary>One byte that tells this filter from any other, so a cursor made under one is never read under another.</summary>
    internal byte Fingerprint() => (byte)(((Status is { } status ? (int)status + 1 : 0) << 1) | (Mine ? 1 : 0));
}

/// <summary>Where a page of the library ends: the last photo's upload time and id, in the list's order.</summary>
internal readonly record struct MediaListPosition(DateTimeOffset CreatedAt, MediaAssetId Photo);

/// <summary>
/// The cursor of a site's library (api-contract.md: cursor-based pagination; PP6.6): the last photo of a page, by upload time
/// and then id, both descending, opaque to the client so its shape can change. Nothing moves in this order once a photo is
/// uploaded, so a page is never shown twice; a photo deleted meanwhile is simply not there. It names a position, never a
/// site: a cursor from another site's library only positions this one. It is bound to its filter, so a page never continues
/// a different list.
/// </summary>
internal static class MediaListCursor
{
    // Eight bytes of UTC ticks, big-endian, then the photo's sixteen, then the filter's one.
    private const int IdOffset = sizeof(long);
    private const int FilterOffset = IdOffset + 16;
    private const int Length = FilterOffset + 1;

    /// <summary>The cursor that continues the list <paramref name="filter"/> makes after <paramref name="position"/>.</summary>
    public static string After(MediaListPosition position, MediaListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Span<byte> bytes = stackalloc byte[Length];
        BinaryPrimitives.WriteInt64BigEndian(bytes, position.CreatedAt.UtcTicks);
        if (!position.Photo.Value.TryWriteBytes(bytes[IdOffset..FilterOffset]))
        {
            throw new InvalidOperationException("A photo id is sixteen bytes.");
        }

        bytes[FilterOffset] = filter.Fingerprint();
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// The position a cursor continues after, when it is one <see cref="After"/> made for the list <paramref name="filter"/>
    /// makes, in its one spelling. Anything else is not a cursor here.
    /// </summary>
    public static bool TryRead(string? cursor, MediaListFilter filter, out MediaListPosition position)
    {
        ArgumentNullException.ThrowIfNull(filter);
        position = default;
        if (cursor is not { Length: > 0 and <= 64 } || !Base64Url.IsValid(cursor, out var decodedLength) || decodedLength != Length)
        {
            return false;
        }

        // Base64Url's own check passes padding its decoder then throws on, so a cursor holding any is refused here first; and
        // whatever else the decoder throws on is no cursor either, never a failure of the server's.
        Span<byte> bytes = stackalloc byte[Length];
        try
        {
            if (cursor.Contains('=', StringComparison.Ordinal)
                || !Base64Url.TryDecodeFromChars(cursor, bytes, out var written)
                || written != Length)
            {
                return false;
            }
        }
        catch (FormatException)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        if (ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        var read = new MediaListPosition(
            new DateTimeOffset(ticks, TimeSpan.Zero),
            new MediaAssetId(new Guid(bytes[IdOffset..FilterOffset])));
        if (!string.Equals(After(read, filter), cursor, StringComparison.Ordinal))
        {
            return false;
        }

        position = read;
        return true;
    }
}
