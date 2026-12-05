using System.Text;
using ImageMagick;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Media;

// PP6.4 (MED-001, MED-002; add-media-feature): the photo reader through ImageMagick, on real photos made in the test. A photo is
// turned upright once, brought into sRGB, and stripped of every piece of metadata - its location above all - and kept as a
// JPEG, or a PNG when some of it is see-through; anything that is not a readable photo of its type, or claims more pixels than
// may be read, says so rather than throwing; and ImageMagick's other readers are locked away for the whole process.
public sealed class MagickPhotoNormalizerTests
{
    private readonly MagickPhotoNormalizer _reader = new();

    // EXIF orientation 6 is "turn a quarter clockwise to see it": the stored 64 x 48 is seen 48 x 64, and the blue block stored
    // top-left is seen top-right. 3 is a half turn (bottom-right), 8 a quarter anticlockwise (bottom-left), 1 as it is.
    [Theory]
    [InlineData(Orientation.TopLeft, 64, 48, 8, 8)]
    [InlineData(Orientation.RightTop, 48, 64, 40, 8)]
    [InlineData(Orientation.BottomRight, 64, 48, 56, 40)]
    [InlineData(Orientation.LeftBottom, 48, 64, 8, 56)]
    public async Task A_photo_is_turned_upright_once(Orientation stored, int width, int height, int blueX, int blueY)
    {
        var read = await NormalizeAsync(TestPhotos.JpegWithOrientation(stored), MediaType.Jpeg);

        Assert.Equal(new PhotoSize(width, height), read.Size);
        Assert.True(TestPhotos.Near(TestPhotos.Blue, TestPhotos.PixelAt(read.Content!, blueX, blueY)));
        Assert.True(TestPhotos.Near(TestPhotos.Orange, TestPhotos.PixelAt(read.Content!, width - 1 - blueX, height - 1 - blueY)));
    }

    // The location, the camera, any XMP or IPTC, and any comment: none of it is in the copy - no APP1 (EXIF, XMP), APP2 (ICC),
    // APP13 (IPTC), or COM segment - only JFIF's own APP0, the tables, the frame, and the scan.
    [Fact]
    public async Task Every_piece_of_metadata_is_stripped()
    {
        var photo = TestPhotos.Convert(TestPhotos.Png(64, 48), MagickFormat.Jpeg, image =>
        {
            image.SetProfile(TestPhotos.LocationExif());
            image.SetProfile(TestPhotos.LocationXmp());
            var iptc = new IptcProfile();
            iptc.SetValue(IptcTag.City, "Chicago");
            image.SetProfile(iptc);
            image.SetProfile(ColorProfiles.SRGB);
            image.Comment = "Shot at 41.88, -87.63";
        });
        Assert.Contains((byte)0xE1, TestPhotos.JpegMarkers(photo));
        Assert.Contains((byte)0xED, TestPhotos.JpegMarkers(photo));
        Assert.Contains((byte)0xFE, TestPhotos.JpegMarkers(photo));

        var read = await NormalizeAsync(photo, MediaType.Jpeg);

        Assert.Equal(NormalizedFormat.Jpeg, read.Format);
        var markers = TestPhotos.JpegMarkers(read.Content!);
        Assert.All(markers, m => Assert.True(m is 0xE0 or 0xDB or 0xC4 or 0xC0 or 0xC2 or 0xDA or 0xDD, $"Segment 0x{m:X2} kept."));
        Assert.DoesNotContain("Chicago", Encoding.Latin1.GetString(read.Content!), StringComparison.Ordinal);
        Assert.DoesNotContain("ProbeCam", Encoding.Latin1.GetString(read.Content!), StringComparison.Ordinal);
        using var back = new MagickImage(read.Content!);
        Assert.Empty(back.ProfileNames);
    }

    // A photo's own colour profile is applied, then dropped: the same pixel values read as Adobe RGB and as sRGB come out
    // differently, and neither copy carries a profile.
    [Fact]
    public async Task A_colour_profile_is_applied_then_dropped()
    {
        var png = TestPhotos.Png(32, 32, alpha: false, sixteenBits: false, (_, _) => (40, 200, 60, 255));
        var adobe = await NormalizeAsync(TestPhotos.Convert(png, MagickFormat.Jpeg, i => i.SetProfile(ColorProfiles.AdobeRGB1998)), MediaType.Jpeg);
        var plain = await NormalizeAsync(TestPhotos.Convert(png, MagickFormat.Jpeg), MediaType.Jpeg);

        var a = TestPhotos.PixelAt(adobe.Content!, 16, 16);
        var p = TestPhotos.PixelAt(plain.Content!, 16, 16);
        Assert.True(TestPhotos.Near((40, 200, 60), p, 6));
        Assert.False(TestPhotos.Near((p.R, p.G, p.B), a, 6), $"Adobe RGB read as sRGB: {a} against {p}.");
        Assert.DoesNotContain((byte)0xE2, TestPhotos.JpegMarkers(adobe.Content!));
    }

    // A print file's CMYK and a grey photo both become three-channel sRGB, orange staying orange.
    [Theory]
    [InlineData(ColorSpace.CMYK)]
    [InlineData(ColorSpace.Gray)]
    public async Task Cmyk_and_grey_become_srgb(ColorSpace stored)
    {
        var photo = TestPhotos.Convert(TestPhotos.Png(64, 48), MagickFormat.Jpeg, image => image.ColorSpace = stored);

        var read = await NormalizeAsync(photo, MediaType.Jpeg);

        Assert.Equal(3, TestPhotos.JpegComponents(read.Content!));
        var corner = TestPhotos.PixelAt(read.Content!, 60, 44);
        if (stored == ColorSpace.CMYK)
        {
            Assert.True(corner.R > corner.G && corner.G > corner.B, $"Orange came out {corner}.");
        }
        else
        {
            Assert.True(Math.Abs(corner.R - corner.G) < 8 && Math.Abs(corner.G - corner.B) < 8, $"Grey came out {corner}.");
        }
    }

    // From review: a profile that does not fit the pixels - an RGB profile on a grey photo - is set aside, as every browser
    // sets it aside, rather than refusing a photo readers would see.
    [Fact]
    public async Task A_profile_that_does_not_fit_the_pixels_is_set_aside()
    {
        var grey = TestPhotos.Convert(TestPhotos.Png(64, 48), MagickFormat.Jpeg, image => image.ColorSpace = ColorSpace.Gray);
        var tagged = TestPhotos.WithIccProfile(grey, ColorProfiles.AdobeRGB1998.ToByteArray());
        Assert.Contains((byte)0xE2, TestPhotos.JpegMarkers(tagged));

        var read = await NormalizeAsync(tagged, MediaType.Jpeg);

        Assert.Equal((PhotoReadStep.Normalized, new PhotoSize(64, 48)), (read.Step, read.Size));
        Assert.DoesNotContain((byte)0xE2, TestPhotos.JpegMarkers(read.Content!));
    }

    // A reading cancelled before it starts - the Worker stopping while it waits for the reader - is cancelled, not refused.
    [Fact]
    public async Task A_cancelled_reading_is_cancelled_not_refused()
    {
        var photo = TestPhotos.Convert(TestPhotos.Png(20, 15), MagickFormat.Jpeg);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _reader.NormalizeAsync(new MemoryStream(photo), MediaType.Jpeg, new CancellationToken(canceled: true)));
    }

    // Transparency is kept (owner-approved): a photo with any see-through pixel is kept as a PNG with no ancillary chunk, its
    // see-through half still see-through; one whose alpha is all opaque - or a 16-bit one - is a JPEG.
    [Fact]
    public async Task A_photo_with_transparency_is_kept_as_a_png_that_keeps_it()
    {
        var png = TestPhotos.PngOf([
            .. Chunks(TestPhotos.Png(40, 40, transparentBottom: true)).Where(c => c.Type != "IEND"),
            ("tEXt", [.. "GPS"u8, 0x00, .. "41.88,-87.63"u8]),
            ("IEND", []),
        ]);

        var read = await NormalizeAsync(png, MediaType.Png);

        Assert.Equal(NormalizedFormat.Png, read.Format);
        var chunks = TestPhotos.PngChunks(read.Content!);
        Assert.True(chunks.All(c => c is "IHDR" or "PLTE" or "tRNS" or "IDAT" or "IEND"), string.Join(",", chunks));
        Assert.Equal(0, TestPhotos.PixelAt(read.Content!, 30, 35).A);
        Assert.Equal(255, TestPhotos.PixelAt(read.Content!, 30, 5).A);
        Assert.True(TestPhotos.Near(TestPhotos.Blue, TestPhotos.PixelAt(read.Content!, 5, 5)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_opaque_png_is_kept_as_a_jpeg(bool sixteenBits)
    {
        var read = await NormalizeAsync(TestPhotos.Png(40, 30, sixteenBits: sixteenBits, alpha: true), MediaType.Png);

        Assert.Equal((NormalizedFormat.Jpeg, new PhotoSize(40, 30)), (read.Format, read.Size));
        Assert.Equal(3, TestPhotos.JpegComponents(read.Content!));
    }

    // A WebP is read too, and an animated one by its first frame alone.
    [Fact]
    public async Task An_animated_webp_is_read_by_its_first_frame()
    {
        var read = await NormalizeAsync(TestPhotos.AnimatedWebP(), MediaType.WebP);

        Assert.Equal((NormalizedFormat.Jpeg, new PhotoSize(32, 24)), (read.Format, read.Size));
        Assert.True(TestPhotos.Near(TestPhotos.Orange, TestPhotos.PixelAt(read.Content!, 30, 20)));
    }

    // A phone's HEIC: turned by its container and - as a phone writes it - by its EXIF orientation too, read upright once, its
    // Adobe RGB applied, and none of its location, camera, or profile kept.
    [Fact]
    public async Task A_heic_photo_is_read_upright_once_into_a_stripped_jpeg()
    {
        var read = await NormalizeAsync(TestPhotos.SidewaysHeic(), MediaType.Heic);

        Assert.Equal((NormalizedFormat.Jpeg, new PhotoSize(3024, 4032)), (read.Format, read.Size));
        // The file's own orange and blue (pure, in Adobe RGB), as sRGB.
        var blue = TestPhotos.PixelAt(read.Content!, 2900, 100);
        var orange = TestPhotos.PixelAt(read.Content!, 100, 3900);
        Assert.True(blue is { R: < 60, G: < 60, B: > 200 }, $"Top-right is {blue}.");
        Assert.True(orange is { R: > 200, G: > 100 and < 200, B: < 60 }, $"Bottom-left is {orange}.");
        Assert.All(TestPhotos.JpegMarkers(read.Content!), m => Assert.NotEqual((byte)0xE1, m));
        Assert.All(TestPhotos.JpegMarkers(read.Content!), m => Assert.NotEqual((byte)0xE2, m));
        Assert.DoesNotContain("ProbeCam", Encoding.Latin1.GetString(read.Content!), StringComparison.Ordinal);
    }

    // add-media-feature's polyglot: a real PNG with a script and a zip after its end. The copy is written anew from the pixels,
    // so nothing after the photo rides along.
    [Fact]
    public async Task Nothing_after_a_photo_rides_into_its_copy()
    {
        byte[] polyglot = [.. TestPhotos.Png(40, 30), .. "<script>alert(1)</script>PK"u8, 0x03, 0x04, .. "payload"u8];

        var read = await NormalizeAsync(polyglot, MediaType.Png);

        Assert.Equal(PhotoReadStep.Normalized, read.Step);
        var text = Encoding.Latin1.GetString(read.Content!);
        Assert.DoesNotContain("script", text, StringComparison.Ordinal);
        Assert.DoesNotContain("payload", text, StringComparison.Ordinal);
    }

    // Not a readable photo of its type: random bytes under a JPEG's first bytes, a photo cut off after its header, an SVG or
    // ImageMagick's own drawing language under a type it is not, and a HEIC's start alone.
    [Theory]
    [InlineData("random")]
    [InlineData("cut-short")]
    [InlineData("svg")]
    [InlineData("mvg")]
    [InlineData("heic-start")]
    public async Task What_is_not_a_readable_photo_of_its_type_is_unreadable(string kind)
    {
        var jpeg = TestPhotos.Convert(TestPhotos.Png(64, 48), MagickFormat.Jpeg);
        var (bytes, type) = kind switch
        {
            "random" => (MediaUploadFacadeTests.Photo(MediaType.Jpeg, 5_000), MediaType.Jpeg),
            "cut-short" => (jpeg[..(jpeg.Length / 3)], MediaType.Jpeg),
            "svg" => (Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"9\" height=\"9\"/>"), MediaType.Jpeg),
            "mvg" => (Encoding.ASCII.GetBytes("push graphic-context\nimage over 0,0 0,0 'text:/etc/passwd'\npop graphic-context\n"), MediaType.Png),
            _ => (MediaUploadFacadeTests.Photo(MediaType.Heic, 2_000), MediaType.Heic),
        };

        Assert.Equal(PhotoReadStep.Unreadable, (await NormalizeAsync(bytes, type)).Step);
    }

    // add-media-feature's decompression bomb: a few kilobytes claiming more pixels than may be read, or a side longer than
    // may be - refused from the header, never decoded.
    [Theory]
    [InlineData(10_000, 5_001)]
    [InlineData(20_001, 10)]
    public async Task A_photo_claiming_too_many_pixels_is_refused_from_its_header(int width, int height)
    {
        var bomb = TestPhotos.Png(width, height, alpha: false, sixteenBits: false, (_, _) => (0, 0, 0, 255));
        Assert.True(bomb.Length < 1_000_000);

        var started = System.Diagnostics.Stopwatch.StartNew();
        var read = await NormalizeAsync(bomb, MediaType.Png);

        Assert.Equal(PhotoReadStep.TooLarge, read.Step);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), $"Took {started.Elapsed}: it was decoded.");
    }

    // ...and exactly the limit is read: fifty million pixels.
    [Fact]
    public async Task A_photo_of_exactly_the_most_pixels_is_read()
    {
        var read = await NormalizeAsync(
            TestPhotos.Png(10_000, 5_000, alpha: false, sixteenBits: false, (x, _) => ((byte)x, 120, 30, 255)),
            MediaType.Png);

        Assert.Equal((PhotoReadStep.Normalized, new PhotoSize(10_000, 5_000)), (read.Step, read.Size));
    }

    // Larger than any upload may be is not the photo's original.
    [Fact]
    public async Task Content_larger_than_any_upload_is_unreadable()
    {
        var huge = new byte[MediaLimits.MaxUploadBytes + 1];
        TestPhotos.Convert(TestPhotos.Png(8, 8), MagickFormat.Jpeg).CopyTo(huge, 0);

        Assert.Equal(PhotoReadStep.Unreadable, (await NormalizeAsync(huge, MediaType.Jpeg)).Step);
    }

    // The policy holds for the whole process: every reader but the photo types is refused, even asked for by name or sniffed
    // from the bytes, and no file path inside an image is followed.
    [Theory]
    [InlineData(MagickFormat.Svg)]
    [InlineData(MagickFormat.Mvg)]
    [InlineData(MagickFormat.Text)]
    [InlineData(MagickFormat.Ps)]
    [InlineData(MagickFormat.Gif)]
    public void Imagemagicks_other_readers_are_locked_away(MagickFormat format)
    {
        MagickPhotoNormalizer.EnsureConfigured();
        Assert.Throws<MagickPolicyErrorException>(() =>
            new MagickImage(Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>"), new MagickReadSettings { Format = format }));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>")));
        Assert.Throws<MagickPolicyErrorException>(() => new MagickImage("@" + Path.Combine(Path.GetTempPath(), "pantrypress-no-such-list.txt")));

        // PP6.5 widened the writers to the three readers are sent, on purpose, and no further: a HEIC is still never written
        // (this build has no encoder for it either), and nor is anything else.
        using var photo = new MagickImage(TestPhotos.Png(8, 8), new MagickReadSettings { Format = MagickFormat.Png });
        Assert.Throws<MagickPolicyErrorException>(() => photo.ToByteArray(MagickFormat.Gif));
        Assert.Throws<MagickPolicyErrorException>(() => photo.ToByteArray(MagickFormat.Tiff));
        Assert.ThrowsAny<MagickException>(() => photo.ToByteArray(MagickFormat.Heic));
        foreach (var allowed in new[] { MagickFormat.Jpeg, MagickFormat.Png, MagickFormat.WebP, MagickFormat.Avif })
        {
            Assert.NotEmpty(photo.ToByteArray(allowed));
        }
    }

    // Reading photos, many at once, one at a time underneath: each comes out its own.
    [Fact]
    public async Task Photos_read_at_once_each_come_out_their_own()
    {
        var sizes = Enumerable.Range(1, 6).Select(i => (Width: 20 + i, Height: 10 + i)).ToList();

        var reads = await Task.WhenAll(sizes.Select(s => NormalizeAsync(TestPhotos.Png(s.Width, s.Height), MediaType.Png)));

        Assert.Equal(sizes.Select(s => new PhotoSize(s.Width, s.Height)), reads.Select(r => r.Size!.Value));
    }

    private async Task<PhotoNormalization> NormalizeAsync(byte[] photo, MediaType type) =>
        await _reader.NormalizeAsync(new MemoryStream(photo), type, CancellationToken.None);

    private static IEnumerable<(string Type, byte[] Data)> Chunks(byte[] png)
    {
        var at = 8;
        while (at + 8 <= png.Length)
        {
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            yield return (Encoding.ASCII.GetString(png, at + 4, 4), png[(at + 8)..(at + 8 + length)]);
            at += 12 + length;
        }
    }
}
