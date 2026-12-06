using FluentValidation;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Validation;

/// <summary>A page of the library (PP6.6): a size inside the contract's ceiling, a status that is one, and a cursor this list wrote.</summary>
internal sealed class ListMediaQueryValidator : AbstractValidator<ListMediaQuery>
{
    public ListMediaQueryValidator()
    {
        RuleFor(q => q.Limit)
            .InclusiveBetween(1, MediaLimits.MaxPhotoPageSize)
            .When(q => q.Limit is not null)
            .WithMessage($"Ask for 1 to {MediaLimits.MaxPhotoPageSize} photos at a time.");
        RuleFor(q => q.Status)
            .Must(MediaListFilter.IsStatus)
            .WithMessage("Choose staged, accepted, ready, or rejected.");

        // Read after the status, because the cursor is bound to the list it makes.
        RuleFor(q => q.Cursor)
            .Must((query, cursor) => MediaListCursor.TryRead(cursor, MediaListFilter.From(query), out _))
            .When(q => q.Cursor is not null && MediaListFilter.IsStatus(q.Status))
            .WithMessage("This list has changed since that page. Start again from the first page.");
    }
}

/// <summary>
/// A photo's words and focal point (MED-003; PP6.6): every word the table would refuse is answered here first, in plain words,
/// at its own field, and nothing is trimmed - a word is kept exactly or refused.
/// </summary>
internal sealed class UpdateMediaPhotoRequestValidator : AbstractValidator<UpdateMediaPhotoRequest>
{
    public UpdateMediaPhotoRequestValidator()
    {
        RuleFor(r => r.Version)
            .Must(version => MediaVersion.TryRead(version, out _))
            .WithMessage("Send the version the photo was read at. Reload it and try again.");
        Words(r => r.AltText, MediaLimits.MaxAltTextLength, "alt text");
        Words(r => r.Caption, MediaLimits.MaxCaptionLength, "caption");
        Words(r => r.Credit, MediaLimits.MaxCreditLength, "credit");
        Focal(r => r.FocalX);
        Focal(r => r.FocalY);
    }

    public static string Message(MediaWordsProblem problem, string what, int maxLength) => problem switch
    {
        MediaWordsProblem.Blank => $"Write the {what}, or leave it empty.",
        MediaWordsProblem.TooLong => $"Keep the {what} to {maxLength} characters or fewer.",
        MediaWordsProblem.Unreadable => $"The {what} has a character we can't keep. Take it out and try again.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    private void Words(System.Linq.Expressions.Expression<Func<UpdateMediaPhotoRequest, string?>> field, int maxLength, string what) =>
        RuleFor(field).Custom((words, context) =>
        {
            if (MediaPhotoRules.Check(words, maxLength) is { } problem)
            {
                context.AddFailure(Message(problem, what, maxLength));
            }
        });

    private void Focal(System.Linq.Expressions.Expression<Func<UpdateMediaPhotoRequest, int?>> field) =>
        RuleFor(field)
            .NotNull()
            .WithMessage("Send where the photo's subject is.")
            .InclusiveBetween(0, MediaLimits.FocalScale)
            .WithMessage($"A focal point is 0 to {MediaLimits.FocalScale} across and down.");
}
