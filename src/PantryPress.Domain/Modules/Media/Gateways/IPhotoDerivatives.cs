using PantryPress.Domain.Modules.Media.Business;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// Makes the files readers are sent from a photo's normalized copy (MED-002, RND-006; PP6.5), behind one interface so the
/// image library stays in one class. One photo is read at a time in a process, the same gate the copy itself was read
/// through (PP6.4), so a Worker's memory holds one photo's pixels however many deliveries ask at once.
/// </summary>
internal interface IPhotoDerivatives
{
    /// <summary>
    /// Makes each of <paramref name="wanted"/> from <paramref name="copy"/>, which is read to its end and is one of the two
    /// shapes a normalized copy is ever written in (<see cref="NormalizedHeader"/>). <paramref name="expected"/> is the size
    /// the photo is recorded at, which <paramref name="wanted"/> was planned from: a copy of any other size is refused rather
    /// than stretched to fit a plan that is not its own. The copy's own failures are answers, never exceptions; the host's own
    /// (<see cref="PhotoReaderUnavailableException"/>) throw, so they are retried.
    /// </summary>
    Task<PhotoRendering> RenderAsync(
        Stream copy,
        PhotoSize expected,
        IReadOnlyList<DerivativeVariant> wanted,
        CancellationToken cancellationToken);
}
