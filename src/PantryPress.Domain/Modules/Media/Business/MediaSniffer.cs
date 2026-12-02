using System.Buffers.Binary;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// What a file is, from its own first bytes (MED-001; PP6.2), never from its name or what the request said. Pure: it reads the
/// bytes it is given and decodes nothing, because an unscanned file is never decoded (media.md). Each type is one fixed
/// signature at the very start, and anything else - another image format, a document, an archive, a page, a program, an empty
/// or cut-short file - is no photo.
/// <para>
/// A file that starts as a photo and goes on as something else (a polyglot: a JPEG with an archive or a page after it) is a
/// photo here. That is safe because nothing ever serves the original: it is kept private, and what readers are sent is made
/// from it again (PP6.5), which keeps the picture and nothing after it.
/// </para>
/// </summary>
internal static class MediaSniffer
{
    /// <summary>
    /// How many leading bytes are read to decide. Enough for every signature, and for a HEIC file's whole type box with a
    /// long list of compatible brands; a type box longer than this is not read on, and a file that needs it is no photo.
    /// </summary>
    public const int HeadLength = 128;

    private static ReadOnlySpan<byte> Jpeg => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> Png => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The length of the first chunk of every PNG, and its name: a PNG always starts with its header chunk.</summary>
    private static ReadOnlySpan<byte> PngHeaderChunk => [0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];

    private static ReadOnlySpan<byte> Riff => "RIFF"u8;

    private static ReadOnlySpan<byte> WebP => "WEBP"u8;

    private static ReadOnlySpan<byte> FileType => "ftyp"u8;

    /// <summary>The three ways a WebP file's first chunk is written: lossy, lossless, and extended.</summary>
    private static readonly string[] WebPChunks = ["VP8 ", "VP8L", "VP8X"];

    /// <summary>The brands a file whose main brand says HEVC-coded HEIF is.</summary>
    private static readonly string[] HeicBrands = ["heic", "heix", "hevc", "hevx"];

    /// <summary>
    /// The general HEIF brands: they say only that the file is HEIF, which an AVIF file is too, so they are a HEIC photo only
    /// beside a HEIC brand among the compatible ones.
    /// </summary>
    private static readonly string[] GeneralHeifBrands = ["mif1", "msf1"];

    /// <summary>AV1-coded HEIF, which is not one of the types a photo may be. Named anywhere in the box, the file is refused.</summary>
    private static readonly string[] AvifBrands = ["avif", "avis"];

    /// <summary>The smallest type box: its size, its name, a main brand, and a minor version.</summary>
    private const int MinFileTypeBox = 16;

    /// <summary>What <paramref name="head"/>, a file's first bytes, says the file is; or null when it is no photo.</summary>
    public static MediaType? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith(Jpeg))
        {
            return MediaType.Jpeg;
        }

        if (head.Length >= 16 && head.StartsWith(Png) && head[8..16].SequenceEqual(PngHeaderChunk))
        {
            return MediaType.Png;
        }

        if (head.Length >= 16 && head.StartsWith(Riff) && head[8..12].SequenceEqual(WebP) && IsOneOf(head[12..16], WebPChunks))
        {
            return MediaType.WebP;
        }

        return IsHeic(head) ? MediaType.Heic : null;
    }

    /// <summary>
    /// An ISO base media file whose first box is its type box, whole within <paramref name="head"/>, saying it is HEIC: the
    /// main brand a HEIC one, or a general HEIF one with a HEIC brand among the compatible ones, and no AVIF brand anywhere.
    /// A box whose size is 0 (to the end of the file) or 1 (a 64-bit size follows) is never a type box, so either is refused.
    /// </summary>
    private static bool IsHeic(ReadOnlySpan<byte> head)
    {
        if (head.Length < MinFileTypeBox || !head[4..8].SequenceEqual(FileType))
        {
            return false;
        }

        var size = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (size < MinFileTypeBox || size % 4 != 0 || size > head.Length)
        {
            return false;
        }

        var box = head[..(int)size];
        var major = box[8..12];

        // The minor version (12..16) is a number, not a brand, so the compatible brands start after it.
        var compatible = new List<string>();
        for (var at = MinFileTypeBox; at < box.Length; at += 4)
        {
            compatible.Add(Brand(box[at..(at + 4)]));
        }

        if (AvifBrands.Contains(Brand(major), StringComparer.Ordinal) || compatible.Any(b => AvifBrands.Contains(b, StringComparer.Ordinal)))
        {
            return false;
        }

        return IsOneOf(major, HeicBrands)
            || (IsOneOf(major, GeneralHeifBrands) && compatible.Any(b => HeicBrands.Contains(b, StringComparer.Ordinal)));
    }

    private static bool IsOneOf(ReadOnlySpan<byte> fourBytes, string[] names) =>
        names.Contains(Brand(fourBytes), StringComparer.Ordinal);

    /// <summary>
    /// Four bytes as the four characters they are, byte for byte: a byte above ASCII becomes a character no brand has, so
    /// nothing is matched by accident of an encoding.
    /// </summary>
    private static string Brand(ReadOnlySpan<byte> fourBytes) =>
        string.Create(4, fourBytes.ToArray(), (chars, bytes) =>
        {
            for (var i = 0; i < 4; i++)
            {
                chars[i] = (char)bytes[i];
            }
        });
}
