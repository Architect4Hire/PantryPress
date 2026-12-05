using System.Text;
using ImageMagick;
using ImageMagick.Configuration;
using ImageMagick.Formats;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Reads photos with ImageMagick, through Magick.NET (PP6.4; Apache-2.0, its native libraries bundled): the one library that
/// decodes HEIC on Linux as well as JPEG, PNG, and WebP, and writes the AVIF and WebP readers are sent (PP6.5). Only this
/// class names it, and none of its types leave (external.md). It reads an original into its normalized copy
/// (<see cref="IPhotoNormalizer"/>, PP6.4) and makes every file readers are sent from that copy
/// (<see cref="IPhotoDerivatives"/>, PP6.5), behind one gate, so one photo's pixels are held at a time whichever work asks.
/// <para>
/// ImageMagick reads far more than photos, and has a history of flaws in the readers a photo library never needs, so the
/// process is locked down before anything else touches it (<see cref="EnsureConfigured"/>): a security policy that refuses
/// every reader and writer but these few, every external program, and every file path read from inside an image; and a
/// backstop on a photo's sides. Each file is read as the type its first bytes were found to be at upload, never one ImageMagick guesses,
/// and its header is checked against <see cref="PhotoNormalizing.Fits"/> before a pixel is decoded. One photo is read at a
/// time in a process, so a Worker's memory holds one photo's pixels, not one per outbox delivery.
/// </para>
/// <para>
/// A HEIC photo's turn is in its container, which the HEIC reader applies itself and then reports the photo upright, so it
/// is never turned twice; a JPEG, PNG, or WebP's is in its EXIF, which <c>AutoOrient</c> applies.
/// </para>
/// </summary>
internal sealed class MagickPhotoNormalizer : IPhotoNormalizer, IPhotoDerivatives
{
    /// <summary>
    /// The readers and writers ImageMagick may use, and nothing else: the four photo types an upload may be (PP6.2), the two
    /// a normalized copy is written as (PP6.4), and the three readers are sent (PP6.5). No program it could start, no file
    /// path an image names (<c>@file</c>), and no other reader or writer - SVG, MVG, PostScript, text, GIF, and the rest - is
    /// allowed.
    /// <para>
    /// WebP and AVIF gained <c>write</c> for PP6.5, on purpose: what readers are sent is made here, and nothing else is
    /// written anywhere. AVIF gained <c>read</c> with it, which costs nothing - HEIC already brings the same decoder in, and
    /// what an upload may be is settled by <see cref="Business.MediaSniffer"/>, never by this policy. HEIC keeps
    /// <c>read</c> alone: this build has no encoder for it, and nothing would ask. Resizing needs no <c>filter</c> rights -
    /// that domain governs ImageMagick's process modules, not a resize filter - so the refusal of every one of them stands.
    /// </para>
    /// </summary>
    internal const string SecurityPolicy = """
        <policymap>
          <policy domain="delegate" rights="none" pattern="*" />
          <policy domain="filter" rights="none" pattern="*" />
          <policy domain="path" rights="none" pattern="@*" />
          <policy domain="resource" name="map" value="0" />
          <policy domain="coder" rights="none" pattern="*" />
          <policy domain="coder" rights="read | write" pattern="{JPEG,PNG,WEBP,AVIF}" />
          <policy domain="coder" rights="read" pattern="{HEIC}" />
        </policymap>
        """;

    /// <summary>
    /// How many pixels a photo may have for ImageMagick to hold them in memory; a larger one's pixels go to a temporary file,
    /// which it removes when the photo is done. A phone's 12-megapixel photo stays in memory; a photo at the cap spills, so it
    /// never takes the Worker past its container's memory - half a gibibyte in dev - and gets it killed mid-delivery. It is
    /// the area, not the memory limit, that decides where pixels go, and the memory map ImageMagick would try next is refused
    /// by the policy, so a spill goes to the file.
    /// </summary>
    internal const ulong PixelMemoryArea = 16UL * 1024 * 1024;

    /// <summary>How much memory ImageMagick may hold for pixels in all, beside the area.</summary>
    internal const ulong PixelMemoryBytes = 256UL * 1024 * 1024;

    /// <summary>
    /// How much temporary file ImageMagick may spill one photo's pixels into: a 50-megapixel photo and its turned copy need
    /// well under it, and it stays within the container's own disk.
    /// </summary>
    internal const ulong PixelDiskBytes = 1024UL * 1024 * 1024;

    /// <summary>
    /// One pixel, as a PNG, written here byte by byte: what <see cref="Configure"/> writes out as each shape readers are
    /// sent, to prove this process can. A PNG because the policy lets this class read one, and by hand because the policy
    /// rightly refuses the blank canvases the library would otherwise make.
    /// </summary>
    private static ReadOnlySpan<byte> OnePixelPng =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D,
        0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00,
        0x0C, 0x49, 0x44, 0x41, 0x54, 0x78, 0xDA, 0x63, 0x10, 0x50, 0x30, 0x00,
        0x00, 0x00, 0xA4, 0x00, 0x61, 0x0A, 0x9B, 0xAE, 0xDE, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    private static readonly Lazy<bool> Configured = new(Configure, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The gate that holds this process to one photo at a time. Static, because that is the promise: ImageMagick's resource
    /// limits are the process's own statics, so two instances - a second container, a test building its own - would hold two
    /// photos' pixels against one budget. Never disposed, for the same reason: it belongs to the process, not to an instance.
    /// </summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public MagickPhotoNormalizer() => EnsureConfigured();

    /// <summary>
    /// Loads the security policy and limits, once in a process, and proves the policy holds by asking for a reader it refuses.
    /// It holds only when loaded before anything else touches ImageMagick - afterwards ImageMagick ignores it without a word -
    /// so a process where it does not hold refuses to read photos at all, and the Worker refuses to start
    /// (<see cref="MediaServiceCollectionExtensions.AddMediaNormalizing"/>).
    /// </summary>
    internal static void EnsureConfigured() => _ = Configured.Value;

    public async Task<PhotoNormalization> NormalizeAsync(Stream original, MediaType type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);

        // Waited for before the original is read, so photos queued behind the one being read hold none of their bytes.
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            if (await ReadAllAsync(original, MediaLimits.MaxUploadBytes, cancellationToken) is not { } bytes)
            {
                // Larger than any upload may be: the scan kept nothing of the kind, so this is not the photo's original.
                return PhotoNormalization.Unreadable;
            }

            return Normalize(bytes, type);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    public async Task<PhotoRendering> RenderAsync(
        Stream copy,
        PhotoSize expected,
        IReadOnlyList<DerivativeVariant> wanted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(wanted);
        if (wanted.Count == 0)
        {
            return new PhotoRendering(PhotoRenderStep.Rendered, []);
        }

        // Waited for before the copy is read, as the copy itself was: photos queued behind the one being worked on hold
        // none of their bytes, and only one is decoded in a process at a time.
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            if (await ReadAllAsync(copy, MediaLimits.MaxNormalizedBytes, cancellationToken) is not { } bytes)
            {
                // More bytes than a copy may be read at - the one of its troubles an operator can act on.
                return PhotoRendering.TooManyBytes;
            }

            // Read as the shape its own first bytes say, never one ImageMagick guessed.
            return NormalizedHeader.FormatOf(bytes) is { } format
                ? Render(bytes, format, expected, wanted)
                : PhotoRendering.Unreadable;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>
    /// Reads one photo. What the photo itself is to blame for - it cannot be read, or it claims too many pixels - is an
    /// answer, and refuses it for good. What the host is to blame for - memory or the temporary file once the header has
    /// passed, a reader missing from this build - throws <see cref="PhotoReaderUnavailableException"/>, which the outbox
    /// retries, so a host that cannot read photos refuses none. A read, once started, cannot be interrupted (Magick.NET raises
    /// no progress here, and ImageMagick's time limit does not stop a read): the pixel cap bounds it to about a second, and
    /// the cap on a progressive JPEG's scans keeps a file of endless scans from holding the reader.
    /// </summary>
    private static PhotoNormalization Normalize(byte[] bytes, MediaType type)
    {
        var settings = new MagickReadSettings { Format = FormatOf(type), FrameIndex = 0, FrameCount = 1 };

        // A progressive JPEG's scans each pass over the whole photo; a real one has about ten.
        settings.SetDefine(MagickFormat.Jpeg, "max-scan-number", "100");
        var headerPassed = false;
        try
        {
            using (var header = new MagickImage())
            {
                header.Ping(bytes, settings);
                if (!PhotoNormalizing.Fits(header.Width, header.Height))
                {
                    return PhotoNormalization.TooLarge;
                }
            }

            headerPassed = true;
            using var image = new MagickImage(bytes, settings);
            image.AutoOrient();
            ToSrgb(image);

            var transparent = image.HasAlpha && !image.IsOpaque;
            if (image.HasAlpha && !transparent)
            {
                image.Alpha(AlphaAction.Off);
            }

            // Every piece of metadata goes - EXIF (its GPS location above all), XMP, IPTC, comments, and the colour profile,
            // now that the pixels are sRGB, which is what an untagged photo is taken to be.
            image.Strip();

            // Its turn is applied, so it is no longer anything to say: left set, ImageMagick writes it into a PNG as a chunk
            // of its own (orNT) that no chunk exclusion covers.
            image.Orientation = Orientation.Undefined;
            image.Depth = 8;

            // On the image and in its settings both: the JPEG writer reads the settings' type, and would write a grey photo
            // as a one-channel JPEG otherwise.
            image.ColorType = transparent ? ColorType.TrueColorAlpha : ColorType.TrueColor;
            image.Settings.ColorType = image.ColorType;

            var format = PhotoNormalizing.FormatFor(transparent);
            var content = format == NormalizedFormat.Png ? WritePng(image) : WriteJpeg(image);
            return new PhotoNormalization(
                PhotoReadStep.Normalized,
                content,
                new PhotoSize(checked((int)image.Width), checked((int)image.Height)),
                format);
        }
        catch (MagickPolicyErrorException failure)
        {
            // The policy refused a reader this class asked for itself: a mistake here, never the photo's, so it is not
            // refused for it - and no ImageMagick type leaves.
            throw new InvalidOperationException("ImageMagick's security policy refused a reader the photo reader asked for.", failure);
        }
        catch (MagickException failure) when (IsTheHosts(failure, headerPassed))
        {
            throw new PhotoReaderUnavailableException();
        }
        catch (MagickResourceLimitErrorException)
        {
            // The backstop on a photo's sides, before its header has been checked.
            return PhotoNormalization.TooLarge;
        }
        catch (MagickException)
        {
            return PhotoNormalization.Unreadable;
        }
    }

    /// <summary>
    /// Whether a failure is the host's rather than the photo's: a reader this build lacks, at any point; and, once the header
    /// has passed, running out of memory or temporary file, or a pixel store that would not open.
    /// </summary>
    private static bool IsTheHosts(MagickException failure, bool headerPassed) =>
        failure is MagickMissingDelegateErrorException or MagickModuleErrorException
        || (headerPassed && failure is MagickResourceLimitErrorException or MagickCacheErrorException or MagickFileOpenErrorException);

    /// <summary>
    /// Brings the pixels into sRGB: through the photo's own colour profile when it has one (a phone's Display P3, a camera's
    /// Adobe RGB, a print file's CMYK), through a common press profile for CMYK with none, and as they are otherwise - a photo
    /// with no profile is sRGB by every browser's reading. Grey photos become colour ones, so every copy is the same shape.
    /// </summary>
    private static void ToSrgb(MagickImage image)
    {
        if (image.GetColorProfile() is { } profile)
        {
            try
            {
                image.TransformColorSpace(profile, ColorProfiles.SRGB);
            }
            catch (MagickErrorException failure) when (failure is not (MagickResourceLimitErrorException or MagickCacheErrorException
                or MagickPolicyErrorException))
            {
                // A profile that does not fit the pixels - an RGB profile on a grey photo, say - or that cannot be read: every
                // browser shows such a photo by setting the profile aside, and so does this.
                image.RemoveProfile(profile);
            }
        }
        else if (image.ColorSpace == ColorSpace.CMYK)
        {
            image.TransformColorSpace(ColorProfiles.USWebCoatedSWOP, ColorProfiles.SRGB);
        }

        if (image.ColorSpace != ColorSpace.sRGB)
        {
            image.ColorSpace = ColorSpace.sRGB;
        }
    }

    // Written in one pass, as the rows come: optimized coding and progressive scans each make the encoder hold every
    // coefficient of the photo at once - some 300 MB at the cap, more than the dev Worker has - for a file a few per cent smaller.
    private static byte[] WriteJpeg(MagickImage image)
    {
        image.Quality = PhotoNormalizing.JpegQuality;
        image.Settings.Interlace = Interlace.NoInterlace;
        image.Settings.SetDefines(new JpegWriteDefines { SamplingFactor = JpegSamplingFactor.Ratio444, OptimizeCoding = false });
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    // No ancillary chunk at all - no text, dates, EXIF, or colour chunks - so nothing of the original rides along.
    private static byte[] WritePng(MagickImage image)
    {
        image.Settings.SetDefines(new PngWriteDefines { ExcludeChunks = PngChunkFlags.All });
        return image.ToByteArray(MagickFormat.Png);
    }

    private static MagickFormat WriterOf(DerivativeFormat format) => format switch
    {
        DerivativeFormat.Jpeg => MagickFormat.Jpeg,
        DerivativeFormat.WebP => MagickFormat.WebP,
        DerivativeFormat.Avif => MagickFormat.Avif,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "No derivative is kept as this."),
    };

    private static MagickFormat FormatOf(MediaType type) => type switch
    {
        MediaType.Jpeg => MagickFormat.Jpeg,
        MediaType.Png => MagickFormat.Png,
        MediaType.WebP => MagickFormat.WebP,
        MediaType.Heic => MagickFormat.Heic,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No photo is read as this type."),
    };

    /// <summary>
    /// The whole of <paramref name="content"/>, or null once it is larger than <paramref name="limit"/>. An original is read
    /// under the upload limit, which is exactly what it may be; a normalized copy under its own, because a copy is not the
    /// original and can be larger (<see cref="MediaLimits.MaxNormalizedBytes"/>).
    /// </summary>
    private static async Task<byte[]?> ReadAllAsync(Stream content, long limit, CancellationToken cancellationToken)
    {
        // One byte past the limit, so a file over it is found by the byte that is one too many rather than by reading all of
        // it. Sized from what the store says the file is when it says anything, and grown in doublings from a modest start
        // when it does not: a doubling that starts from nothing would, at the copy limit, hold the old array, the new one and
        // then a third for the answer - three times the file on the large-object heap before a pixel is decoded - while
        // sizing every read at the limit would charge a phone's photo the whole of it.
        var ceiling = (int)Math.Min(limit, int.MaxValue - 1) + 1;
        var kept = new byte[Math.Clamp(Length(content) + 1, 64 * 1024, ceiling)];
        var filled = 0;
        while (true)
        {
            if (filled == kept.Length)
            {
                if (kept.Length == ceiling)
                {
                    // The ceiling is one past the limit, so a file that fills it is over the limit.
                    return null;
                }

                Array.Resize(ref kept, (int)Math.Min((long)kept.Length * 2, ceiling));
            }

            var read = await content.ReadAsync(kept.AsMemory(filled), cancellationToken);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled == kept.Length ? kept : kept.AsSpan(0, filled).ToArray();
    }

    /// <summary>What <paramref name="content"/> says its length is, or nothing when it will not say.</summary>
    private static int Length(Stream content)
    {
        try
        {
            return content.CanSeek ? (int)Math.Min(content.Length - content.Position, int.MaxValue - 1) : 0;
        }
        catch (NotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Makes every wanted file from one decode of the normalized copy. The copy's own failures are answers, as they are when
    /// it is read (<see cref="Normalize"/>); the host's throw <see cref="PhotoReaderUnavailableException"/> and are retried.
    /// <para>
    /// The pixels are met once, and the largest thing held at a time is bounded: the crops are taken from the photo at its
    /// own size, then one copy at the widest width wanted is made and the full-size photo let go, and every narrower width
    /// comes from that one copy rather than from the photo again. So a photo at the pixel cap costs about what reading it
    /// cost (PP6.4), not that again per file.
    /// </para>
    /// </summary>
    private static PhotoRendering Render(
        byte[] bytes,
        NormalizedFormat format,
        PhotoSize expected,
        IReadOnlyList<DerivativeVariant> wanted)
    {
        var settings = new MagickReadSettings
        {
            Format = format == NormalizedFormat.Png ? MagickFormat.Png : MagickFormat.Jpeg,
            FrameIndex = 0,
            FrameCount = 1,
        };
        settings.SetDefine(MagickFormat.Jpeg, "max-scan-number", "100");
        var headerPassed = false;
        try
        {
            using (var header = new MagickImage())
            {
                header.Ping(bytes, settings);
                if (!PhotoNormalizing.Fits(header.Width, header.Height))
                {
                    return PhotoRendering.TooManyPixels;
                }

                // The plan was made from the size the photo is recorded at. If the copy is some other size - which only a
                // copy that is not this photo's could be - nothing is made, rather than every file stretched to a shape the
                // photo never had.
                if (header.Width != (uint)expected.Width || header.Height != (uint)expected.Height)
                {
                    return PhotoRendering.NotTheSizeRecorded;
                }
            }

            headerPassed = true;
            var made = new Dictionary<string, byte[]>(wanted.Count, StringComparer.Ordinal);
            var whole = wanted.Where(v => v.Crop is null).ToList();
            MagickImage? photo = new(bytes, settings);
            try
            {
                photo.Depth = 8;

                // The crops first, from the photo at its own size, so nothing is cropped out of an already shrunken copy.
                foreach (var variant in wanted)
                {
                    if (variant.Crop is { } box)
                    {
                        made[variant.Name] = Encode(photo, variant, box);
                    }
                }

                MagickImage? widest = null;
                try
                {
                    if (whole.Count > 0)
                    {
                        widest = (MagickImage)photo.Clone();
                        var top = whole.MaxBy(v => v.Width)!;
                        if (widest.Width != (uint)top.Width || widest.Height != (uint)top.Height)
                        {
                            Resize(widest, top.Width, top.Height);
                        }
                    }

                    // The full-size pixels are let go before a single file is encoded from the copy.
                    photo.Dispose();
                    photo = null;
                    foreach (var variant in whole)
                    {
                        made[variant.Name] = Encode(widest!, variant, box: null);
                    }
                }
                finally
                {
                    widest?.Dispose();
                }
            }
            finally
            {
                photo?.Dispose();
            }

            // In the order they were asked for, whatever order the work was done in, so what a delivery keeps first is what
            // the plan put first (MediaDerivatives).
            return new PhotoRendering(
                PhotoRenderStep.Rendered,
                [.. wanted.Select(variant => new RenderedDerivative(variant, made[variant.Name]))]);
        }
        catch (MagickPolicyErrorException failure)
        {
            // The policy refused a reader or a writer this class asked for itself: a mistake here, never the photo's.
            throw new InvalidOperationException("ImageMagick's security policy refused a coder the photo reader asked for.", failure);
        }
        catch (MagickException failure) when (IsTheHosts(failure, headerPassed))
        {
            throw new PhotoReaderUnavailableException();
        }
        catch (MagickResourceLimitErrorException)
        {
            return PhotoRendering.TooManyPixels;
        }
        catch (MagickException)
        {
            return PhotoRendering.Unreadable;
        }
    }

    /// <summary>
    /// One file's bytes: the region <paramref name="box"/> of <paramref name="source"/> - or the whole of it - at the variant's size,
    /// written as the variant says. <paramref name="source"/> is left exactly as it was, so every file is made from the same
    /// pixels.
    /// </summary>
    private static byte[] Encode(MagickImage source, DerivativeVariant variant, CropBox? box)
    {
        // Only the region's own pixels for a crop, rather than a second copy of the whole photo cropped down.
        using var image = box is { } crop
            ? (MagickImage)source.CloneArea(crop.Left, crop.Top, (uint)crop.Width, (uint)crop.Height)
            : (MagickImage)source.Clone();
        if (box is not null)
        {
            // A crop leaves the region's place on the old photo behind, which a PNG would carry as its offset.
            image.ResetPage();
        }

        if (image.Width != (uint)variant.Width || image.Height != (uint)variant.Height)
        {
            Resize(image, variant.Width, variant.Height);
        }

        // The copy carries none already; this is what keeps a writer from putting any of its own back.
        image.Strip();
        image.Orientation = Orientation.Undefined;
        image.Depth = 8;

        return variant.Format switch
        {
            DerivativeFormat.Jpeg => WriteDerivativeJpeg(image),
            DerivativeFormat.WebP => WriteWebP(image),
            DerivativeFormat.Avif => WriteAvif(image),
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant.Format, "No derivative is kept as this."),
        };
    }

    /// <summary>
    /// Exactly the size asked for, with the same filter every time, so one photo always makes the same file. Lanczos is
    /// ImageMagick's own choice for making a photo smaller; it is named here so an upgrade cannot change it.
    /// </summary>
    private static void Resize(MagickImage image, int width, int height)
    {
        image.FilterType = FilterType.Lanczos;
        image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
    }

    /// <summary>
    /// The fallback, and the pin. A JPEG cannot be see-through, so a photo that is comes down onto white rather than onto
    /// whatever black the encoder would leave; the two smaller formats keep the transparency. Chroma at 4:2:0, unlike the
    /// normalized copy's 4:4:4: this is the file a reader looks at, not the one every other is made from.
    /// </summary>
    private static byte[] WriteDerivativeJpeg(MagickImage image)
    {
        if (image.HasAlpha)
        {
            // Onto the background rather than onto a canvas of white: making one would ask for the solid-colour pseudo-reader,
            // which the security policy refuses - rightly, since it is a reader no photo needs.
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        image.Alpha(AlphaAction.Off);
        image.ColorType = ColorType.TrueColor;
        image.Settings.ColorType = image.ColorType;
        image.Quality = (uint)MediaDerivatives.JpegQuality;
        image.Settings.Interlace = Interlace.NoInterlace;

        // As the normalized copy is written: in one pass, holding rows rather than the whole photo's coefficients.
        image.Settings.SetDefines(new JpegWriteDefines { SamplingFactor = JpegSamplingFactor.Ratio420, OptimizeCoding = false });
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    private static byte[] WriteWebP(MagickImage image)
    {
        image.Quality = (uint)MediaDerivatives.WebPQuality;
        return image.ToByteArray(MagickFormat.WebP);
    }

    private static byte[] WriteAvif(MagickImage image)
    {
        image.Quality = (uint)MediaDerivatives.AvifQuality;
        image.Settings.SetDefine(
            MagickFormat.Avif,
            "speed",
            MediaDerivatives.AvifSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return image.ToByteArray(MagickFormat.Avif);
    }

    private static bool Configure()
    {
        var files = ConfigurationFiles.Default;
        files.Policy.Data = SecurityPolicy;

        // No external program exists to start at all, beside the policy refusing every one.
        files.Delegates.Data = "<delegatemap></delegatemap>";
        MagickNET.Initialize(files);

        // A backstop behind the header check, which decides first: past these ImageMagick refuses a photo itself, as an error
        // that is not told apart from a damaged file, so they stand well beyond what the header check lets through.
        ResourceLimits.Width = 2 * MediaLimits.MaxPhotoSide;
        ResourceLimits.Height = 2 * MediaLimits.MaxPhotoSide;
        ResourceLimits.Area = PixelMemoryArea;
        ResourceLimits.Memory = PixelMemoryBytes;
        ResourceLimits.Disk = PixelDiskBytes;

        // The proof: a reader the policy refuses must be refused. An SVG is the classic way into ImageMagick's other readers.
        try
        {
            using var refused = new MagickImage(
                Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>"),
                new MagickReadSettings { Format = MagickFormat.Svg });
        }
        catch (MagickPolicyErrorException)
        {
            // ...and every photo type an upload may be can be read by this build.
            var readable = MagickNET.SupportedFormats.Where(f => f.SupportsReading).Select(f => f.Format).ToHashSet();
            foreach (var type in Enum.GetValues<MediaType>())
            {
                if (!readable.Contains(FormatOf(type)))
                {
                    throw new InvalidOperationException($"This build of ImageMagick cannot read {type} photos.");
                }
            }

            // ...and every shape readers are sent can actually be written here (PP6.5), proven by writing one rather than by
            // asking what the build supports: AVIF needs an AV1 encoder built into the image library, which not every build
            // of it has, and the policy's own write rights are enforced at the write, not in that list - so a slip in either
            // would otherwise let the host start and then fail on every photo.
            var writable = MagickNET.SupportedFormats.Where(f => f.SupportsWriting).Select(f => f.Format).ToHashSet();
            foreach (var format in Enum.GetValues<DerivativeFormat>())
            {
                if (!writable.Contains(WriterOf(format)))
                {
                    throw new InvalidOperationException($"This build of ImageMagick cannot write {format} files.");
                }
            }

            // A one-pixel PNG, which the policy lets this class read, written out as each of the three.
            using var proof = new MagickImage(OnePixelPng, new MagickReadSettings { Format = MagickFormat.Png });
            foreach (var format in Enum.GetValues<DerivativeFormat>())
            {
                try
                {
                    if (proof.ToByteArray(WriterOf(format)).Length == 0)
                    {
                        throw new InvalidOperationException($"ImageMagick wrote nothing for a {format} file.");
                    }
                }
                catch (MagickException failure)
                {
                    throw new InvalidOperationException($"ImageMagick cannot write {format} files here.", failure);
                }
            }

            return true;
        }

        throw new InvalidOperationException(
            "ImageMagick's security policy is not in force: something used ImageMagick before the photo reader loaded it.");
    }
}
