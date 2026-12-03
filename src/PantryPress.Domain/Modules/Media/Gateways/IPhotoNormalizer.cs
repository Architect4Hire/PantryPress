using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Reads photos (MED-001, MED-002; PP6.4): the image library behind a typed interface, so none of its types leave the
/// gateway (external.md). It decodes only once the scan has passed a file, and only as the type its first bytes were found to
/// be at upload (<see cref="MediaSniffer"/>), never a type it guesses. What it may read, and how large, is
/// <see cref="PhotoNormalizing"/>'s.
/// </summary>
internal interface IPhotoNormalizer
{
    /// <summary>
    /// Reads <paramref name="original"/> as <paramref name="type"/> into its normalized copy: the first frame alone, upright,
    /// in sRGB, with no metadata, as <see cref="PhotoNormalizing.FormatFor"/> says. A photo that cannot be read, or claims
    /// more pixels than may be read, says so rather than throwing; the store's own failure while reading
    /// <paramref name="original"/> leaves as it was thrown.
    /// </summary>
    Task<PhotoNormalization> NormalizeAsync(Stream original, MediaType type, CancellationToken cancellationToken);
}
