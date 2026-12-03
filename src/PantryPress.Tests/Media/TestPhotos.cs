using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using ImageMagick;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Media;

/// <summary>
/// Real photos for PP6.4's tests, made in the test. Every one starts as a PNG written here byte by byte - ImageMagick's
/// security policy refuses its own blank canvases, as it refuses everything but the photo types - and is then written as a
/// JPEG or WebP, with whatever turn, location, and colour profile a test needs, by ImageMagick under that same policy, which
/// is loaded first. The one HEIC is a file (<see cref="SidewaysHeic"/>), because nothing PantryPress carries writes HEIC.
/// </summary>
internal static class TestPhotos
{
    /// <summary>Orange, the colour most of every test photo is.</summary>
    public static readonly (byte R, byte G, byte B) Orange = (240, 140, 20);

    /// <summary>Blue, the colour of the block in each test photo's top-left corner as it is stored.</summary>
    public static readonly (byte R, byte G, byte B) Blue = (20, 60, 230);

    private static readonly uint[] CrcTable = BuildCrcTable();

    static TestPhotos() => MagickPhotoNormalizer.EnsureConfigured();

    /// <summary>
    /// A HEIC photo 4032 by 3024 as stored, turned a quarter clockwise by its container - and by its EXIF orientation too, as
    /// a phone writes it - so it is seen 3024 by 4032. It holds a GPS location, a camera's name, and an Adobe RGB profile. The
    /// blue block is the stored top-left 1000 by 500, so seen upright it is the top-right 500 by 1000. Made with libheif's
    /// <c>heif-enc</c> from a JPEG holding the same, then its EXIF orientation set to 6 with exiftool.
    /// </summary>
    public static byte[] SidewaysHeic() => File.ReadAllBytes(Path.Combine(ThisDirectory(), "Photos", "sideways-gps-adobe-rgb.heic"));

    /// <summary>
    /// An animated WebP, 32 by 24: a frame of orange (240, 140, 20), then one of green (0, 200, 0). A file, because the
    /// security policy lets nothing write WebP; made with Magick.NET outside it.
    /// </summary>
    public static byte[] AnimatedWebP() => File.ReadAllBytes(Path.Combine(ThisDirectory(), "Photos", "animated-orange-then-green.webp"));

    /// <summary>
    /// <paramref name="jpeg"/> with <paramref name="profile"/> put in as its ICC profile (APP2) right after its start, whatever
    /// its pixels are: what an editor that tags the wrong profile writes.
    /// </summary>
    public static byte[] WithIccProfile(byte[] jpeg, byte[] profile)
    {
        var length = 2 + 12 + 2 + profile.Length;
        byte[] segment = [0xFF, 0xE2, (byte)(length >> 8), (byte)length, .. "ICC_PROFILE"u8, 0x00, 0x01, 0x01, .. profile];
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }

    /// <summary>
    /// An orange PNG <paramref name="width"/> by <paramref name="height"/> with a blue block in its top-left quarter -
    /// opaque, or with its bottom half see-through when <paramref name="transparentBottom"/>; 16 bits a sample when asked.
    /// </summary>
    public static byte[] Png(int width, int height, bool transparentBottom = false, bool sixteenBits = false, bool alpha = false)
    {
        var hasAlpha = alpha || transparentBottom;
        return Png(width, height, hasAlpha, sixteenBits, (x, y) =>
        {
            var (r, g, b) = x < width / 2 && y < height / 2 ? Blue : Orange;
            return (r, g, b, transparentBottom && y >= height / 2 ? (byte)0 : (byte)255);
        });
    }

    /// <summary>A PNG of the pixels <paramref name="pixel"/> gives, written by hand: IHDR, one IDAT, IEND, and nothing else.</summary>
    public static byte[] Png(int width, int height, bool alpha, bool sixteenBits, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        var channels = alpha ? 4 : 3;
        var sampleBytes = sixteenBits ? 2 : 1;
        var raw = new MemoryStream();
        var row = new byte[1 + (width * channels * sampleBytes)];
        for (var y = 0; y < height; y++)
        {
            row[0] = 0;
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                var at = 1 + (x * channels * sampleBytes);
                foreach (var sample in alpha ? new[] { r, g, b, a } : [r, g, b])
                {
                    row[at] = sample;
                    if (sixteenBits)
                    {
                        row[at + 1] = sample;
                    }

                    at += sampleBytes;
                }
            }

            raw.Write(row);
        }

        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(zlib);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = (byte)(sixteenBits ? 16 : 8);
        header[9] = (byte)(alpha ? 6 : 2);
        return PngOf([("IHDR", header), ("IDAT", compressed.ToArray()), ("IEND", [])]);
    }

    /// <summary>A PNG made of exactly these chunks, each with its length and CRC.</summary>
    public static byte[] PngOf(IEnumerable<(string Type, byte[] Data)> chunks)
    {
        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        foreach (var (type, data) in chunks)
        {
            var typeBytes = Encoding.ASCII.GetBytes(type);
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            png.Write(typeBytes);
            png.Write(data);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc([.. typeBytes, .. data]));
            png.Write(crc);
        }

        return png.ToArray();
    }

    /// <summary>
    /// <paramref name="png"/> written as <paramref name="format"/> by ImageMagick, after <paramref name="alter"/> - a turn, a
    /// location, a colour profile - has been made to it.
    /// </summary>
    public static byte[] Convert(byte[] png, MagickFormat format, Action<MagickImage>? alter = null)
    {
        using var image = new MagickImage(png, new MagickReadSettings { Format = MagickFormat.Png });
        alter?.Invoke(image);
        return image.ToByteArray(format);
    }

    /// <summary>A JPEG of the usual test photo, stored sideways with an orientation, and with a GPS location and a camera's name.</summary>
    public static byte[] JpegWithOrientation(Orientation orientation, int width = 64, int height = 48) =>
        Convert(Png(width, height), MagickFormat.Jpeg, image =>
        {
            var exif = LocationExif();
            exif.SetValue(ExifTag.Orientation, (ushort)orientation);
            image.SetProfile(exif);
            image.Orientation = orientation;
            image.Quality = 95;
        });

    /// <summary>An EXIF profile holding a GPS location (Chicago) and a camera's make and model.</summary>
    public static ExifProfile LocationExif()
    {
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(41, 1), new Rational(52, 1), new Rational(48, 1)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "W");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(87, 1), new Rational(37, 1), new Rational(48, 1)]);
        exif.SetValue(ExifTag.Make, "ProbeCam");
        exif.SetValue(ExifTag.Model, "Lemon 12");
        return exif;
    }

    /// <summary>An XMP packet holding a location of its own, apart from any EXIF.</summary>
    public static XmpProfile LocationXmp() => new(Encoding.UTF8.GetBytes(
        """
        <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
        <rdf:Description rdf:about="" xmlns:exif="http://ns.adobe.com/exif/1.0/" exif:GPSLatitude="41,52.8N" exif:GPSLongitude="87,37.8W"/>
        </rdf:RDF></x:xmpmeta>
        """));

    /// <summary>The colour of the pixel at <paramref name="x"/>, <paramref name="y"/> of a JPEG or PNG, and its opacity.</summary>
    public static (byte R, byte G, byte B, byte A) PixelAt(byte[] photo, int x, int y)
    {
        using var image = new MagickImage(photo);
        var color = image.GetPixels().GetPixel(x, y).ToColor()!;
        return (color.R, color.G, color.B, color.A);
    }

    /// <summary>Whether two colours are within <paramref name="tolerance"/> of each other in every channel, as JPEG leaves them.</summary>
    public static bool Near((byte R, byte G, byte B) expected, (byte R, byte G, byte B, byte A) actual, int tolerance = 24) =>
        Math.Abs(expected.R - actual.R) <= tolerance
        && Math.Abs(expected.G - actual.G) <= tolerance
        && Math.Abs(expected.B - actual.B) <= tolerance;

    /// <summary>The markers of a JPEG's segments, in order, up to the start of its scan.</summary>
    public static IReadOnlyList<byte> JpegMarkers(byte[] jpeg)
    {
        Assert.True(jpeg.AsSpan().StartsWith((byte[])[0xFF, 0xD8]), "Not a JPEG.");
        var markers = new List<byte>();
        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF)
        {
            var marker = jpeg[at + 1];
            markers.Add(marker);
            if (marker == 0xDA)
            {
                break;
            }

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
        }

        return markers;
    }

    /// <summary>The number of colour components a JPEG's frame header says it has.</summary>
    public static int JpegComponents(byte[] jpeg)
    {
        var at = 2;
        while (at + 4 <= jpeg.Length)
        {
            var marker = jpeg[at + 1];
            if (marker is >= 0xC0 and <= 0xC3)
            {
                return jpeg[at + 9];
            }

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
        }

        throw new InvalidOperationException("No frame header.");
    }

    /// <summary>The types of a PNG's chunks, in order.</summary>
    public static IReadOnlyList<string> PngChunks(byte[] png)
    {
        var chunks = new List<string>();
        var at = 8;
        while (at + 8 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            chunks.Add(Encoding.ASCII.GetString(png, at + 4, 4));
            at += 12 + length;
        }

        return chunks;
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static string ThisDirectory([CallerFilePath] string thisFile = "") => Path.GetDirectoryName(thisFile)!;
}
