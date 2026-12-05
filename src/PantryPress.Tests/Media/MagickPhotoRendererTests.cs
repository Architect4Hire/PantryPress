using System.Reflection;
using System.Text;
using ImageMagick;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Media;

// PP6.5 (MED-002, RND-006; add-media-feature): making the files readers are sent, through ImageMagick, from real normalized
// copies made in the test. Each file comes out at exactly the size planned and in the shape its name says; the pin is cropped
// around the focal point; transparency survives into WebP and AVIF and comes down onto white in the JPEG; nothing of the copy's
// metadata rides along; and a copy that is no copy, or claims more pixels than may be read, says so rather than throwing. The
// reader's own side is MagickPhotoNormalizerTests'; the job that keeps the files is MediaDerivativesWorkerTests'.
public sealed class MagickPhotoRendererTests
{
    private readonly MagickPhotoNormalizer _renderer = new();

    // The whole plan of a photo: every file planned comes back once, at exactly the size planned, in the shape its name says.
    [Fact]
    public async Task Every_file_a_photo_owes_is_made_at_the_size_planned()
    {
        var plan = MediaDerivatives.Plan(1600, 1200, MediaLimits.CenterFocal, MediaLimits.CenterFocal);

        var made = await RenderAsync(Jpeg(1600, 1200), plan);

        Assert.Equal(plan, made.Select(m => m.Variant));
        foreach (var file in made)
        {
            Assert.Equal((file.Variant.Width, file.Variant.Height), SizeOf(file.Content));
            Assert.Equal(file.Variant.Format, ShapeOf(file.Content));
            Assert.NotEmpty(file.Content);
        }
    }

    // A photo narrower than the rungs is never stretched: its one set of files is its own size.
    [Fact]
    public async Task A_small_photo_is_never_stretched()
    {
        var plan = MediaDerivatives.Plan(200, 150, MediaLimits.CenterFocal, MediaLimits.CenterFocal);

        var made = await RenderAsync(Jpeg(200, 150), plan);

        Assert.All(made.Where(m => m.Variant.Crop is null), m => Assert.Equal((200, 150), SizeOf(m.Content)));
    }

    // The pin is the 2:3 region around the focal point: with the focal point at the top it holds the blue block the photo's
    // top-left quarter is, and with it at the bottom it holds none of it.
    [Theory]
    [InlineData((short)0, true)]
    [InlineData((short)1000, false)]
    public async Task The_pin_is_cropped_around_the_focal_point(short focalY, bool blueInIt)
    {
        var pin = MediaDerivatives.Plan(400, 1200, MediaLimits.CenterFocal, focalY).Single(v => v.Crop is not null);

        var made = Assert.Single(await RenderAsync(Jpeg(400, 1200), [pin]));

        // A 2:3 region of a 400 by 1200 photo is 400 by 600, which is smaller than the pin, so it is kept at its own size.
        Assert.Equal((400, 600), SizeOf(made.Content));
        Assert.Equal(blueInIt, TestPhotos.Near(TestPhotos.Blue, TestPhotos.PixelAt(made.Content, 40, 40)));
        Assert.True(TestPhotos.Near(TestPhotos.Orange, TestPhotos.PixelAt(made.Content, 360, 560)));
    }

    // A pin larger than 1000 by 1500 is shrunk to it, and still holds what the focal point pointed at.
    [Fact]
    public async Task A_large_pin_is_shrunk_to_the_pins_size()
    {
        var pin = MediaDerivatives.Plan(3000, 2400, MediaLimits.CenterFocal, MediaLimits.CenterFocal).Single(v => v.Crop is not null);

        var made = Assert.Single(await RenderAsync(Jpeg(3000, 2400), [pin]));

        Assert.Equal((MediaDerivatives.PinWidth, MediaDerivatives.PinHeight), SizeOf(made.Content));
    }

    // Transparency survives into WebP and AVIF, which readers get; the JPEG cannot be see-through, so it comes down onto
    // white rather than onto whatever the encoder would have left.
    [Fact]
    public async Task Transparency_survives_but_the_jpeg_comes_down_onto_white()
    {
        // The bottom half see-through; the top-left quarter blue, the rest orange.
        var copy = TestPhotos.Png(400, 300, transparentBottom: true);

        var made = await RenderAsync(copy, MediaDerivatives.Plan(400, 300, MediaLimits.CenterFocal, MediaLimits.CenterFocal));

        foreach (var file in made.Where(m => m.Variant.Format != DerivativeFormat.Jpeg))
        {
            using var image = Read(file.Content);
            Assert.True(image.HasAlpha && !image.IsOpaque, $"{file.Variant.Name} lost its transparency.");
            Assert.Equal(0, image.GetPixels().GetPixel((int)(image.Width / 2), (int)image.Height - 1).ToColor()!.A);
        }

        foreach (var file in made.Where(m => m.Variant.Format == DerivativeFormat.Jpeg))
        {
            using var image = Read(file.Content);
            Assert.False(image.HasAlpha, $"{file.Variant.Name} is see-through.");
            var below = image.GetPixels().GetPixel((int)(image.Width / 2), (int)image.Height - 1).ToColor()!;
            Assert.True(below.R > 240 && below.G > 240 && below.B > 240, $"{file.Variant.Name} came down onto {below}.");
        }
    }

    // Nothing of the copy rides along: not a profile, not a comment, not a crop's place on the photo it came from.
    [Fact]
    public async Task No_metadata_reaches_a_file()
    {
        var copy = TestPhotos.Convert(TestPhotos.Png(400, 1200), MagickFormat.Jpeg, image =>
        {
            image.SetProfile(TestPhotos.LocationExif());
            image.SetProfile(TestPhotos.LocationXmp());
            image.Comment = "Shot at 41.88, -87.63";
        });
        var plan = MediaDerivatives.Plan(400, 1200, MediaLimits.CenterFocal, 0);

        var made = await RenderAsync(copy, plan);

        foreach (var file in made)
        {
            var text = Encoding.Latin1.GetString(file.Content);
            Assert.DoesNotContain("41.88", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ProbeCam", text, StringComparison.Ordinal);
            using var image = Read(file.Content);
            Assert.Null(image.GetExifProfile());
            Assert.Null(image.GetXmpProfile());
            Assert.Equal((0, 0), (image.Page.X, image.Page.Y));
        }
    }

    // One copy always makes the same bytes, so a file never has to be replaced under a name readers have been given.
    [Fact]
    public async Task One_copy_always_makes_the_same_files()
    {
        var copy = Jpeg(800, 600);
        var plan = MediaDerivatives.Plan(800, 600, 250, 750);

        var first = await RenderAsync(copy, plan);
        var second = await RenderAsync(copy, plan);

        Assert.Equal(first.Select(m => m.Content), second.Select(m => m.Content));
    }

    // A copy written as a PNG is read as a PNG and one as a JPEG as a JPEG, by its own first bytes - never by a shape the
    // image library guessed.
    [Fact]
    public async Task A_copy_is_read_as_the_shape_its_own_bytes_say()
    {
        var plan = MediaDerivatives.Plan(64, 48, MediaLimits.CenterFocal, MediaLimits.CenterFocal);

        foreach (var copy in new[] { TestPhotos.Png(64, 48), Jpeg(64, 48) })
        {
            var made = await RenderAsync(copy, plan);
            Assert.All(made.Where(m => m.Variant.Crop is null), m => Assert.Equal((64, 48), SizeOf(m.Content)));
            Assert.Equal((32, 48), SizeOf(made.Single(m => m.Variant.Crop is not null).Content));
        }
    }

    // Anything that is not one of the two shapes a normalized copy is written in, or is damaged, is no copy: said, never thrown.
    [Theory]
    [InlineData("nothing")]
    [InlineData("webp")]
    [InlineData("cut-short")]
    [InlineData("text")]
    public async Task A_file_that_is_no_normalized_copy_is_unreadable(string kind)
    {
        var copy = kind switch
        {
            "nothing" => [],
            "webp" => TestPhotos.AnimatedWebP(),
            "cut-short" => Jpeg(64, 48)[..6],
            _ => Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>"),
        };

        var rendering = await _renderer.RenderAsync(
            new MemoryStream(copy),
            new PhotoSize(64, 48),
            MediaDerivatives.Plan(64, 48, MediaLimits.CenterFocal, MediaLimits.CenterFocal),
            CancellationToken.None);

        Assert.Equal(PhotoRenderStep.Unreadable, rendering.Step);
        Assert.Null(rendering.Variants);
    }

    // A copy claiming more pixels than may be read is refused from its header, before a pixel of it is decoded.
    [Fact]
    public async Task A_copy_claiming_too_many_pixels_is_too_large()
    {
        var copy = TestPhotos.Png(20_001, 2, alpha: false, sixteenBits: false, (_, _) => (1, 2, 3, 255));

        var rendering = await _renderer.RenderAsync(
            new MemoryStream(copy),
            new PhotoSize(20_001, 2),
            MediaDerivatives.Plan(20_001, 2, MediaLimits.CenterFocal, MediaLimits.CenterFocal),
            CancellationToken.None);

        Assert.Equal(PhotoRenderStep.TooManyPixels, rendering.Step);
    }

    // A copy is read under its own limit, not the original's: one larger than an upload may be is still read, because a copy
    // can be larger than the photo it was made from.
    [Fact]
    public async Task A_copy_larger_than_an_upload_is_still_read()
    {
        Assert.True(MediaLimits.MaxNormalizedBytes > MediaLimits.MaxUploadBytes);

        // A real JPEG, then padding past the upload limit: JPEG readers stop at the end-of-image marker.
        var photo = Jpeg(64, 48);
        var padded = new byte[MediaLimits.MaxUploadBytes + 1];
        photo.CopyTo(padded, 0);

        var rendering = await _renderer.RenderAsync(
            new MemoryStream(padded),
            new PhotoSize(64, 48),
            MediaDerivatives.Plan(64, 48, MediaLimits.CenterFocal, MediaLimits.CenterFocal),
            CancellationToken.None);

        Assert.Equal(PhotoRenderStep.Rendered, rendering.Step);
        Assert.All(rendering.Variants!.Where(m => m.Variant.Crop is null), m => Assert.Equal((64, 48), SizeOf(m.Content)));
    }

    // ...and one past that limit of its own is its size, not its shape: told apart from a file that is no copy at all, so an
    // operator reading the log knows which it was.
    [Fact]
    public async Task A_copy_larger_than_a_copy_may_be_is_too_many_bytes()
    {
        var huge = new byte[MediaLimits.MaxNormalizedBytes + 1];
        Jpeg(8, 8).CopyTo(huge, 0);

        var rendering = await _renderer.RenderAsync(
            new MemoryStream(huge),
            new PhotoSize(8, 8),
            MediaDerivatives.Plan(8, 8, MediaLimits.CenterFocal, MediaLimits.CenterFocal),
            CancellationToken.None);

        Assert.Equal(PhotoRenderStep.TooManyBytes, rendering.Step);
    }

    // Nothing wanted is nothing made, and nothing read: what a photo that already has every file it owes asks for.
    [Fact]
    public async Task Nothing_wanted_reads_nothing()
    {
        var read = false;
        var rendering = await _renderer.RenderAsync(new WatchedStream(() => read = true), new PhotoSize(8, 8), [], CancellationToken.None);

        Assert.Equal(PhotoRenderStep.Rendered, rendering.Step);
        Assert.Empty(rendering.Variants!);
        Assert.False(read);
    }

    // Many photos' files at once, one photo at a time underneath: each comes out its own.
    [Fact]
    public async Task Photos_rendered_at_once_each_come_out_their_own()
    {
        var sizes = Enumerable.Range(1, 5).Select(i => (Width: 100 + (i * 10), Height: 80)).ToList();

        var renderings = await Task.WhenAll(sizes.Select(s =>
            RenderAsync(Jpeg(s.Width, s.Height), MediaDerivatives.Plan(s.Width, s.Height, MediaLimits.CenterFocal, MediaLimits.CenterFocal))));

        Assert.Equal(
            sizes.Select(s => (s.Width, s.Height)),
            renderings.Select(r => SizeOf(r.Where(m => m.Variant.Crop is null && m.Variant.Format == DerivativeFormat.Jpeg)
                .MaxBy(m => m.Variant.Width)!.Content)));
    }

    // One photo at a time in a PROCESS, which is what the gateway, IPhotoDerivatives and media.md all promise. The limits
    // the gate protects (ResourceLimits) are the image library's own statics, so the gate has to be static too: an instance
    // field would let a second instance - a test's own, a second container's - hold two photos' pixels against one budget.
    // Asserted structurally, because that is the invariant; a timing test could only ever suggest it.
    [Fact]
    public void The_gate_that_holds_one_photo_at_a_time_belongs_to_the_process()
    {
        var gate = typeof(MagickPhotoNormalizer)
            .GetFields(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(SemaphoreSlim))
            .ToList();

        var only = Assert.Single(gate);
        Assert.True(only.IsStatic, $"{only.Name} holds one photo at a time, so it must be the process's, not an instance's.");

        // ...and nothing disposes it, because it outlives every instance. The gateway is therefore not disposable at all,
        // which also means the three singleton registrations it is resolved through cannot dispose it three times.
        Assert.DoesNotContain(typeof(IDisposable), typeof(MagickPhotoNormalizer).GetInterfaces());
        Assert.DoesNotContain(typeof(IAsyncDisposable), typeof(MagickPhotoNormalizer).GetInterfaces());
    }

    // Both jobs the library does, from two instances, many at once: every one finishes and each comes out its own, so the
    // one gate serializes the work rather than dropping or mixing any of it.
    [Fact]
    public async Task Reading_and_rendering_at_once_from_two_instances_each_come_out_their_own()
    {
        var other = new MagickPhotoNormalizer();
        var sizes = Enumerable.Range(0, 4).Select(i => 200 + i).ToList();

        var reads = sizes.Select(width => Task.Run(async () =>
            await _renderer.NormalizeAsync(new MemoryStream(TestPhotos.Png(width, 150)), MediaType.Png, CancellationToken.None)));
        var renders = sizes.Select(width => Task.Run(async () => await other.RenderAsync(
            new MemoryStream(Jpeg(width, 150)),
            new PhotoSize(width, 150),
            MediaDerivatives.Plan(width, 150, MediaLimits.CenterFocal, MediaLimits.CenterFocal),
            CancellationToken.None)));

        var (read, made) = (await Task.WhenAll(reads), await Task.WhenAll(renders));

        Assert.Equal(sizes.Select(w => new PhotoSize(w, 150)), read.Select(r => r.Size!.Value));
        Assert.Equal(
            sizes.Select(w => (w, 150)),
            made.Select(r => SizeOf(r.Variants!.Where(v => v.Variant.Crop is null).MaxBy(v => v.Variant.Width)!.Content)));
    }

    private async Task<IReadOnlyList<RenderedDerivative>> RenderAsync(byte[] copy, IReadOnlyList<DerivativeVariant> wanted)
    {
        var size = SizeOf(copy);
        var rendering = await _renderer.RenderAsync(
            new MemoryStream(copy),
            new PhotoSize(size.Width, size.Height),
            wanted,
            CancellationToken.None);
        Assert.Equal(PhotoRenderStep.Rendered, rendering.Step);
        return rendering.Variants!;
    }

    private static byte[] Jpeg(int width, int height) => TestPhotos.Convert(TestPhotos.Png(width, height), MagickFormat.Jpeg);

    private static MagickImage Read(byte[] file) => new(file);

    private static (int Width, int Height) SizeOf(byte[] file)
    {
        using var image = Read(file);
        return ((int)image.Width, (int)image.Height);
    }

    /// <summary>Which shape a file is, by its own first bytes, as a browser would tell.</summary>
    private static DerivativeFormat ShapeOf(byte[] file)
    {
        if (file.Length >= 2 && file[0] == 0xFF && file[1] == 0xD8)
        {
            return DerivativeFormat.Jpeg;
        }

        if (file.Length >= 12 && file.AsSpan(0, 4).SequenceEqual("RIFF"u8) && file.AsSpan(8, 4).SequenceEqual("WEBP"u8))
        {
            return DerivativeFormat.WebP;
        }

        Assert.True(file.Length >= 12 && file.AsSpan(4, 4).SequenceEqual("ftyp"u8) && file.AsSpan(8, 4).SequenceEqual("avif"u8));
        return DerivativeFormat.Avif;
    }

    /// <summary>A stream that says whether anything read it at all.</summary>
    private sealed class WatchedStream(Action read) : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            read();
            return 0;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            read();
            return ValueTask.FromResult(0);
        }
    }
}
