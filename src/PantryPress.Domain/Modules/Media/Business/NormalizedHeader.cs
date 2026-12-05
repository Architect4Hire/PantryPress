using System.Buffers.Binary;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>How wide and tall a photo is as it is seen, upright (PP6.4).</summary>
internal readonly record struct PhotoSize(int Width, int Height);

/// <summary>
/// Reads a normalized copy's size from its first bytes (PP6.4), so a delivery that finds one already kept - by an earlier one
/// that went no further - can make the photo ready without reading it again. Only the two shapes a normalized copy is ever
/// written in are read: a PNG, whose size is its first chunk, and a JPEG written with no metadata, whose frame header comes
/// within its first few hundred bytes. Anything else is no normalized copy, and is made again. Pure, and never trusted with
/// anything but this module's own files.
/// </summary>
internal static class NormalizedHeader
{
    /// <summary>How much of a normalized copy is read for its size: far more than either shape's header needs.</summary>
    public const int ReadLength = 64 * 1024;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The size <paramref name="header"/> states, or null when it is not the start of a normalized copy.</summary>
    public static PhotoSize? Read(ReadOnlySpan<byte> header)
    {
        var size = header.StartsWith(PngSignature) ? Png(header)
            : header.Length >= 2 && header[0] == 0xFF && header[1] == 0xD8 ? Jpeg(header)
            : null;
        return size is { } s && PhotoNormalizing.Fits(s.Width, s.Height) ? s : null;
    }

    /// <summary>
    /// Which of the two shapes <paramref name="header"/> is, by its signature alone, or null when it is neither. What readers
    /// are sent is made by reading the copy as this, never as a shape the image library guessed (PP6.5). It says nothing about
    /// the size - a copy claiming more pixels than may be read is still a JPEG or a PNG, and is refused for that by the
    /// header check where it is read, which tells that apart from a file that is no copy at all.
    /// </summary>
    public static NormalizedFormat? FormatOf(ReadOnlySpan<byte> header) =>
        header.StartsWith(PngSignature) ? NormalizedFormat.Png
            : header.Length >= 2 && header[0] == 0xFF && header[1] == 0xD8 ? NormalizedFormat.Jpeg
            : null;

    // The signature, then the IHDR chunk: its length (13), its type, then the width and height.
    private static PhotoSize? Png(ReadOnlySpan<byte> header) =>
        header.Length >= 24 && header.Slice(12, 4).SequenceEqual("IHDR"u8)
            ? Size(BinaryPrimitives.ReadUInt32BigEndian(header[16..]), BinaryPrimitives.ReadUInt32BigEndian(header[20..]))
            : null;

    // The segments after the start marker, each a marker and its length, up to the first frame header (SOF0 to SOF15 but for
    // DHT, JPG, and DAC), which holds the precision, then the height and width.
    private static PhotoSize? Jpeg(ReadOnlySpan<byte> header)
    {
        var at = 2;
        while (at + 4 <= header.Length && header[at] == 0xFF)
        {
            var marker = header[at + 1];
            var length = BinaryPrimitives.ReadUInt16BigEndian(header[(at + 2)..]);
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return at + 9 <= header.Length
                    ? Size(BinaryPrimitives.ReadUInt16BigEndian(header[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(header[(at + 5)..]))
                    : null;
            }

            if (marker == 0xDA || length < 2)
            {
                return null;
            }

            at += 2 + length;
        }

        return null;
    }

    private static PhotoSize? Size(uint width, uint height) =>
        width is >= 1 and <= int.MaxValue && height is >= 1 and <= int.MaxValue ? new PhotoSize((int)width, (int)height) : null;
}
