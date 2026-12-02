using FluentValidation;
using FluentValidation.Results;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Validation;

/// <summary>
/// A whole post as a create sends it (POST-004; PP5.6): every field at its own JSON path, so one answer names everything
/// that needs another look.
/// </summary>
internal sealed class PostContentValidator : AbstractValidator<PostContent>
{
    public PostContentValidator() =>
        RuleFor(c => c).Custom((content, context) => PostContentRules.Check(content, string.Empty, context.AddFailure));
}

/// <summary>
/// A save of a post's working copy: the version the caller read, so a save never lands on an edit it has not seen, and the
/// same rules a new post is held to, under <c>content.</c>.
/// </summary>
internal sealed class UpdatePostRequestValidator : AbstractValidator<UpdatePostRequest>
{
    public UpdatePostRequestValidator()
    {
        RuleFor(r => r.Version).Must(version => PostVersion.TryRead(version, out _)).WithMessage(PostMessages.Reload);
        RuleFor(r => r.Content)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage(PostMessages.ContentRequired)
            .Custom((content, context) => PostContentRules.Check(content!, "content.", context.AddFailure));
    }
}

/// <summary>
/// A put-back (PP5.21): the address it asks for, held to exactly the shape and the reserved words a save's is, and never
/// both an address and a request for a new one.
/// </summary>
internal sealed class RestorePostRequestValidator : AbstractValidator<RestorePostRequest>
{
    public RestorePostRequestValidator() =>
        RuleFor(r => r).Custom((request, context) =>
        {
            if (request.Slug is not null && request.DeriveSlug is true)
            {
                context.AddFailure(new ValidationFailure(PostMessages.SlugField, PostMessages.PutBackAddressTwice));
                return;
            }

            PostContentRules.CheckSlug(request.Slug, PostMessages.SlugField, context.AddFailure);
        });
}

/// <summary>A page of a site's posts: a size inside the contract's ceiling, a cursor this server made, and a real status.</summary>
internal sealed class ListPostsQueryValidator : AbstractValidator<ListPostsQuery>
{
    public ListPostsQueryValidator()
    {
        RuleFor(q => q.Limit)
            .InclusiveBetween(1, PostLimits.MaxPostPageSize)
            .When(q => q.Limit is not null)
            .WithMessage(PostMessages.PageSize);
        RuleFor(q => q.Search)
            .Cascade(CascadeMode.Stop)
            .Must(PostMessages.BeReadable)
            .WithMessage(PostMessages.SearchUnreadable)
            .Must(search => (PostListFilter.NormalizeSearch(search)?.Length ?? 0) <= PostLimits.MaxSearchLength)
            .WithMessage(PostMessages.SearchTooLong)
            .When(q => q.Search is not null);
        RuleFor(q => q.Status)
            .IsInEnum()
            .When(q => q.Status is not null)
            .WithMessage(PostMessages.StatusUnknown);
        RuleFor(q => q.Review)
            .IsInEnum()
            .When(q => q.Review is not null)
            .WithMessage(PostMessages.ReviewUnknown);

        // Read after the search and the status, because the cursor is bound to the list they make: a cursor refused for
        // naming a different list would otherwise be the only thing a caller heard about a search that was itself refused.
        RuleFor(q => q.Cursor)
            .Must((query, cursor) => PostListCursor.TryRead(cursor, PostListFilter.From(query), out _))
            .When(q => q.Cursor is not null && Asks(q))
            .WithMessage(PostMessages.StartAgain);
    }

    // Whether the rest of the query is one a list could be made from, so a cursor is only ever read against a filter the
    // caller will actually get. Whose posts the caller may see is not part of the filter: it comes from their role, which
    // a cursor neither carries nor could be believed about (SITE-010).
    private static bool Asks(ListPostsQuery query) =>
        PostMessages.BeReadable(query.Search)
        && (PostListFilter.NormalizeSearch(query.Search)?.Length ?? 0) <= PostLimits.MaxSearchLength
        && (query.Status is null || Enum.IsDefined(query.Status.Value))
        && (query.Review is null || Enum.IsDefined(query.Review.Value));
}

/// <summary>A page of the people a post may be by: a size inside the contract's ceiling, and a cursor this server made.</summary>
internal sealed class ListPostAuthorsQueryValidator : AbstractValidator<ListPostAuthorsQuery>
{
    public ListPostAuthorsQueryValidator()
    {
        RuleFor(q => q.Limit)
            .InclusiveBetween(1, PostLimits.MaxAuthorPageSize)
            .When(q => q.Limit is not null)
            .WithMessage(PostMessages.AuthorPageSize);
        RuleFor(q => q.Cursor)
            .Must(cursor => PostAuthorCursor.TryRead(cursor, out _))
            .When(q => q.Cursor is not null)
            .WithMessage(PostMessages.StartAgain);
    }
}

/// <summary>
/// Every rule a post's fields are held to, at a JSON path under <paramref name="prefix"/> (PP5.6). One place, so a create
/// and a save refuse the same things with the same sentences, and the OpenAPI document has one list to describe.
/// <para>
/// The body is read here against the block schema (PP5.2) for its messages and the document is discarded; the facade reads
/// it once more and keeps what it returns, because only the canonical form of what the reader returned is ever stored.
/// Both reads are pure.
/// </para>
/// </summary>
internal static class PostContentRules
{
    /// <summary>
    /// The one rule for an address a caller <b>sent</b>, wherever it was sent from - a create, a save, or a put-back
    /// (PP5.21) - so all three refuse the same addresses with the same sentences. None is no address asked for, which is
    /// each caller's own to make sense of. Pure.
    /// </summary>
    public static void CheckSlug(string? slug, string path, Action<ValidationFailure> addFailure)
    {
        ArgumentNullException.ThrowIfNull(addFailure);
        if (slug is null)
        {
            return;
        }

        // The shape is checked before anything else is done with the address, and the shape is what checks for ASCII,
        // so no look-alike letter is ever folded into a real one (PP2.8's lesson, PP5.3's column).
        if (!PostSlugs.IsWellFormed(slug))
        {
            addFailure(new ValidationFailure(path, PostSlugs.InvalidMessage));
        }
        else if (PostSlugs.IsReserved(slug))
        {
            addFailure(new ValidationFailure(path, PostSlugs.ReservedMessage));
        }
    }

    public static void Check(PostContent content, string prefix, Action<ValidationFailure> addFailure)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(addFailure);

        Text(
            content.Title,
            prefix + PostMessages.TitleField,
            required: true,
            PostLimits.MaxTitleLength,
            PostMessages.TitleRequired,
            PostMessages.TitleTooLong);
        Text(
            content.Excerpt,
            prefix + "excerpt",
            required: false,
            PostLimits.MaxExcerptLength,
            PostMessages.ExcerptBlank,
            PostMessages.ExcerptTooLong);
        Text(
            content.SeoTitle,
            prefix + "seoTitle",
            required: false,
            PostLimits.MaxSeoTitleLength,
            PostMessages.ExcerptBlank,
            PostMessages.SeoTitleTooLong);
        Text(
            content.MetaDescription,
            prefix + "metaDescription",
            required: false,
            PostLimits.MaxMetaDescriptionLength,
            PostMessages.ExcerptBlank,
            PostMessages.MetaDescriptionTooLong);

        CheckSlug(content.Slug, prefix + PostMessages.SlugField, addFailure);
        CanonicalUrl(content.CanonicalUrl, prefix + "canonicalUrl");
        Image(content.FeaturedImage, prefix + PostImages.FeaturedField);
        Image(content.PinnableImage, prefix + PostImages.PinnableField);
        Author(content.AuthorId, prefix + PostMessages.AuthorField);
        Terms(content.CategoryIds, prefix + PostMessages.CategoryField, PostLimits.MaxCategoriesPerPost, PostMessages.TooManyCategories, PostMessages.CategoryTwice);
        Terms(content.TagIds, prefix + PostMessages.TagField, PostLimits.MaxTagsPerPost, PostMessages.TooManyTags, PostMessages.TagTwice);

        if (content.Body is null)
        {
            Fail(prefix + PostMessages.BodyField, BlockDocumentReader.NoContent);
        }
        else
        {
            BlockDocumentInputValidator.Check(content.Body, prefix + PostMessages.BodyField + ".", addFailure);
        }

        void Fail(string path, string message) => addFailure(new ValidationFailure(path, message));

        void Text(string? value, string path, bool required, int max, string blank, string tooLong)
        {
            if (value is null)
            {
                if (required)
                {
                    Fail(path, blank);
                }

                return;
            }

            if (!PostMessages.BeWritten(value))
            {
                Fail(path, blank);
            }
            else if (value.Length > max)
            {
                Fail(path, tooLong);
            }
            else if (!PostMessages.BeReadable(value))
            {
                Fail(path, PostMessages.Unreadable);
            }
        }

        void CanonicalUrl(string? url, string path)
        {
            if (url is null)
            {
                return;
            }

            if (url.Length > PostLimits.MaxCanonicalUrlLength)
            {
                Fail(path, PostMessages.CanonicalUrlTooLong);
            }
            else if (!PostMessages.BeACanonicalUrl(url))
            {
                Fail(path, PostMessages.CanonicalUrlInvalid);
            }
        }

        // A featured or pinnable image (PP6.1b) is held to a body photo's rules: an id, which an empty one is not - the same
        // sentence a photo the blog may not use hears, so it says nothing more - and words on one line, up to 500 characters.
        // Whether the photo is the blog's own is the facade's to ask (PP6.1a).
        void Image(PostImageInput? image, string path)
        {
            if (image is null)
            {
                return;
            }

            if (image.MediaId is not { } id || id == Guid.Empty)
            {
                Fail(path + ".mediaId", PostMessages.UnknownPhoto);
            }

            if (image.Alt is not { } alt)
            {
                return;
            }

            if (!BlockText.IsWellFormed(alt))
            {
                Fail(path + ".alt", BlockDocumentReader.AltBroken);
            }
            else if (alt.Length > BlockDocumentLimits.MaxAltLength)
            {
                Fail(path + ".alt", BlockDocumentReader.AltTooLong);
            }
        }

        void Author(Guid? author, string path)
        {
            // Nobody's id, which no member has: refused here so it never reaches the membership question.
            if (author == Guid.Empty)
            {
                Fail(path, PostMessages.UnknownAuthor);
            }
        }

        void Terms(IReadOnlyList<Guid?>? ids, string path, int max, string tooMany, string twice)
        {
            if (ids is null or { Count: 0 })
            {
                return;
            }

            if (ids.Count > max)
            {
                Fail(path, tooMany);
                return;
            }

            var seen = new HashSet<Guid>();
            for (var i = 0; i < ids.Count; i++)
            {
                if (ids[i] is not { } id || id == Guid.Empty)
                {
                    // An id left out of the list, or nobody's: one answer, the same an unknown word gets.
                    Fail($"{path}[{i}]", path.EndsWith(PostMessages.TagField, StringComparison.Ordinal)
                        ? PostMessages.UnknownTag
                        : PostMessages.UnknownCategory);
                }
                else if (!seen.Add(id))
                {
                    Fail($"{path}[{i}]", twice);
                }
            }
        }
    }
}
