using System.Text;
using ImageMagick;
using ImageMagick.Configuration;
using ImageMagick.Formats;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Reads photos with ImageMagick, through Magick.NET (PP6.4; Apache-2.0, its native libraries bundled): the one library that
/// decodes HEIC on Linux as well as JPEG, PNG, and WebP, and can write the AVIF and WebP PP6.5 needs, once that prompt allows
/// them. Only this class names it, and none of its types leave (external.md).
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
internal sealed class MagickPhotoNormalizer : IPhotoNormalizer, IDisposable
{
    /// <summary>
    /// The readers and writers ImageMagick may use, and nothing else: the four photo types an upload may be (PP6.2) and the two
    /// a normalized copy is written as. No program it could start, no file path an image names (<c>@file</c>), and no other
    /// reader or writer - SVG, MVG, PostScript, text, and the rest - is allowed. PP6.5 adds the writers it needs.
    /// </summary>
    internal const string SecurityPolicy = """
        <policymap>
          <policy domain="delegate" rights="none" pattern="*" />
          <policy domain="filter" rights="none" pattern="*" />
          <policy domain="path" rights="none" pattern="@*" />
          <policy domain="resource" name="map" value="0" />
          <policy domain="coder" rights="none" pattern="*" />
          <policy domain="coder" rights="read | write" pattern="{JPEG,PNG}" />
          <policy domain="coder" rights="read" pattern="{WEBP,HEIC}" />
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

    private static readonly Lazy<bool> Configured = new(Configure, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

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
        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            if (await ReadAllAsync(original, cancellationToken) is not { } bytes)
            {
                // Larger than any upload may be: the scan kept nothing of the kind, so this is not the photo's original.
                return PhotoNormalization.Unreadable;
            }

            return Normalize(bytes, type);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public void Dispose() => _oneAtATime.Dispose();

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

    private static MagickFormat FormatOf(MediaType type) => type switch
    {
        MediaType.Jpeg => MagickFormat.Jpeg,
        MediaType.Png => MagickFormat.Png,
        MediaType.WebP => MagickFormat.WebP,
        MediaType.Heic => MagickFormat.Heic,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No photo is read as this type."),
    };

    /// <summary>The whole of <paramref name="content"/>, or null once it is larger than any upload may be.</summary>
    private static async Task<byte[]?> ReadAllAsync(Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (copy.Length + read > MediaLimits.MaxUploadBytes)
            {
                return null;
            }

            copy.Write(buffer, 0, read);
        }

        return copy.ToArray();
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

            return true;
        }

        throw new InvalidOperationException(
            "ImageMagick's security policy is not in force: something used ImageMagick before the photo reader loaded it.");
    }
}
