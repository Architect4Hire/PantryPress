using System.Globalization;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The plain-language messages a blogger reads when a post's save or list is refused, and the rules behind them (PP5.6).
/// Nothing here trims or repairs: a post's words are stored exactly as they were written (RCP-002's rule, kept for posts).
/// Here rather than in <c>Validation/</c> because the rules that name words by id are Business's, and both sides must
/// refuse with the same sentence.
/// </summary>
internal static class PostMessages
{
    /// <summary>The request fields refusals are reported against, as the request's JSON names them.</summary>
    public const string TitleField = "title";

    public const string SlugField = "slug";

    public const string BodyField = "body";

    public const string AuthorField = "authorId";

    public const string ExcerptField = "excerpt";

    public const string SeoTitleField = "seoTitle";

    public const string MetaDescriptionField = "metaDescription";

    public const string CategoryField = "categoryIds";

    public const string TagField = "tagIds";

    public const string TitleRequired = "Give this post a title.";

    public static readonly string TitleTooLong =
        $"Use a title of at most {PostLimits.MaxTitleLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public const string Unreadable = "Take out the line breaks and control characters.";

    public const string ExcerptBlank = "Write a few words here, or leave it out.";

    public static readonly string ExcerptTooLong =
        $"Use a summary of at most {PostLimits.MaxExcerptLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public static readonly string SeoTitleTooLong =
        $"Use a search title of at most {PostLimits.MaxSeoTitleLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public static readonly string MetaDescriptionTooLong =
        $"Use a description of at most {PostLimits.MaxMetaDescriptionLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public const string CanonicalUrlInvalid =
        "Give a web address starting https:// or http://, or leave this out to use this post's own address.";

    public static readonly string CanonicalUrlTooLong =
        $"Keep the address to {PostLimits.MaxCanonicalUrlLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public const string ContentRequired = "Send the post.";

    public const string Reload = "Reload the post and try again.";

    public const string StartAgain = "Start the list again.";

    public static readonly string PageSize =
        $"Ask for 1 to {PostLimits.MaxPostPageSize.ToString("N0", CultureInfo.InvariantCulture)} posts at a time.";

    /// <summary>A page of the people a post may be by, of a size no page has (PP5.19).</summary>
    public static readonly string AuthorPageSize =
        $"Ask for 1 to {PostLimits.MaxAuthorPageSize.ToString("N0", CultureInfo.InvariantCulture)} people at a time.";

    public const string SearchUnreadable = "This search has a character we can't use. Retype it and try again.";

    public static readonly string SearchTooLong =
        $"Search for up to {PostLimits.MaxSearchLength.ToString("N0", CultureInfo.InvariantCulture)} characters.";

    public const string StatusUnknown = "Ask for drafts, scheduled, publishing, published, or unpublished posts.";

    /// <summary>A review state the list does not know (PP5.17).</summary>
    public const string ReviewUnknown = "Ask for posts with no review, posts submitted for review, or posts returned.";

    /// <summary>A reviewer's note past its ceiling (PP5.17).</summary>
    public static readonly string ReviewNoteTooLong =
        $"Keep the note to {PostLimits.MaxReviewNoteLength.ToString(System.Globalization.CultureInfo.InvariantCulture)} characters or fewer.";

    /// <summary>A reviewer's note that is not text we can keep (PP5.17).</summary>
    public const string ReviewNoteUnreadable = "The note holds a character we can't keep. Remove it and try again.";

    /// <summary>
    /// What an Author's save hears when it would move the byline. Worded as what to do, not as what they may not do: the
    /// byline is also who the post belongs to (SITE-010), so only an editor or the owner moves one.
    /// </summary>
    public const string AuthorNotYours = "Only an editor or the owner can change who a post is by.";

    /// <summary>
    /// What a save hears for an author who is not a member of this blog - unknown, removed, suspended, or a member of
    /// another blog: one sentence, so an id tells a caller nothing about whose it is.
    /// </summary>
    public const string UnknownAuthor = "Choose someone who writes for this blog.";

    /// <summary>
    /// What a save hears for a recipe card naming a recipe this blog does not have - unknown, or another blog's: one
    /// sentence, so an id tells a caller nothing about whose it is (RCP-009; PP5.6).
    /// </summary>
    public const string UnknownRecipe = "This recipe card points at a recipe that isn't on this blog.";

    /// <summary>
    /// What a save hears for a photo this blog may not use - unknown, another blog's, not ready yet, or refused - and what
    /// the readiness check says of one a post already holds: one sentence, so an id tells a caller nothing about whose it is
    /// (POST-002, MED-001; PP6.1a).
    /// </summary>
    public const string UnknownPhoto = "This photo isn't one this blog can use. Choose another, or take it out.";

    public const string UnknownCategory = "Choose a category from this blog.";

    public const string UnknownTag = "Choose a tag from this blog.";

    public static readonly string TooManyCategories =
        $"File this post under at most {PostLimits.MaxCategoriesPerPost.ToString("N0", CultureInfo.InvariantCulture)} categories.";

    public static readonly string TooManyTags =
        $"Use at most {PostLimits.MaxTagsPerPost.ToString("N0", CultureInfo.InvariantCulture)} tags on one post.";

    public const string CategoryTwice = "This category is on the post twice.";

    public const string TagTwice = "This tag is on the post twice.";

    /// <summary>
    /// What a save hears when a title has no letters or digits an address can be made from, and no address was sent, so
    /// there is nothing to derive one from.
    /// </summary>
    public static readonly string SlugUnreadable = PostSlugs.UnreadableTitleMessage;

    /// <summary>
    /// What a save hears when every address derived from the title is taken, which takes a hundred posts of one title.
    /// </summary>
    public const string SlugExhausted = "Give this post a web address of its own: the ones made from its title are taken.";

    /// <summary>
    /// What a put-back hears when it asked for a new address and every one counting up from the post's own is taken too
    /// (PP5.21), which takes a hundred posts along one address.
    /// </summary>
    public const string PutBackExhausted =
        "Give this post a web address of its own: its old one and the hundred next to it are taken.";

    /// <summary>
    /// What a put-back hears when it both sends an address and asks for a new one (PP5.21). One address is settled, by the
    /// caller or by the server, and a request that asked for both would leave which of them won to be guessed at.
    /// </summary>
    public const string PutBackAddressTwice =
        "Send a web address for this post, or ask for a new one, not both.";

    /// <summary>Something was written: not missing, and not white space alone, which the table refuses too.</summary>
    public static bool BeWritten(string? value) => !string.IsNullOrWhiteSpace(value);

    /// <summary>Well-formed UTF-16 on one line (<see cref="BlockText"/>): half a surrogate pair is never stored.</summary>
    public static bool BeReadable(string? value) => value is null || BlockText.IsWellFormed(value);

    /// <summary>
    /// An absolute web address a canonical tag may name: a link the body's own rules allow (<see cref="BlockLinks"/>),
    /// narrowed to the two web schemes, because a canonical address is a page, never an email address.
    /// </summary>
    public static bool BeACanonicalUrl(string? value) =>
        value is not null
        && (value.StartsWith("https://", StringComparison.Ordinal) || value.StartsWith("http://", StringComparison.Ordinal))
        && BlockLinks.IsAllowed(value);
}
