using System.Globalization;
using FluentValidation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Validation;

/// <summary>A page of a site's categories or tags: a size inside the contract's ceiling, and a cursor this server made.</summary>
internal sealed class ListPostTermsRequestValidator : AbstractValidator<ListPostTermsRequest>
{
    public ListPostTermsRequestValidator()
    {
        RuleFor(r => r.Limit)
            .InclusiveBetween(1, PostTermCursor.MaxLimit)
            .When(r => r.Limit is not null)
            .WithMessage(PostTermMessages.PageSize);
        RuleFor(r => r.Cursor)
            .Must(cursor => PostTermCursor.TryRead(cursor, out _))
            .When(r => r.Cursor is not null)
            .WithMessage(PostTermMessages.StartAgain);
    }
}

/// <summary>A new category or tag: a name, and an address if the caller chose one rather than leaving it to be derived.</summary>
internal sealed class CreatePostTermRequestValidator : AbstractValidator<CreatePostTermRequest>
{
    public CreatePostTermRequestValidator()
    {
        RuleFor(r => r.Name).Must(PostTermMessages.BeWritten).WithMessage(PostTermMessages.NameRequired);
        RuleFor(r => r.Name).Must(PostTermMessages.BeShortEnough).When(r => PostTermMessages.BeWritten(r.Name))
            .WithMessage(PostTermMessages.NameTooLong);
        RuleFor(r => r.Name).Must(PostTermMessages.BeReadable).When(r => r.Name is not null)
            .WithMessage(PostTermMessages.Unreadable);

        RuleFor(r => r.Slug).Must(PostTermSlugs.IsWellFormed).When(r => r.Slug is not null)
            .WithMessage(PostTermSlugs.InvalidMessage);

        RuleFor(r => r.Description).Must(PostTermMessages.BeWritten).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.DescriptionBlank);
        RuleFor(r => r.Description).Must(PostTermMessages.BeADescription).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.DescriptionTooLong);
        RuleFor(r => r.Description).Must(PostTermMessages.BeReadable).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.Unreadable);
    }
}

/// <summary>
/// A change to a category or tag: the version the caller read, so a change never saves over an edit it has not seen, and
/// the same rules a new one is held to.
/// </summary>
internal sealed class UpdatePostTermRequestValidator : AbstractValidator<UpdatePostTermRequest>
{
    public UpdatePostTermRequestValidator()
    {
        RuleFor(r => r.Version).Must(version => PostVersion.TryRead(version, out _)).WithMessage(PostTermMessages.Reload);

        RuleFor(r => r.Name).Must(PostTermMessages.BeWritten).WithMessage(PostTermMessages.NameRequired);
        RuleFor(r => r.Name).Must(PostTermMessages.BeShortEnough).When(r => PostTermMessages.BeWritten(r.Name))
            .WithMessage(PostTermMessages.NameTooLong);
        RuleFor(r => r.Name).Must(PostTermMessages.BeReadable).When(r => r.Name is not null)
            .WithMessage(PostTermMessages.Unreadable);

        RuleFor(r => r.Slug).Must(PostTermSlugs.IsWellFormed).When(r => r.Slug is not null)
            .WithMessage(PostTermSlugs.InvalidMessage);

        RuleFor(r => r.Description).Must(PostTermMessages.BeWritten).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.DescriptionBlank);
        RuleFor(r => r.Description).Must(PostTermMessages.BeADescription).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.DescriptionTooLong);
        RuleFor(r => r.Description).Must(PostTermMessages.BeReadable).When(r => r.Description is not null)
            .WithMessage(PostTermMessages.Unreadable);
    }
}

/// <summary>Which suggested categories to add: addresses from the offer, each once, a screenful at a time.</summary>
internal sealed class AddSuggestedCategoriesRequestValidator : AbstractValidator<AddSuggestedCategoriesRequest>
{
    public AddSuggestedCategoriesRequestValidator()
    {
        RuleFor(r => r.Slugs).Must(slugs => slugs is { Count: > 0 }).WithMessage(PostTermMessages.ChooseACategory);
        RuleFor(r => r.Slugs)
            .Must(slugs => slugs!.Count <= PostTermMessages.MaxSuggestionsAtOnce)
            .When(r => r.Slugs is { Count: > 0 })
            .WithMessage(PostTermMessages.TooManyCategories);
        RuleFor(r => r.Slugs)
            .Must(slugs => slugs!.All(PostTermSlugs.IsWellFormed))
            .When(r => r.Slugs is { Count: > 0 })
            .WithMessage(PostTermMessages.ChooseFromTheList);
        RuleFor(r => r.Slugs)
            .Must(slugs => slugs!.Distinct(StringComparer.Ordinal).Count() == slugs!.Count)
            .When(r => r.Slugs is { Count: > 0 })
            .WithMessage(PostTermMessages.ChooseEachOnce);
    }
}

/// <summary>
/// The plain-language messages a blogger reads when one of these requests is refused, and the rules behind them. Nothing
/// here trims or repairs: a name is stored exactly as it was written (RCP-002's rule, kept for posts).
/// </summary>
internal static class PostTermMessages
{
    /// <inheritdoc cref="PostTermLimits.MaxSuggestionsAtOnce"/>
    public const int MaxSuggestionsAtOnce = PostTermLimits.MaxSuggestionsAtOnce;

    public const string NameRequired = "Give this a name.";

    public static readonly string NameTooLong =
        $"Use a name of at most {PostTermLimits.MaxNameLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public const string Unreadable = "Take out the line breaks and control characters.";

    public const string DescriptionBlank = "Write a few words here, or leave it out.";

    public static readonly string DescriptionTooLong =
        $"Use at most {PostTermLimits.MaxDescriptionLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public static readonly string PageSize =
        $"Ask for 1 to {PostTermCursor.MaxLimit.ToString("N0", CultureInfo.InvariantCulture)} at a time.";

    public const string StartAgain = "Start the list again.";

    public const string Reload = "Reload it and try again.";

    /// <summary>The field an add's refusals are reported against, as the request's JSON names it.</summary>
    public const string SlugsField = "slugs";

    public const string ChooseACategory = "Choose at least one category.";

    public static readonly string TooManyCategories =
        $"Choose at most {MaxSuggestionsAtOnce.ToString("N0", CultureInfo.InvariantCulture)} categories at a time.";

    public const string ChooseFromTheList = "Choose categories from the suggested list.";

    public const string ChooseEachOnce = "Choose each category once.";

    /// <summary>Something was written: not missing, and not white space alone, which the table refuses too.</summary>
    public static bool BeWritten(string? value) => !string.IsNullOrWhiteSpace(value);

    public static bool BeShortEnough(string? value) => value is null || value.Length <= PostTermLimits.MaxNameLength;

    public static bool BeADescription(string? value) => value is null || value.Length <= PostTermLimits.MaxDescriptionLength;

    /// <summary>Well-formed UTF-16 on one line (<see cref="BlockText"/>): half a surrogate pair is never stored.</summary>
    public static bool BeReadable(string? value) => value is null || BlockText.IsWellFormed(value);
}
