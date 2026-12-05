namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>What a public derivative is kept as (MED-002; PP6.5). Each value's extension is part of a public address, so none ever changes.</summary>
internal enum DerivativeFormat
{
    /// <summary>The fallback every browser reads, and the one Pinterest fetches.</summary>
    Jpeg,

    /// <summary>Smaller than the JPEG everywhere it is read, which is everywhere that matters.</summary>
    WebP,

    /// <summary>Smaller again, and read by every current browser.</summary>
    Avif,
}

/// <summary>
/// The part of a photo a crop keeps, in pixels of the photo as it is seen (PP6.5). Whole numbers throughout, so the same
/// photo and the same focal point always name the same region.
/// </summary>
internal readonly record struct CropBox(int Left, int Top, int Width, int Height);

/// <summary>
/// One file readers may be sent: its name within the photo's folder, what it is kept as, how large it is, and the region of
/// the photo it is made from - none for a whole-photo width, the pin's 2:3 region for the pin (PP6.5).
/// <para>
/// The name is a public address, so it says everything the file is made from: a width's name is its width, and the pin's is
/// the focal point it was cropped around, because a focal point moves and the crop must not be mistaken for the old one
/// (PP6.1's hand-off).
/// </para>
/// </summary>
internal sealed record DerivativeVariant(string Name, DerivativeFormat Format, int Width, int Height, CropBox? Crop);
