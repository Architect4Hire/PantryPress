using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// The publish readiness check (POST-006; PP5.13): what stands between a post and publishing it, and what would make it
/// better, in plain language. Works on the request's site, which the route's site policy entered (tenancy.md rule 4), and
/// decides who reaches the post exactly as the post's own routes do (SITE-010): an Author's answer for anyone else's post is
/// <see cref="PostErrors.PostNotFound"/>.
/// <para>
/// It saves nothing and is deterministic: the same post, recipes, photos, and account always get the same items in the same
/// order. It checks the post's working copy, as last saved, and names the version it checked, so an
/// answer about words since changed can be told from a fresh one. Publishing (PP5.14) decides with the same pure check
/// (<c>PostReadinessCheck</c>) under the post's lock, judging the recipe revisions it freezes and the photos as they stand
/// then, and refuses while anything blocks.
/// </para>
/// <para>
/// The codes will grow: a client meeting a code it does not know shows its message as it is and goes by its severity.
/// </para>
/// </summary>
public interface IPostReadinessFacade
{
    /// <summary>
    /// The post's readiness for <paramref name="account"/> to publish it; or <see cref="PostErrors.PostNotFound"/>, or
    /// <see cref="PostErrors.PostDeleted"/> for a post in the trash, which is put back before anything else.
    /// </summary>
    Task<Result<PostReadiness>> CheckAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        CancellationToken cancellationToken);
}

/// <summary>A post's readiness to publish (POST-006).</summary>
/// <param name="PostId">The post checked.</param>
/// <param name="Version">The version checked: what the post was last saved as.</param>
/// <param name="Ready">True when nothing blocks publishing; warnings never do.</param>
/// <param name="Items">
/// What was found, blocking items first, then warnings, each kind in a fixed order and each kind's items in the order a
/// reader meets them in the post. Empty for a post with nothing to say.
/// </param>
public sealed record PostReadiness(Guid PostId, string Version, bool Ready, IReadOnlyList<PostReadinessItem> Items);

/// <summary>One thing found by the readiness check.</summary>
/// <param name="Code">What was found: stable, one meaning each.</param>
/// <param name="Severity">Whether it stops the post being published.</param>
/// <param name="Message">What it is and what to do, in plain language, for any client to show as it is.</param>
/// <param name="Path">
/// Where in the post it is, relative to the post's content as a new post's field errors name places: a field
/// (<c>metaDescription</c>), or a place in the body (<c>body.doc.content[3].attrs.alt</c>); a save's errors carry the same
/// paths under <c>content.</c>. Null for what is not in the post, such as the caller's own email address.
/// </param>
/// <param name="RecipeId">The recipe it is about, for an item about a recipe card's recipe; otherwise null.</param>
/// <param name="RecipeIssue">
/// What the recipe's search result would lack, for <see cref="PostReadinessCode.RecipeSearchGap"/>; otherwise null. Only
/// what the recipe itself supplies, so never <c>image-missing</c>, <c>author-missing</c>, or <c>date-published-missing</c>.
/// </param>
public sealed record PostReadinessItem(
    PostReadinessCode Code,
    PostReadinessSeverity Severity,
    string Message,
    string? Path,
    Guid? RecipeId,
    RecipeJsonLdIssue? RecipeIssue);

/// <summary>Whether an item stops a post being published.</summary>
public enum PostReadinessSeverity
{
    /// <summary>The post cannot be published until this is put right.</summary>
    Blocking,

    /// <summary>The post can be published, but would be better with this put right.</summary>
    Warning,
}

/// <summary>
/// What the readiness check finds (POST-006, ACCT-001, MED-001, MED-003, RCP-008). Written as kebab-case names (api-contract.md), so
/// renaming a member is a breaking change; a test pins them. Items come blocking first, then in this order within each
/// severity.
/// New codes may be added: a client shows an unknown code's message as it is and goes by its severity.
/// </summary>
public enum PostReadinessCode
{
    /// <summary>Blocking: the caller's email address is not confirmed, and an account publishes only once it is (ACCT-001).</summary>
    EmailNotVerified,

    /// <summary>
    /// Blocking: the post's web address is one the blog's own pages keep for themselves (POST-007). A post's save refuses
    /// such an address, so this is an address taken before the list of kept words grew (PP8).
    /// </summary>
    SlugReserved,

    /// <summary>Blocking: a template placeholder, <c>[[like this]]</c>, is still in the post (content.md).</summary>
    PlaceholderLeft,

    /// <summary>Warning: no description for search results.</summary>
    MetaDescriptionMissing,

    /// <summary>Warning: the post names no author, so its page and its recipes' search results name none either.</summary>
    AuthorMissing,

    /// <summary>
    /// Warning: a photo has no description (MED-003). Empty is right for a photo that is only decoration, so this never
    /// blocks.
    /// </summary>
    ImageAltMissing,

    /// <summary>Warning: a recipe card's recipe has a group of ingredients or steps with nothing in it.</summary>
    RecipeGroupEmpty,

    /// <summary>
    /// Warning: a recipe card's recipe lacks something its search result would show (RCP-008), named in
    /// <see cref="PostReadinessItem.RecipeIssue"/>. Only what the recipe itself supplies: what the post gives a recipe is
    /// the post's own item, or is given by publishing.
    /// </summary>
    RecipeSearchGap,

    /// <summary>
    /// Blocking: a recipe card's recipe is archived, so publishing would show readers a recipe the blogger took off the blog
    /// (RCP-009; PP5.14). Put the recipe back, or take its card out. Archiving one a published post shows is still allowed:
    /// that page keeps the revision it was published with.
    /// </summary>
    RecipeArchived,

    /// <summary>
    /// Blocking: the post names a photo this blog may not use (MED-001; PP6.1a): one refused since it was chosen, or an id
    /// nothing checked when it was saved. Choose another, or take it out. The featured and pinnable images are judged with
    /// the body's photos (PP6.1b), at <c>featuredImage.mediaId</c> and <c>pinnableImage.mediaId</c>.
    /// </summary>
    PhotoUnavailable,

    /// <summary>
    /// Warning: the post has no featured image (POST-006; PP6.1b), the photo readers see first and shares and archives show.
    /// A recipe card's recipe takes its image from the post, so for a post with one the message says its recipe won't show
    /// as a recipe in search results without it. Never blocking: a post with no photo may still be published.
    /// </summary>
    FeaturedImageMissing,
}
