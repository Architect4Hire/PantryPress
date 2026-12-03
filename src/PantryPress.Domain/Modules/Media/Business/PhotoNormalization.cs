namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>What reading a photo came to (PP6.4).</summary>
internal enum PhotoReadStep
{
    /// <summary>Read; <see cref="PhotoNormalization.Content"/> holds the normalized copy.</summary>
    Normalized,

    /// <summary>Not a photo of its type that can be read: damaged, cut short, or something else under its first bytes.</summary>
    Unreadable,

    /// <summary>More pixels, or a longer side, than may be read (<see cref="PhotoNormalizing.Fits"/>).</summary>
    TooLarge,
}

/// <summary>
/// A photo read, or why not. <see cref="Content"/>, <see cref="Size"/>, and <see cref="Format"/> are set exactly when it was
/// <see cref="PhotoReadStep.Normalized"/>.
/// </summary>
internal sealed record PhotoNormalization(
    PhotoReadStep Step,
    byte[]? Content = null,
    PhotoSize? Size = null,
    NormalizedFormat? Format = null)
{
    public static PhotoNormalization Unreadable { get; } = new(PhotoReadStep.Unreadable);

    public static PhotoNormalization TooLarge { get; } = new(PhotoReadStep.TooLarge);

}
