namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// The photo reader could not read a photo for a reason of the host's, not the photo's (PP6.4): memory or temporary file ran
/// out, or this build lacks a reader the photo needs. Thrown by <see cref="MagickPhotoNormalizer"/> in place of refusing the
/// photo, so the outbox retries; a host that never can poisons the reading with the photo left accepted, never refused for
/// the host's fault. The outbox stores only its type.
/// </summary>
internal sealed class PhotoReaderUnavailableException : Exception
{
    public PhotoReaderUnavailableException()
        : base("The photo reader could not read the photo for a reason of its host's.")
    {
    }
}
