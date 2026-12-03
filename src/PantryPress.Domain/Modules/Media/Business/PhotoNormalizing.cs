using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>
/// The rules for reading an accepted original into its normalized copy (MED-001, MED-002; PP6.4), owner-approved: a photo of
/// at most <see cref="MediaLimits.MaxPhotoPixels"/> and <see cref="MediaLimits.MaxPhotoSide"/> is turned upright, brought into
/// sRGB, stripped of every piece of metadata - its location above all - and kept as a JPEG, or as a PNG when any of it is
/// transparent, so what readers are sent can keep that transparency (PP6.5). Pure: the image library is the normalizer's.
/// </summary>
internal static class PhotoNormalizing
{
    /// <summary>
    /// The JPEG quality a normalized copy is kept at: high, because every version readers are sent is made from it, and
    /// with full colour detail (4:4:4) for the same reason.
    /// </summary>
    public const int JpegQuality = 92;

    /// <summary>
    /// Whether a photo of <paramref name="width"/> by <paramref name="height"/> pixels, as its header says, may be read at all.
    /// Asked before a pixel is decoded.
    /// </summary>
    public static bool Fits(long width, long height) =>
        width >= 1 && height >= 1
        && width <= MediaLimits.MaxPhotoSide && height <= MediaLimits.MaxPhotoSide
        && width * height <= MediaLimits.MaxPhotoPixels;

    /// <summary>What a normalized copy is kept as: a PNG only when some of the photo is see-through, a JPEG otherwise.</summary>
    public static NormalizedFormat FormatFor(bool transparent) => transparent ? NormalizedFormat.Png : NormalizedFormat.Jpeg;

    /// <summary>
    /// Why reading came to a refusal, or null when it read: <paramref name="step"/> is null when no original was kept, so the
    /// photo can never be read. Every refusal is for good; a store that could not be reached never comes here.
    /// </summary>
    public static MediaNormalizeRefusal? Refusal(PhotoReadStep? step) => step switch
    {
        PhotoReadStep.Normalized => null,
        null => MediaNormalizeRefusal.OriginalMissing,
        PhotoReadStep.TooLarge => MediaNormalizeRefusal.TooLarge,
        _ => MediaNormalizeRefusal.Unreadable,
    };
}

/// <summary>Why an accepted photo was refused when it was read (PP6.4). For logs: the blogger is told the same either way.</summary>
internal enum MediaNormalizeRefusal
{
    /// <summary>Not a photo of its type that can be read.</summary>
    Unreadable,

    /// <summary>More pixels, or a longer side, than may be read.</summary>
    TooLarge,

    /// <summary>Its original is no longer kept, so it can never be read.</summary>
    OriginalMissing,
}

/// <summary>What a normalized copy is kept as (PP6.4). Its first bytes say which, so no column records it.</summary>
internal enum NormalizedFormat
{
    Jpeg,
    Png,
}
