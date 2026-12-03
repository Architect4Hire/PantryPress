using ImageMagick;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Media;

// PP6.4: the pure rules for reading a photo - how large it may be, what its copy is kept as - and reading a kept copy's size
// from its header.
public sealed class PhotoNormalizingTests
{
    // Fifty million pixels and twenty thousand a side (owner-approved), both inclusive; a 48-megapixel phone photo fits.
    [Theory]
    [InlineData(8064, 6048, true)]
    [InlineData(10_000, 5_000, true)]
    [InlineData(10_000, 5_001, false)]
    [InlineData(20_000, 2_500, true)]
    [InlineData(20_001, 10, false)]
    [InlineData(10, 20_001, false)]
    [InlineData(1, 1, true)]
    [InlineData(0, 10, false)]
    [InlineData(10, 0, false)]
    [InlineData(-5, 10, false)]
    [InlineData(4_000_000_000, 4_000_000_000, false)]
    public void A_photo_fits_within_the_pixels_and_the_side(long width, long height, bool fits) =>
        Assert.Equal(fits, PhotoNormalizing.Fits(width, height));

    [Fact]
    public void The_limits_are_the_approved_ones()
    {
        Assert.Equal(50_000_000, MediaLimits.MaxPhotoPixels);
        Assert.Equal(20_000, MediaLimits.MaxPhotoSide);
    }

    [Fact]
    public void Only_transparency_keeps_a_png()
    {
        Assert.Equal(NormalizedFormat.Png, PhotoNormalizing.FormatFor(transparent: true));
        Assert.Equal(NormalizedFormat.Jpeg, PhotoNormalizing.FormatFor(transparent: false));
    }

    // Every reading but a read photo refuses, each for its own reason; no original is a refusal too.
    [Fact]
    public void Each_reading_maps_to_its_refusal()
    {
        Assert.Null(PhotoNormalizing.Refusal(PhotoReadStep.Normalized));
        Assert.Equal(MediaNormalizeRefusal.OriginalMissing, PhotoNormalizing.Refusal(null));
        Assert.Equal(MediaNormalizeRefusal.Unreadable, PhotoNormalizing.Refusal(PhotoReadStep.Unreadable));
        Assert.Equal(MediaNormalizeRefusal.TooLarge, PhotoNormalizing.Refusal(PhotoReadStep.TooLarge));
    }

    // The two shapes a copy is written in, read from the reader's own output.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_kept_copys_size_is_read_from_its_header(bool transparent)
    {
        using var reader = new Domain.Modules.Media.Gateways.MagickPhotoNormalizer();
        var read = await reader.NormalizeAsync(
            new MemoryStream(TestPhotos.Png(37, 23, transparentBottom: transparent)),
            MediaType.Png,
            CancellationToken.None);

        Assert.Equal(new PhotoSize(37, 23), NormalizedHeader.Read(read.Content!));
        Assert.Equal(new PhotoSize(37, 23), NormalizedHeader.Read(read.Content![..Math.Min(read.Content!.Length, NormalizedHeader.ReadLength)]));
    }

    // A progressive JPEG's frame header (SOF2) reads as well, past whatever segments come before it.
    [Fact]
    public void A_progressive_jpegs_size_is_read_past_its_other_segments()
    {
        var jpeg = TestPhotos.Convert(TestPhotos.Png(31, 17), MagickFormat.Jpeg, image =>
        {
            image.Settings.Interlace = Interlace.Jpeg;
            image.SetProfile(TestPhotos.LocationExif());
        });
        Assert.Contains((byte)0xC2, TestPhotos.JpegMarkers(jpeg));

        Assert.Equal(new PhotoSize(31, 17), NormalizedHeader.Read(jpeg));
    }

    // Anything that is not the start of a copy - nothing, another type, a header cut short, a frame never reached, a size of
    // nothing or more than may be read - is no size, so the copy is made again.
    [Fact]
    public void What_is_not_a_copys_start_has_no_size()
    {
        var jpeg = TestPhotos.Convert(TestPhotos.Png(31, 17), MagickFormat.Jpeg);
        var png = TestPhotos.Png(31, 17);
        var huge = TestPhotos.PngOf([("IHDR", [0, 0, 0x4E, 0x21, 0, 0, 0, 0x10, 8, 2, 0, 0, 0])]);
        var empty = TestPhotos.PngOf([("IHDR", [0, 0, 0, 0, 0, 0, 0, 0x10, 8, 2, 0, 0, 0])]);
        var headerFirst = TestPhotos.PngOf([("tEXt", [1, 2, 3]), ("IHDR", png[16..29])]);

        Assert.All(
            new byte[][]
            {
                [],
                [0xFF],
                MediaUploadFacadeTests.Photo(MediaType.WebP, 200),
                MediaUploadFacadeTests.Photo(MediaType.Heic, 200),
                jpeg[..6],
                png[..20],
                [0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x08, 1, 2, 3, 4, 5, 6],
                [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x00],
                huge,
                empty,
                headerFirst,
            },
            bytes => Assert.Null(NormalizedHeader.Read(bytes)));
    }
}
