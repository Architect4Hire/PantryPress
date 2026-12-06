namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// The sizes of a photo's fields (MED-003; PP6.1). The columns are sized by these, so text past one is refused, never cut
/// short; the validators answer first, in plain language (PP6.2, PP6.6).
/// </summary>
public static class MediaLimits
{
    /// <summary>
    /// How large an uploaded photo may be (MED-001; PP6.2): twenty mebibytes. A phone's photo is 3 to 12 MB and a HEIC one
    /// less; this leaves room for a large PNG. The hosts' body ceiling for the upload route is a mebibyte more
    /// (<c>RequestLimits.PhotoUploadBodyBytes</c>, a test holds the two together), so a body that turns out larger than
    /// declared - or declared none - is found here, by the byte that is one too many, and answered in plain words, before
    /// the server, which reads a little ahead of what it hands on, could reach its own ceiling.
    /// </summary>
    public const long MaxUploadBytes = 20 * 1024 * 1024;

    /// <summary>
    /// How many pixels a photo may have to be used (MED-001; PP6.4, owner-approved): fifty million, which takes a 48-megapixel
    /// phone's full-size photo. Larger is refused for good from its header, before a pixel of it is decoded, because the
    /// memory reading a photo takes grows with its pixels, not its bytes: a small file can claim billions of them.
    /// </summary>
    public const long MaxPhotoPixels = 50_000_000;

    /// <summary>
    /// How large a normalized copy may be for what readers are sent to be made from it (PP6.5): sixty-four mebibytes, which
    /// is its own limit and not <see cref="MaxUploadBytes"/> - a copy is not the original and can be larger than it. Every
    /// JPEG copy fits well inside it, even a fifty-megapixel one at the quality copies are kept at; a PNG copy, which is
    /// lossless and is written when any pixel is see-through, can pass it for a very large transparent photo, and such a
    /// photo gets no files until an operator sees to it. Measured: the whole set of files from a fifty-megapixel copy peaks
    /// at 122 MiB in a 512 MiB container, so a copy at this limit leaves the Worker a wide margin.
    /// </summary>
    public const long MaxNormalizedBytes = 64 * 1024 * 1024;

    /// <summary>
    /// How long either side of a photo may be, in pixels (PP6.4): twenty thousand, past a phone's panorama. A strip of fewer
    /// pixels than <see cref="MaxPhotoPixels"/> may still be too long to make anything readers are sent from it.
    /// </summary>
    public const int MaxPhotoSide = 20_000;

    /// <summary>The file's name as the blogger uploaded it.</summary>
    public const int MaxFileNameLength = 255;

    /// <summary>
    /// The same ceiling the words a post gives a photo have, so a photo's own words always fit where a post offers them (a
    /// test holds the two together, because neither module names the other's limits).
    /// </summary>
    public const int MaxAltTextLength = 500;

    public const int MaxCaptionLength = 500;

    public const int MaxCreditLength = 200;

    /// <summary>
    /// A focal point is a whole number of thousandths across and down, so a crop made from it is always the same crop: no
    /// floating-point value is stored or sent.
    /// </summary>
    public const short FocalScale = 1000;

    /// <summary>Where the focal point is until the blogger moves it: the middle.</summary>
    public const short CenterFocal = FocalScale / 2;

    /// <summary>How many photos a page of the library holds when the caller does not say (PP6.6).</summary>
    public const int DefaultPhotoPageSize = 50;

    /// <summary>How many photos a page of the library may hold at most (api-contract.md: <c>limit</c> up to 100).</summary>
    public const int MaxPhotoPageSize = 100;
}
