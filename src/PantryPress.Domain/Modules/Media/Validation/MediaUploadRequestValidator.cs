using FluentValidation;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Validation;

/// <summary>
/// An upload's name (PP6.2), checked before a byte of the file is read: so every name the table would refuse is answered here,
/// in plain words, at <c>fileName</c>, and the upload stores nothing.
/// </summary>
internal sealed class MediaUploadRequestValidator : AbstractValidator<MediaUploadRequest>
{
    public MediaUploadRequestValidator()
    {
        RuleFor(r => r.FileName).Custom((name, context) =>
        {
            if (MediaFileNames.Check(name) is { } problem)
            {
                context.AddFailure(Message(problem));
            }
        });
    }

    public static string Message(MediaFileNameProblem problem) => problem switch
    {
        MediaFileNameProblem.Missing => "Give the photo's file name.",
        MediaFileNameProblem.TooLong =>
            $"That file name is too long. Rename the photo to {MediaLimits.MaxFileNameLength} characters or fewer, then upload it again.",
        MediaFileNameProblem.Path => "Send the photo's file name on its own, without the folder it's in.",
        MediaFileNameProblem.Unreadable or MediaFileNameProblem.HiddenCharacter =>
            "That file name has a character we can't keep. Rename the photo, then upload it again.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}
