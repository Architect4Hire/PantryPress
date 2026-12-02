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
}
