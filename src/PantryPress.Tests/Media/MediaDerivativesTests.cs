using System.Security.Cryptography;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Media;

// PP6.5 (MED-002, RND-006): the specification of what readers are sent, which is pure. The same photo, size, and focal point
// always plan the same files under the same names; nothing is ever made larger than it was taken; a photo's folder is keyed
// by its site, settled by its bytes, and never the original's own hash; and the pin is the largest 2:3 region holding the
// focal point. The job that makes the files is MediaDerivativesWorkerTests'.
public sealed class MediaDerivativesTests
{
    private static readonly SiteId SiteA = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly SiteId SiteB = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly MediaAssetId PhotoOne = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly MediaAssetId PhotoTwo = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));

    // A photo larger than every rung: every rung, then the cap, in all three formats, plus one pin.
    [Fact]
    public void A_large_photo_is_sent_at_every_width_in_every_format_and_once_as_a_pin()
    {
        var plan = MediaDerivatives.Plan(4000, 3000, MediaLimits.CenterFocal, MediaLimits.CenterFocal);

        Assert.Equal(
            [
                "pin-500-500.jpg",
                "w320.jpg", "w640.jpg", "w960.jpg", "w1280.jpg", "w1920.jpg",
                "w320.webp", "w640.webp", "w960.webp", "w1280.webp", "w1920.webp",
                "w320.avif", "w640.avif", "w960.avif", "w1280.avif", "w1920.avif",
            ],
            plan.Select(v => v.Name));

        // Each width keeps the photo's shape, and no width is beyond the cap.
        foreach (var variant in plan.Where(v => v.Crop is null))
        {
            Assert.Equal(variant.Width * 3 / 4, variant.Height);
            Assert.True(variant.Width <= MediaDerivatives.MaxWidth);
        }
    }

    // PP6.9a: the library's preview is a JPEG the plan already makes - the first rung of at least 640, or the photo's own width
    // when it is narrower - and the same file wherever the focal point is.
    [Theory]
    [InlineData(4000, "w640.jpg")]
    [InlineData(700, "w640.jpg")]
    [InlineData(650, "w650.jpg")]
    [InlineData(640, "w640.jpg")]
    [InlineData(500, "w500.jpg")]
    [InlineData(300, "w300.jpg")]
    [InlineData(1, "w1.jpg")]
    public void The_preview_is_a_file_the_plan_already_makes(int width, string expected)
    {
        Assert.Equal(expected, MediaDerivatives.PreviewName(width));
        foreach (var (focalX, focalY) in new (short, short)[] { (0, 0), (500, 500), (1000, 1000) })
        {
            Assert.Contains(expected, MediaDerivatives.Plan(width, width * 2, focalX, focalY).Select(v => v.Name));
        }
    }

    // Nothing is ever stretched: a photo narrower than the cap tops out at its own width, and one narrower than every rung
    // is sent at that one size alone.
    [Theory]
    [InlineData(4000, new[] { 320, 640, 960, 1280, 1920 })]
    [InlineData(1920, new[] { 320, 640, 960, 1280, 1920 })]
    [InlineData(1500, new[] { 320, 640, 960, 1280, 1500 })]
    [InlineData(1000, new[] { 320, 640, 1000 })]
    [InlineData(700, new[] { 320, 640, 700 })]
    [InlineData(640, new[] { 320, 640 })]
    [InlineData(300, new[] { 300 })]
    [InlineData(1, new[] { 1 })]
    public void A_photo_is_never_sent_larger_than_it_was_taken(int width, int[] expected)
    {
        var widths = MediaDerivatives.Plan(width, width, MediaLimits.CenterFocal, MediaLimits.CenterFocal)
            .Where(v => v.Crop is null && v.Format == DerivativeFormat.Jpeg)
            .Select(v => v.Width);

        Assert.Equal(expected, widths);
    }

    // A rung within a twentieth of the photo's own width is left out, so a photo just above a rung is not kept twice at all
    // but the same size.
    [Theory]
    [InlineData(330, new[] { 330 })]
    [InlineData(660, new[] { 320, 660 })]
    [InlineData(1300, new[] { 320, 640, 960, 1300 })]
    public void A_width_all_but_the_same_as_the_photos_own_is_not_kept_twice(int width, int[] expected) =>
        Assert.Equal(
            expected,
            MediaDerivatives.Plan(width, 400, MediaLimits.CenterFocal, MediaLimits.CenterFocal)
                .Where(v => v.Crop is null && v.Format == DerivativeFormat.Avif)
                .Select(v => v.Width));

    // Heights are rounded to the nearest pixel and never nothing, however long and thin the photo.
    [Theory]
    [InlineData(1000, 667, 320, 213)]
    [InlineData(1000, 1, 320, 1)]
    [InlineData(3000, 2000, 640, 427)]
    public void A_width_keeps_the_photos_shape(int width, int height, int to, int expected) =>
        Assert.Equal(
            expected,
            MediaDerivatives.Plan(width, height, MediaLimits.CenterFocal, MediaLimits.CenterFocal)
                .Single(v => v.Crop is null && v.Format == DerivativeFormat.Jpeg && v.Width == to)
                .Height);

    // The pin: the largest two-by-three region there is, at most 1000 by 1500 and never stretched past the region's own size.
    [Theory]
    // Wider than 2:3: the whole height, two thirds of it across.
    [InlineData(4000, 3000, 2000, 3000, 1000, 1500)]
    // Taller than 2:3: the whole width, half again down.
    [InlineData(1200, 3000, 1200, 1800, 1000, 1500)]
    // Exactly 2:3: the whole photo.
    [InlineData(1000, 1500, 1000, 1500, 1000, 1500)]
    // Too small to fill the pin: the region at its own size, never stretched.
    [InlineData(600, 900, 600, 900, 600, 900)]
    [InlineData(900, 600, 400, 600, 400, 600)]
    public void The_pin_is_the_largest_two_by_three_region_and_is_never_stretched(
        int width,
        int height,
        int cropWidth,
        int cropHeight,
        int pinWidth,
        int pinHeight)
    {
        var pin = Pin(width, height, MediaLimits.CenterFocal, MediaLimits.CenterFocal);

        Assert.Equal((cropWidth, cropHeight), (pin.Crop!.Value.Width, pin.Crop!.Value.Height));
        Assert.Equal((pinWidth, pinHeight), (pin.Width, pin.Height));
        Assert.Equal(DerivativeFormat.Jpeg, pin.Format);
    }

    // The pin is cropped around the focal point, and pushed back inside the photo: a subject at the very edge keeps the edge
    // in view rather than being cropped half out of it.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(250, 417)]
    [InlineData(500, 1167)]
    [InlineData(750, 1917)]
    [InlineData(1000, 2334)]
    public void The_pin_is_cropped_around_the_focal_point_and_stays_inside_the_photo(short focalX, int left)
    {
        // A long, low photo, so the 2:3 region is narrow and there is plenty of room for the focal point to move it.
        var crop = Pin(3000, 1000, focalX, MediaLimits.CenterFocal).Crop!.Value;

        Assert.Equal((666, 1000), (crop.Width, crop.Height));
        Assert.Equal(left, crop.Left);
        Assert.InRange(crop.Left, 0, 3000 - crop.Width);
    }

    // The focal point is in the pin's name, because it moves: the old crop is never mistaken for the new one.
    [Fact]
    public void A_moved_focal_point_is_a_different_pin()
    {
        // A tall photo, so the 2:3 region is the whole width and moving the focal point down moves the crop.
        var before = Pin(1000, 3000, 500, 500);
        var after = Pin(1000, 3000, 500, 300);

        Assert.Equal("pin-500-500.jpg", before.Name);
        Assert.Equal("pin-500-300.jpg", after.Name);
        Assert.NotEqual(before.Crop!.Value.Top, after.Crop!.Value.Top);
    }

    // Only the pin is cropped: a width is the whole photo, so two rows holding the same file share every one of them.
    [Fact]
    public void Only_the_pin_is_cropped() =>
        Assert.Equal(
            ["pin-500-500.jpg"],
            MediaDerivatives.Plan(2000, 1500, MediaLimits.CenterFocal, MediaLimits.CenterFocal)
                .Where(v => v.Crop is not null)
                .Select(v => v.Name));

    // The plan is the plan however often it is asked for: nothing of the clock, the culture, or the machine in it.
    [Fact]
    public void The_plan_is_the_same_every_time() =>
        Assert.Equal(
            MediaDerivatives.Plan(3024, 4032, 250, 750),
            MediaDerivatives.Plan(3024, 4032, 250, 750));

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-1, 100)]
    public void A_photo_of_no_size_is_a_mistake(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaDerivatives.Plan(width, height, 500, 500));

    [Theory]
    [InlineData((short)1001, (short)500)]
    [InlineData((short)500, (short)1001)]
    [InlineData((short)-1, (short)500)]
    public void A_focal_point_outside_the_photo_is_a_mistake(short focalX, short focalY) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaDerivatives.Plan(100, 100, focalX, focalY));

    // A folder is thirty-two lower-case base-32 characters: nothing a URL has to escape, and nothing whose case can be lost.
    [Fact]
    public void A_folder_is_lower_case_base_32()
    {
        var folder = MediaDerivatives.Folder(SiteA, PhotoOne, Hash(1));

        Assert.Equal(32, folder.Length);
        Assert.All(folder, c => Assert.Contains(c, "abcdefghijklmnopqrstuvwxyz234567"));
    }

    // One photo's folder is the same every time it is asked for, so a file is found again and never written twice.
    [Fact]
    public void One_photo_has_one_folder() =>
        Assert.Equal(MediaDerivatives.Folder(SiteA, PhotoOne, Hash(7)), MediaDerivatives.Folder(SiteA, PhotoOne, Hash(7)));

    // ...and other bytes are another folder, so a file is never replaced under a name readers have been given.
    [Fact]
    public void Other_bytes_are_another_folder() =>
        Assert.NotEqual(MediaDerivatives.Folder(SiteA, PhotoOne, Hash(7)), MediaDerivatives.Folder(SiteA, PhotoOne, Hash(8)));

    // Two photos of ONE site holding the very same file have folders of their own. This is what keeps one row's refusal -
    // for a reason that has nothing to do with the bytes, such as a scan that never answered - from removing the other
    // row's files while that row goes on being usable, with nothing to make them again.
    [Fact]
    public void Two_photos_of_one_site_holding_the_same_file_have_their_own_folders() =>
        Assert.NotEqual(MediaDerivatives.Folder(SiteA, PhotoOne, Hash(7)), MediaDerivatives.Folder(SiteA, PhotoTwo, Hash(7)));

    // The same file on two sites is kept under two unrelated names: a public address says nothing about who else holds it.
    [Fact]
    public void The_same_file_on_two_sites_is_two_folders() =>
        Assert.NotEqual(MediaDerivatives.Folder(SiteA, PhotoOne, Hash(7)), MediaDerivatives.Folder(SiteB, PhotoOne, Hash(7)));

    // The one part of a folder an outsider never holds is the photo's own id. The site's id leads every name, the
    // specification's version is a constant, and the original's SHA-256 is what anyone holding the file works out for
    // themselves - so it is the id that stops someone with a photo in hand asking the store whether a blog holds it,
    // including one the blog has never published. Nothing of any part is readable in the answer either.
    [Fact]
    public void A_folder_cannot_be_worked_out_from_what_is_public()
    {
        var hash = Hash(7);

        // Everything public held the same, only the id different: a different folder, so the public parts do not settle it.
        Assert.NotEqual(MediaDerivatives.Folder(SiteA, PhotoOne, hash), MediaDerivatives.Folder(SiteA, PhotoTwo, hash));

        var folder = MediaDerivatives.Folder(SiteA, PhotoOne, hash);
        Assert.DoesNotContain(Convert.ToHexStringLower(hash), folder, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(hash).TrimEnd('='), folder, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SiteA.Value.ToString("N"), folder, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PhotoOne.Value.ToString("N"), folder, StringComparison.OrdinalIgnoreCase);
    }

    // A photo's hash is a SHA-256; anything else here would be a bug, not a request.
    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void A_folder_needs_the_whole_hash(int length) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaDerivatives.Folder(SiteA, PhotoOne, new byte[length]));

    // Every file's name leads with its site, so no row can ever name another site's file (tenancy.md rule 8), and a folder's
    // prefix ends in a slash, so no other folder's name begins with it.
    [Fact]
    public void A_file_is_named_from_its_site_and_its_folder()
    {
        var folder = MediaDerivatives.Folder(SiteA, PhotoOne, Hash(3));

        Assert.Equal($"{SiteA.Value:D}/{folder}/", MediaDerivatives.Prefix(SiteA, folder));
        Assert.Equal($"{SiteA.Value:D}/{folder}/w960.avif", MediaDerivatives.BlobName(SiteA, folder, "w960.avif"));
        Assert.StartsWith(MediaDerivatives.Prefix(SiteA, folder), MediaDerivatives.BlobName(SiteA, folder, "w960.avif"), StringComparison.Ordinal);
    }

    // What a file is, by its name alone: an extension and a type that are part of a public address and never change, and one
    // for every format, so no format can be added without being given both.
    [Fact]
    public void Each_format_has_its_own_extension_and_type()
    {
        Assert.Equal(
            [("jpg", "image/jpeg"), ("webp", "image/webp"), ("avif", "image/avif")],
            Enum.GetValues<DerivativeFormat>().Select(f => (MediaDerivatives.Extension(f), MediaDerivatives.ContentType(f))));
    }

    // A folder's name promises its bytes: a file is written once and served immutable for a year, so everything that decides
    // those bytes belongs to this version of the specification. If any of these moves without SpecVersion moving, readers
    // holding a cached file keep the old encoding for a year while new photos get the new one, and nothing sweeps the old.
    // Change one on purpose, bump the version, and edit this test - never the other way round.
    [Fact]
    public void Everything_that_decides_a_files_bytes_is_pinned_to_the_specifications_version()
    {
        Assert.Equal(1, MediaDerivatives.SpecVersion);
        Assert.Equal(
            (55, 6, 78, 80, 1920, 1000, 1500),
            (MediaDerivatives.AvifQuality,
                MediaDerivatives.AvifSpeed,
                MediaDerivatives.WebPQuality,
                MediaDerivatives.JpegQuality,
                MediaDerivatives.MaxWidth,
                MediaDerivatives.PinWidth,
                MediaDerivatives.PinHeight));
        Assert.Equal([320, 640, 960, 1280, 1920], MediaDerivatives.Widths.ToArray());

        // The resize filter and the JPEG's chroma are the image library's to apply, so they are named where it is; a test
        // there could not see them. They are listed here so this is the one place a reader looks.
        var gateway = File.ReadAllText(Path.Combine(
            DomainSource.Project.FullName,
            "Modules",
            "Media",
            "Gateways",
            "MagickPhotoNormalizer.cs"));
        Assert.Contains("image.FilterType = FilterType.Lanczos;", gateway, StringComparison.Ordinal);
        Assert.Contains("SamplingFactor = JpegSamplingFactor.Ratio420", gateway, StringComparison.Ordinal);
    }

    private static DerivativeVariant Pin(int width, int height, short focalX, short focalY) =>
        MediaDerivatives.Plan(width, height, focalX, focalY).Single(v => v.Crop is not null);

    private static byte[] Hash(byte seed) => SHA256.HashData([seed]);
}
