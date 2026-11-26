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
        RuleFor(r => r.Revision)
            .Must(revision => revision.Value != Guid.Empty)
            .WithMessage(PostRevisionMessages.ChooseAVersion);
        RuleFor(r => r.ExpectedVersion)
            .Must(SaveDraftRevisionRequestValidator.BeAVersion)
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
