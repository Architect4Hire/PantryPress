using System.Buffers.Binary;
using System.Text;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Media;

// PP6.2 (MED-001, add-media-feature): what a file is, from its own first bytes alone. Each accepted type by its real
// signature, and a corpus of what must never pass as a photo: other image formats, documents, archives, pages, programs, a
// file renamed or cut short. The name and the request's content type are not inputs at all, so a PNG named .jpg is a PNG.
public sealed class MediaSnifferTests
{
    public static TheoryData<string, MediaType> Photos => new()
    {
        { "JFIF JPEG", MediaType.Jpeg },
        { "Exif JPEG", MediaType.Jpeg },
        { "PNG", MediaType.Png },
        { "lossy WebP", MediaType.WebP },
        { "lossless WebP", MediaType.WebP },
        { "extended WebP", MediaType.WebP },
        { "HEIC (heic)", MediaType.Heic },
        { "HEIC (heix)", MediaType.Heic },
        { "HEIC sequence (hevc)", MediaType.Heic },
        { "HEIF with a HEIC brand (iPhone)", MediaType.Heic },
        { "HEIF sequence with a HEIC brand", MediaType.Heic },
    };

    public static TheoryData<string> NotPhotos => new()
    {
        "empty",
        "one byte",
        "JPEG cut after two bytes",
        "PNG signature without its header chunk",
        "PNG cut short",
        "RIFF that is a WAV",
        "WebP with an unknown first chunk",
        "AVIF",
        "HEIF that is AVIF underneath",
        "HEIF naming AVIF among its brands",
        "HEIF with no HEIC brand",
        "type box of size zero",
        "type box of size one",
        "type box with an odd size",
        "type box longer than what was read",
        "type box too small",
        "GIF",
        "BMP",
        "TIFF",
        "SVG",
        "HTML renamed .jpg",
        "HTML after a byte-order mark",
        "PDF",
        "ZIP",
        "Windows program",
        "ELF program",
        "shell script",
        "JPEG signature at offset one",
    };

    [Theory]
    [MemberData(nameof(Photos))]
    public void A_photo_is_known_by_its_own_first_bytes(string name, MediaType type) =>
        Assert.Equal(type, MediaSniffer.Sniff(Files[name]));

    [Theory]
    [MemberData(nameof(NotPhotos))]
    public void Anything_else_is_no_photo(string name) =>
        Assert.Null(MediaSniffer.Sniff(Files[name]));

    // The type is the bytes': a PNG called IMG_0042.jpg and sent as image/jpeg is a PNG, and a page called photo.jpg is
    // nothing. Neither the name nor the content type is even an input.
    [Fact]
    public void A_name_or_a_content_type_decides_nothing()
    {
        var parameters = typeof(MediaSniffer).GetMethod(nameof(MediaSniffer.Sniff))!.GetParameters();

        Assert.Single(parameters);
        Assert.Equal(MediaType.Png, MediaSniffer.Sniff(Files["PNG"]));
    }

    // A polyglot: a real photo's start with an archive or a page after it. It is a photo here, as its bytes say; that is
    // safe because nothing serves the original (PP6.5 makes what readers see anew). MediaUploadFacadeTests shows it staged
    // privately and Staged, so nothing can name it until it is scanned.
    [Theory]
    [InlineData("JFIF JPEG", "ZIP", MediaType.Jpeg)]
    [InlineData("JFIF JPEG", "HTML renamed .jpg", MediaType.Jpeg)]
    [InlineData("PNG", "ZIP", MediaType.Png)]
    [InlineData("lossy WebP", "HTML renamed .jpg", MediaType.WebP)]
    [InlineData("HEIF with a HEIC brand (iPhone)", "shell script", MediaType.Heic)]
    [InlineData("HEIC (heic)", "Windows program", MediaType.Heic)]
    public void A_photo_with_something_else_after_it_is_still_a_photo(string photo, string tail, MediaType type) =>
        Assert.Equal(type, MediaSniffer.Sniff([.. Files[photo], .. Files[tail]]));

    // The edges of each signature: the three bytes a JPEG starts with are enough, by design; a RIFF head one byte short of
    // its first chunk's name is not; and a type box exactly as long as the head is read, one past it is not.
    [Fact]
    public void Each_signature_is_read_to_its_edge()
    {
        Assert.Equal(MediaType.Jpeg, MediaSniffer.Sniff([0xFF, 0xD8, 0xFF]));
        Assert.Null(MediaSniffer.Sniff(Files["lossy WebP"].AsSpan(0, 15)));
        Assert.Equal(MediaType.WebP, MediaSniffer.Sniff(Files["lossy WebP"].AsSpan(0, 16)));
        Assert.Null(MediaSniffer.Sniff(Files["PNG"].AsSpan(0, 15)));

        // 16 bytes of box, then compatible brands to fill the head exactly: the last of them a HEIC brand.
        var brands = Enumerable.Repeat("miaf", ((MediaSniffer.HeadLength - 16) / 4) - 1).Append("heic").ToArray();
        var whole = FileType("mif1", brands);
        Assert.Equal(MediaSniffer.HeadLength, BinaryPrimitives.ReadInt32BigEndian(whole));
        Assert.Equal(MediaType.Heic, MediaSniffer.Sniff(whole.AsSpan(0, MediaSniffer.HeadLength)));

        var longer = FileType("mif1", [.. brands, "heic"]);
        Assert.Null(MediaSniffer.Sniff(longer.AsSpan(0, MediaSniffer.HeadLength)));
    }

    // The head is all that is read; a longer file is the same file to the sniffer.
    [Fact]
    public void Only_the_head_is_read()
    {
        var heic = Files["HEIF with a HEIC brand (iPhone)"];
        var padded = new byte[4096];
        heic.CopyTo(padded, 0);

        Assert.Equal(MediaType.Heic, MediaSniffer.Sniff(padded.AsSpan(0, MediaSniffer.HeadLength)));
        Assert.True(heic.Length <= MediaSniffer.HeadLength);
    }

    // Every case above is in the corpus, and every corpus entry is a case: nothing goes untested by a typo.
    [Fact]
    public void Every_file_in_the_corpus_is_tested()
    {
        var named = ((IEnumerable<object[]>)Photos).Select(row => (string)row[0]).Concat(((IEnumerable<object[]>)NotPhotos).Select(row => (string)row[0])).ToList();

        Assert.Equal(named.Count, named.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Files.Keys.Order(StringComparer.Ordinal), named.Order(StringComparer.Ordinal));
    }

    private static readonly Dictionary<string, byte[]> Files = new(StringComparer.Ordinal)
    {
        ["JFIF JPEG"] = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF\0"u8, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00],
        ["Exif JPEG"] = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x18, .. "Exif\0\0"u8, .. "MM"u8, 0x00, 0x2A],
        ["PNG"] = [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, .. "IHDR"u8, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01],
        ["lossy WebP"] = Riff("WEBP", "VP8 "),
        ["lossless WebP"] = Riff("WEBP", "VP8L"),
        ["extended WebP"] = Riff("WEBP", "VP8X"),
        ["HEIC (heic)"] = FileType("heic", "mif1", "heic"),
        ["HEIC (heix)"] = FileType("heix", "mif1", "heix"),
        ["HEIC sequence (hevc)"] = FileType("hevc", "msf1", "hevc"),
        ["HEIF with a HEIC brand (iPhone)"] = FileType("mif1", "mif1", "MiHE", "MiPr", "miaf", "MiHB", "heic"),
        ["HEIF sequence with a HEIC brand"] = FileType("msf1", "msf1", "heix"),

        ["empty"] = [],
        ["one byte"] = [0xFF],
        ["JPEG cut after two bytes"] = [0xFF, 0xD8],
        ["PNG signature without its header chunk"] = [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, .. "IDAT"u8],
        ["PNG cut short"] = [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, .. "IHD"u8],
        ["RIFF that is a WAV"] = Riff("WAVE", "fmt "),
        ["WebP with an unknown first chunk"] = Riff("WEBP", "VP9 "),
        ["AVIF"] = FileType("avif", "mif1", "miaf", "avif"),
        ["HEIF that is AVIF underneath"] = FileType("mif1", "mif1", "avif"),
        ["HEIF naming AVIF among its brands"] = FileType("mif1", "mif1", "heic", "avis"),
        ["HEIF with no HEIC brand"] = FileType("mif1", "mif1", "miaf"),
        ["type box of size zero"] = WithBoxSize(FileType("heic", "mif1", "heic"), 0),
        ["type box of size one"] = WithBoxSize(FileType("heic", "mif1", "heic"), 1),
        ["type box with an odd size"] = WithBoxSize(FileType("heic", "mif1", "heic"), 21),
        ["type box longer than what was read"] = WithBoxSize(FileType("heic", "mif1", "heic"), 4096),
        ["type box too small"] = WithBoxSize(FileType("heic", "mif1", "heic"), 12),
        ["GIF"] = [.. "GIF89a"u8, 0x01, 0x00, 0x01, 0x00, 0x80, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0x00],
        ["BMP"] = [.. "BM"u8, 0x3A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x36, 0x00, 0x00, 0x00, 0x28, 0x00],
        ["TIFF"] = [.. "II"u8, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x0E, 0x00, 0xFE, 0x00, 0x04, 0x00, 0x01, 0x00],
        ["SVG"] = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"),
        ["HTML renamed .jpg"] = Encoding.UTF8.GetBytes("<!doctype html><script>alert(document.cookie)</script>"),
        ["HTML after a byte-order mark"] = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<html><script>alert(1)</script>")],
        ["PDF"] = Encoding.ASCII.GetBytes("%PDF-1.7 1 0 obj << /Type /Catalog >>"),
        ["ZIP"] = [.. "PK"u8, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x21, 0x00, 0x00, 0x00],
        ["Windows program"] = [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00],
        ["ELF program"] = [0x7F, .. "ELF"u8, 0x02, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        ["shell script"] = Encoding.ASCII.GetBytes("#!/bin/sh\nrm -rf /\n"),
        ["JPEG signature at offset one"] = [0x00, 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF\0"u8],
    };

    private static byte[] Riff(string form, string chunk) =>
        [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. Encoding.ASCII.GetBytes(form), .. Encoding.ASCII.GetBytes(chunk), 0x10, 0x00, 0x00, 0x00];

    // An ISO base media file's type box, sized to fit: size, "ftyp", the main brand, a minor version of zero, then the
    // compatible brands; and the start of the box that follows, as a real file has.
    private static byte[] FileType(string major, params string[] compatible)
    {
        var size = 16 + (4 * compatible.Length);
        var box = new byte[size + 8];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)size);
        "ftyp"u8.CopyTo(box.AsSpan(4));
        Encoding.ASCII.GetBytes(major).CopyTo(box.AsSpan(8));
        for (var i = 0; i < compatible.Length; i++)
        {
            Encoding.ASCII.GetBytes(compatible[i]).CopyTo(box.AsSpan(16 + (4 * i)));
        }

        BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(size), 8);
        "meta"u8.CopyTo(box.AsSpan(size + 4));
        return box;
    }

    private static byte[] WithBoxSize(byte[] file, uint size)
    {
        var copy = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(copy, size);
        return copy;
    }
}
