using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// What readers may be sent of a photo, and where each file is kept (MED-002, RND-006; PP6.5), owner-approved. Pure and
/// deterministic: the same photo, size, and focal point always plan the same files under the same names, so the plan can be
/// made again at any time and a file already kept is known to be the one that would be written.
/// <para>
/// A photo gets every ladder width below its own, plus its own width capped at <see cref="MaxWidth"/>, in all three formats:
/// nothing is ever made larger than it was taken, and the largest step is always there for <c>srcset</c> to offer. It also
/// gets one pin: the largest 2:3 region holding the focal point, at most <see cref="PinWidth"/> by <see cref="PinHeight"/>,
/// as a JPEG alone, because that is what Pinterest fetches.
/// </para>
/// <para>
/// A photo's folder is <see cref="Folder"/>: a digest of the site, the photo's own id, the original's SHA-256, and
/// <see cref="SpecVersion"/>. Each part earns its place.
/// </para>
/// <para>
/// The <b>photo's id</b> makes the folder one photo's and no other's. Two things follow. A refusal removes the whole folder,
/// so a folder shared by two rows of one site holding the same file would let one row's refusal - for a reason that has
/// nothing to do with the bytes, such as a scan that never answered - take the other row's files while that row stayed
/// usable, with nothing to make them again. And the id is the one part of the digest an outsider never holds: the site's id
/// leads every name, the specification's version is a constant, and the original's SHA-256 is what anyone with the file
/// computes - so without the id in it, anyone holding a photo could work out its folder and ask the store whether a blog
/// holds that file, including one it has never published. The cost is that a site uploading one file twice keeps two sets
/// of files; that is the blogger's own storage, and it is the cheaper of the two prices.
/// </para>
/// <para>
/// The <b>site's id</b> keys it, so the same file on two sites is two unrelated folders. The <b>original's SHA-256</b> keeps
/// it content-addressed, so other bytes are another folder and a kept file never has to be replaced. The
/// <b>specification's version</b> moves every folder at once when the ladder changes, so the old one is swept up as unused
/// (PP6.7) rather than served half old.
/// </para>
/// </summary>
internal static class MediaDerivatives
{
    /// <summary>
    /// Which specification the files in a folder were made to. Bumping it gives every photo a new folder, so every address
    /// readers are sent changes: a reviewed decision, never a tidy-up.
    /// </summary>
    public const int SpecVersion = 1;

    /// <summary>
    /// The widths readers are offered: a phone at one and two times, the usual content column at one and two times, and one
    /// step for a full-width photo on a large screen. A photo narrower than a width is never stretched to it.
    /// </summary>
    public static ReadOnlySpan<int> Widths => [320, 640, 960, 1280, 1920];

    /// <summary>The widest a photo is ever sent at, however large it was taken.</summary>
    public const int MaxWidth = 1920;

    /// <summary>How wide the pin is at most: what Pinterest asks for (MED-002).</summary>
    public const int PinWidth = 1000;

    /// <summary>How tall the pin is at most, two by three.</summary>
    public const int PinHeight = 1500;

    /// <summary>
    /// The AVIF quality: where the format's own measurements put it well past a JPEG at 80 for about a quarter of the bytes.
    /// </summary>
    public const int AvifQuality = 55;

    /// <summary>
    /// How hard the AVIF encoder works, set on purpose rather than left to the library: at 0 one photo takes three quarters
    /// of a minute for no fewer bytes, at 9 the file is a seventh larger, and 6 is both the library's own default today and
    /// the knee of the curve. Named here so an upgrade cannot quietly change it.
    /// </summary>
    public const int AvifSpeed = 6;

    public const int WebPQuality = 78;

    public const int JpegQuality = 80;

    /// <summary>
    /// How many bytes of the digest name a folder: a hundred and sixty bits, which no one can collide and which base-32 writes
    /// in thirty-two characters a URL never has to escape.
    /// </summary>
    private const int DigestBytes = 20;

    /// <summary>Lower case, so an address never depends on case being kept; RFC 4648's alphabet without its padding.</summary>
    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    /// <summary>
    /// The order files are made in, cheapest and most needed first, so a delivery that gets only part way leaves the most
    /// useful files behind: the pin, then the fallback every browser reads, then the two smaller formats.
    /// </summary>
    private static ReadOnlySpan<DerivativeFormat> Formats => [DerivativeFormat.Jpeg, DerivativeFormat.WebP, DerivativeFormat.Avif];

    /// <summary>
    /// The folder <paramref name="site"/>'s photo <paramref name="asset"/>, of those bytes, is kept in: a digest of all
    /// four parts, written as text so it is the same on every machine. It belongs to that one photo, so no other row's
    /// refusal can reach it, and an outsider holding the file cannot work it out.
    /// </summary>
    public static string Folder(SiteId site, MediaAssetId asset, ReadOnlySpan<byte> contentHash) =>
        Folder(site, asset, contentHash, SpecVersion);

    /// <summary>
    /// The folders earlier specifications kept this photo's files in, oldest first (PP6.7): a removal or a making names only
    /// today's folder (<see cref="Folder(SiteId, MediaAssetId, ReadOnlySpan{byte})"/>), so these are found by name for the
    /// sweep alone. None while <see cref="SpecVersion"/> is the first.
    /// </summary>
    public static IReadOnlyList<string> EarlierFolders(SiteId site, MediaAssetId asset, ReadOnlySpan<byte> contentHash)
    {
        var folders = new List<string>(SpecVersion - 1);
        for (var version = 1; version < SpecVersion; version++)
        {
            folders.Add(Folder(site, asset, contentHash, version));
        }

        return folders;
    }

    /// <summary>The folder the specification numbered <paramref name="specVersion"/> keeps a photo's files in.</summary>
    internal static string Folder(SiteId site, MediaAssetId asset, ReadOnlySpan<byte> contentHash, int specVersion)
    {
        if (contentHash.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(contentHash), contentHash.Length, "A photo's content hash is a SHA-256.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(specVersion, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(specVersion, SpecVersion);

        Span<byte> text = stackalloc byte[32 + 32 + (SHA256.HashSizeInBytes * 2) + 16];
        var at = Encoding.ASCII.GetBytes(site.Value.ToString("N", CultureInfo.InvariantCulture), text);
        at += Encoding.ASCII.GetBytes(asset.Value.ToString("N", CultureInfo.InvariantCulture), text[at..]);
        at += Encoding.ASCII.GetBytes(Convert.ToHexStringLower(contentHash), text[at..]);
        at += Encoding.ASCII.GetBytes(specVersion.ToString(CultureInfo.InvariantCulture), text[at..]);

        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(text[..at], digest);
        return Base32(digest[..DigestBytes]);
    }

    /// <summary>
    /// What a file is kept under: the site's id, the photo's folder, and the file's name. It follows from the site, the
    /// original's hash, and the name alone, so a file can be found again - or swept up - without the row that planned it
    /// (tenancy.md rule 8).
    /// </summary>
    public static string BlobName(SiteId site, string folder, string variant) => $"{Prefix(site, folder)}{variant}";

    /// <summary>Everything kept for one photo of one site, the trailing slash included, so no other folder's name begins with it.</summary>
    public static string Prefix(SiteId site, string folder) => $"{site.Value:D}/{folder}/";

    /// <summary>
    /// Every file a photo <paramref name="width"/> by <paramref name="height"/> pixels as it is seen, with its focal point in
    /// thousandths, is to be sent as. The sizes are the photo's own as it is <see cref="MediaStatus.Ready"/>.
    /// </summary>
    public static IReadOnlyList<DerivativeVariant> Plan(int width, int height, short focalX, short focalY)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegative(focalX);
        ArgumentOutOfRangeException.ThrowIfNegative(focalY);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(focalX, MediaLimits.FocalScale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(focalY, MediaLimits.FocalScale);

        var ladder = Ladder(width);
        var variants = new List<DerivativeVariant>((ladder.Count * Formats.Length) + 1) { Pin(width, height, focalX, focalY) };
        foreach (var format in Formats)
        {
            foreach (var step in ladder)
            {
                variants.Add(new DerivativeVariant(Name(format, step), format, step, Scaled(height, step, width), Crop: null));
            }
        }

        return variants;
    }

    /// <summary>
    /// The width the library previews a photo at (PP6.9a): a phone's row of photos at twice its size, and the focal point's
    /// picture in the photo's details. Never a file of its own: the preview is one of the files <see cref="Plan"/> already
    /// makes, so showing a photo to its blogger costs nothing to make and nothing to keep.
    /// </summary>
    public const int PreviewWidth = 640;

    /// <summary>
    /// Which of <see cref="Plan"/>'s files the library previews a photo <paramref name="width"/> pixels wide by (PP6.9a): the
    /// JPEG, which every browser reads, at the first width of its ladder that is at least <see cref="PreviewWidth"/>, or at
    /// its own width when it is narrower - never a width the plan does not make. Its name depends on the width alone, never
    /// the focal point, so it is the same file for as long as the photo is the same.
    /// </summary>
    public static string PreviewName(int width)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        var ladder = Ladder(width);
        var step = ladder.Find(w => w >= PreviewWidth);
        return Name(DerivativeFormat.Jpeg, step == 0 ? ladder[^1] : step);
    }

    /// <summary>The 2:3 region of a photo that a pin is cropped from: the largest there is, holding the focal point.</summary>
    public static CropBox PinCrop(int width, int height, short focalX, short focalY)
    {
        int cropWidth;
        int cropHeight;
        if ((long)width * PinHeight > (long)height * PinWidth)
        {
            // Wider than two by three: the whole height, and as much width as that height allows.
            cropHeight = height;
            cropWidth = Math.Max(1, (int)((long)height * PinWidth / PinHeight));
        }
        else
        {
            cropHeight = Math.Max(1, Math.Min(height, (int)((long)width * PinHeight / PinWidth)));
            cropWidth = width;
        }

        // Around the focal point, and then pushed back inside the photo: a subject at the very edge keeps the edge in view.
        return new CropBox(
            Offset(focalX, width, cropWidth),
            Offset(focalY, height, cropHeight),
            cropWidth,
            cropHeight);
    }

    /// <summary>What a file of <paramref name="format"/> is called: the extension alone says how it is read.</summary>
    public static string Extension(DerivativeFormat format) => format switch
    {
        DerivativeFormat.Jpeg => "jpg",
        DerivativeFormat.WebP => "webp",
        DerivativeFormat.Avif => "avif",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "No derivative is kept as this."),
    };

    /// <summary>What a file of <paramref name="format"/> is served as, which the store keeps with it.</summary>
    public static string ContentType(DerivativeFormat format) => format switch
    {
        DerivativeFormat.Jpeg => "image/jpeg",
        DerivativeFormat.WebP => "image/webp",
        DerivativeFormat.Avif => "image/avif",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "No derivative is kept as this."),
    };

    /// <summary>
    /// The widths a photo of <paramref name="width"/> pixels is sent at: every ladder width well below its own, then its own
    /// capped at <see cref="MaxWidth"/>. A rung within a twentieth of that top is left out, so a photo just above a rung is
    /// not kept twice at all but the same size.
    /// </summary>
    private static List<int> Ladder(int width)
    {
        var top = Math.Min(width, MaxWidth);
        var ladder = new List<int>(Widths.Length);
        foreach (var step in Widths)
        {
            if ((long)step * 20 <= (long)top * 19)
            {
                ladder.Add(step);
            }
        }

        ladder.Add(top);
        return ladder;
    }

    private static DerivativeVariant Pin(int width, int height, short focalX, short focalY)
    {
        var crop = PinCrop(width, height, focalX, focalY);

        // Shrunk to the pin's size when the region is larger, and left exactly as it is when it is smaller: a small photo is
        // a small pin, never a stretched one.
        var (pinWidth, pinHeight) = crop.Width >= PinWidth ? (PinWidth, PinHeight) : (crop.Width, crop.Height);
        return new DerivativeVariant(
            $"pin-{focalX.ToString(CultureInfo.InvariantCulture)}-{focalY.ToString(CultureInfo.InvariantCulture)}.{Extension(DerivativeFormat.Jpeg)}",
            DerivativeFormat.Jpeg,
            pinWidth,
            pinHeight,
            crop);
    }

    private static string Name(DerivativeFormat format, int width) =>
        $"w{width.ToString(CultureInfo.InvariantCulture)}.{Extension(format)}";

    /// <summary>How tall a photo is at <paramref name="to"/> pixels wide, rounded to the nearest pixel and never nothing.</summary>
    private static int Scaled(int height, int to, int from) =>
        Math.Max(1, (int)((((long)height * to) + (from / 2)) / from));

    /// <summary>Where a crop of <paramref name="length"/> starts so that the point at <paramref name="focal"/> thousandths is in it.</summary>
    private static int Offset(short focal, int size, int length) =>
        Math.Clamp((int)((long)focal * size / MediaLimits.FocalScale) - (length / 2), 0, size - length);

    /// <summary>
    /// <paramref name="bytes"/> in lower-case base 32, five bits a character. Its length is a multiple of five bytes, so
    /// nothing is left over and no padding is written.
    /// </summary>
    private static string Base32(ReadOnlySpan<byte> bytes)
    {
        var text = new char[bytes.Length * 8 / 5];
        var at = 0;
        for (var group = 0; group < bytes.Length; group += 5)
        {
            ulong block = 0;
            for (var i = 0; i < 5; i++)
            {
                block = (block << 8) | bytes[group + i];
            }

            for (var i = 7; i >= 0; i--)
            {
                text[at++] = Base32Alphabet[(int)((block >> (i * 5)) & 31)];
            }
        }

        return new string(text);
    }
}
