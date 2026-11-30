using System.Globalization;
using FluentValidation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Validation;

/// <summary>
/// What a save of the working copy needs beyond the post itself (PP5.4): the version the caller read, so a save never
/// freezes edits it has not seen.
/// </summary>
internal sealed class SaveDraftRevisionRequestValidator : AbstractValidator<SaveDraftRevisionRequest>
{
    public SaveDraftRevisionRequestValidator()
    {
        RuleFor(r => r.PostId).Must(BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.ExpectedVersion).Must(BeAVersion).WithMessage(PostRevisionMessages.Reload);
    }

    internal static bool BeAPost(PostId post) => post.Value != Guid.Empty;

    internal static bool BeAVersion(byte[]? version) => version is { Length: PostRevisionRules.VersionLength };
}

/// <summary>A page of history: a size inside the contract's ceiling, and a cursor this server made (api-contract.md).</summary>
internal sealed class ListPostRevisionsRequestValidator : AbstractValidator<ListPostRevisionsRequest>
{
    public ListPostRevisionsRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.Limit)
            .InclusiveBetween(1, PostRevisionCursor.MaxLimit)
            .When(r => r.Limit is not null)
            .WithMessage(
                $"Ask for 1 to {PostRevisionCursor.MaxLimit.ToString("N0", CultureInfo.InvariantCulture)} versions at a time.");
        RuleFor(r => r.Cursor)
            .Must(cursor => PostRevisionCursor.TryRead(cursor, out _))
            .When(r => r.Cursor is not null)
            .WithMessage("Start the list again.");
    }
}

/// <summary>A comparison: a post, and two sides each either one of its revisions or the working copy (a null id).</summary>
internal sealed class ComparePostRevisionsRequestValidator : AbstractValidator<ComparePostRevisionsRequest>
{
    public ComparePostRevisionsRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.From).Must(BeARevisionOrTheWorkingCopy).WithMessage(PostRevisionMessages.ChooseAVersion);
        RuleFor(r => r.To).Must(BeARevisionOrTheWorkingCopy).WithMessage(PostRevisionMessages.ChooseAVersion);
    }

    private static bool BeARevisionOrTheWorkingCopy(PostRevisionId? revision) => revision is null || revision.Value.Value != Guid.Empty;
}

/// <summary>A restore: the post, the revision to put back, and the version the caller read.</summary>
internal sealed class RestorePostRevisionRequestValidator : AbstractValidator<RestorePostRevisionRequest>
{
    public RestorePostRevisionRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        // Named as the route names it, since that is where a caller sent it.
        RuleFor(r => r.Revision)
            .Must(revision => revision.Value != Guid.Empty)
            .OverridePropertyName("revisionId")
            .WithMessage(PostRevisionMessages.ChooseAVersion);
        // The version as a post answers with it, in its one spelling (PostVersion), so the wire field and the field this
        // checks have one name (PP5.4's hand-off).
        RuleFor(r => r.Version)
            .Must(version => PostVersion.TryRead(version, out _))
            .WithMessage(PostRevisionMessages.Reload);
    }
}

/// <summary>The plain-language messages a blogger reads when one of these requests is refused.</summary>
internal static class PostRevisionMessages
{
    public const string ChooseAPost = "Choose a post.";

    public const string ChooseAVersion = "Choose a version of the post.";

    public const string Reload = "Reload the post and try again.";
}

/// <summary>
/// A post set for later (PP5.16): a post, its version exactly as it was read, and a local date and time in their one shape.
/// Whether the time has passed is the facade's to say, since only it knows the site's zone and the time now.
/// </summary>
internal sealed class SchedulePostRequestValidator : AbstractValidator<SchedulePostRequest>
{
    public SchedulePostRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.Version)
            .Must(version => PostVersion.TryRead(version, out _))
            .WithMessage(PostRevisionMessages.Reload);
        RuleFor(r => r.Date)
            .Must(date => PostScheduling.TryReadDate(date, out _))
            .WithMessage(PostScheduling.DateInvalid);
        RuleFor(r => r.Time)
            .Must(time => PostScheduling.TryReadTime(time, out _))
            .WithMessage(PostScheduling.TimeInvalid);
    }
}

/// <summary>A publish or a take-down (PP5.14): a post, and its version exactly as it was read.</summary>
internal sealed class PostPublishingRequestValidator : AbstractValidator<PostPublishingRequest>
{
    public PostPublishingRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.Version)
            .Must(version => PostVersion.TryRead(version, out _))
            .WithMessage(PostRevisionMessages.Reload);
    }
}

internal sealed class ReturnPostRequestValidator : AbstractValidator<ReturnPostRequest>
{
    public ReturnPostRequestValidator()
    {
        RuleFor(r => r.PostId).Must(SaveDraftRevisionRequestValidator.BeAPost).WithMessage(PostRevisionMessages.ChooseAPost);
        RuleFor(r => r.Version)
            .Must(version => PostVersion.TryRead(version, out _))
            .WithMessage(PostRevisionMessages.Reload);
        RuleFor(r => r.Note)
            .Cascade(CascadeMode.Stop)
            .Must(note => note!.Length <= PostLimits.MaxReviewNoteLength)
            .WithMessage(PostMessages.ReviewNoteTooLong)
            .Must(note => PostReview.IsReadableNote(note!))
            .WithMessage(PostMessages.ReviewNoteUnreadable)
            .When(r => r.Note is not null);
    }
}
