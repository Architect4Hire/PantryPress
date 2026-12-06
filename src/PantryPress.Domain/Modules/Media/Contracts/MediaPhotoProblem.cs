namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// What a blogger is told went wrong with a photo (PP6.6), on the wire as each name in kebab-case. Coarser than what is kept
/// for an operator on purpose: malware is never named beyond <see cref="Unsafe"/>, and nothing says anything about bytes or
/// limits but <see cref="TooLarge"/>, which the blogger can act on by sending a smaller photo.
/// </summary>
public enum MediaPhotoProblem
{
    /// <summary>Refused: this file isn't safe to use.</summary>
    Unsafe,

    /// <summary>Refused: the file couldn't be checked, so it was not used. Uploading it again is the way on.</summary>
    NotChecked,

    /// <summary>Refused: the file couldn't be opened as a photo.</summary>
    Unreadable,

    /// <summary>Refused: the photo has more pixels, or a longer side, than a photo may have.</summary>
    TooLarge,

    /// <summary>Ready, but it couldn't be prepared for readers. Uploading it again is the way on.</summary>
    NotPrepared,
}
