using System.Text.Json.Serialization;

namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

/// <summary>
/// One route's page data as the SSR server reads it (ARCH-004, ARCH-005, RND-001; PP7.2b): the site, and the page, which is
/// one of the route kinds by its <c>kind</c>. Built only from published revisions and site settings (PP7.11), written and
/// read only through <see cref="PageDataJson"/>, and the only data a page renders from. Presentation-ready and sanitized: no
/// member, account, or draft data, no provider or internal id, nothing private. The TypeScript the site reads is generated
/// from these records (<c>npm run generate:page-data</c>), never copied by hand.
/// </summary>
/// <param name="SchemaVersion">The schema it was built to (<c>PageDataSchema.Version</c>).</param>
/// <param name="SiteData">
/// The site, written as <c>site</c>. Named for its type in C#, because the Sites module's own <c>Site</c> entity is a name no
/// contract may use (ModuleBoundaryTests).
/// </param>
/// <param name="Page">The page.</param>
public sealed record PageDataDocument(
    int SchemaVersion,
    [property: JsonPropertyName("site")] SiteData SiteData,
    PageData Page);

/// <summary>
/// A page of one of the route kinds RND-001 names. A redirect, a closed site's notice (SITE-008, SEO-007), and an unknown
/// host's neutral 404 are not page data: the page-data endpoint and the SSR server answer them (PP7.13, PP7.13a, PP8.9).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(PostPage), "post")]
[JsonDerivedType(typeof(PrintPage), "print")]
[JsonDerivedType(typeof(HomePage), "home")]
[JsonDerivedType(typeof(CategoryPage), "category")]
[JsonDerivedType(typeof(TagPage), "tag")]
[JsonDerivedType(typeof(ArchivePage), "archive")]
[JsonDerivedType(typeof(SitePage), "page")]
[JsonDerivedType(typeof(SearchPage), "search")]
[JsonDerivedType(typeof(ErrorPage), "error")]
public abstract record PageData;

/// <summary>A post (RND-001, PP7.6).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Breadcrumbs">Its breadcrumbs, the home page first (SEO-004).</param>
/// <param name="Title">Its title.</param>
/// <param name="Excerpt">Its excerpt; none for none.</param>
/// <param name="Byline">Who it is by, their name now (PP5.19); none when the author has no name.</param>
/// <param name="Published">When it was first published.</param>
/// <param name="Updated">When it was last changed in a way readers would notice; none until then (PP5.15).</param>
/// <param name="FeaturedImage">Its featured image (PP6.1b); none for none.</param>
/// <param name="Categories">The categories it is filed under.</param>
/// <param name="Tags">Its tags.</param>
/// <param name="JumpToRecipe">The first recipe card's anchor, for the jump link; none without a card.</param>
/// <param name="Body">Its body, in order.</param>
public sealed record PostPage(
    Head Head,
    IReadOnlyList<Link> Breadcrumbs,
    string Title,
    string? Excerpt,
    string? Byline,
    DateText Published,
    DateText? Updated,
    Image? FeaturedImage,
    IReadOnlyList<Link> Categories,
    IReadOnlyList<Link> Tags,
    string? JumpToRecipe,
    IReadOnlyList<BodySegment> Body) : PageData;

/// <summary>A post's body: sanitized HTML between its recipe cards.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(HtmlSegment), "html")]
[JsonDerivedType(typeof(RecipeCardSegment), "recipe-card")]
public abstract record BodySegment;

/// <summary>
/// Blocks as HTML, made by the allow-list sanitizer when page data is built (RND-002; PP7.3). The SSR server inserts it as it
/// is: nothing else may reach a page as HTML.
/// </summary>
/// <param name="Html">The HTML.</param>
public sealed record HtmlSegment(string Html) : BodySegment;

/// <summary>A recipe card where the post places it (RCP-009).</summary>
/// <param name="Card">The card.</param>
public sealed record RecipeCardSegment(RecipeCard Card) : BodySegment;

/// <summary>A recipe's print page (RND-008, PP7.9): the card alone, with the post's title and address for its footer.</summary>
/// <param name="Head">Its head (not indexed).</param>
/// <param name="Card">The card.</param>
/// <param name="PostTitle">The post's title.</param>
/// <param name="PostUrl">The post's canonical address, printed at the foot.</param>
public sealed record PrintPage(Head Head, RecipeCard Card, string PostTitle, string PostUrl) : PageData;

/// <summary>The home page (PP8.2): an ordered list of sections from the section library (PP-D18).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Sections">Its sections, in order.</param>
public sealed record HomePage(Head Head, IReadOnlyList<Section> Sections) : PageData;

/// <summary>
/// A section from the shared section library (PP-D18): the home page's now, and site pages' from PP8.4a. PP8.1a adds the rest
/// of the library, each a kind of its own.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(PostListSection), "post-list")]
public abstract record Section;

/// <summary>A list of posts (latest, or a category's).</summary>
/// <param name="Heading">Its heading; none for none.</param>
/// <param name="Posts">The posts, in order.</param>
/// <param name="More">A link to the rest; none for none.</param>
public sealed record PostListSection(string? Heading, IReadOnlyList<PostSummary> Posts, Link? More) : Section;

/// <summary>A category's posts (PP8.3).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Breadcrumbs">Its breadcrumbs.</param>
/// <param name="Name">The category's name.</param>
/// <param name="Posts">This page's posts, newest first.</param>
/// <param name="Pagination">Where this page is.</param>
public sealed record CategoryPage(
    Head Head,
    IReadOnlyList<Link> Breadcrumbs,
    string Name,
    IReadOnlyList<PostSummary> Posts,
    Pagination Pagination) : PageData;

/// <summary>A tag's posts (PP8.3).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Breadcrumbs">Its breadcrumbs.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Posts">This page's posts, newest first.</param>
/// <param name="Pagination">Where this page is.</param>
public sealed record TagPage(
    Head Head,
    IReadOnlyList<Link> Breadcrumbs,
    string Name,
    IReadOnlyList<PostSummary> Posts,
    Pagination Pagination) : PageData;

/// <summary>Every post, newest first, a page at a time (PP8.3).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Breadcrumbs">Its breadcrumbs.</param>
/// <param name="Heading">Its heading.</param>
/// <param name="Posts">This page's posts.</param>
/// <param name="Pagination">Where this page is.</param>
public sealed record ArchivePage(
    Head Head,
    IReadOnlyList<Link> Breadcrumbs,
    string Heading,
    IReadOnlyList<PostSummary> Posts,
    Pagination Pagination) : PageData;

/// <summary>A site page - About, Contact, a legal page (SITE-007, PP8.4).</summary>
/// <param name="Head">Its head.</param>
/// <param name="Breadcrumbs">Its breadcrumbs.</param>
/// <param name="Title">Its title.</param>
/// <param name="Body">Its body, in order.</param>
public sealed record SitePage(Head Head, IReadOnlyList<Link> Breadcrumbs, string Title, IReadOnlyList<PageSegment> Body) : PageData;

/// <summary>
/// A site page's body. Unlike a post's it has no recipe card (content.md); PP8.4a and PP8.4b add its section and page-block
/// kinds.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(PageHtmlSegment), "html")]
public abstract record PageSegment;

/// <summary>Blocks as HTML, made by the allow-list sanitizer when page data is built (RND-002; PP7.3).</summary>
/// <param name="Html">The HTML.</param>
public sealed record PageHtmlSegment(string Html) : PageSegment;

/// <summary>The search page (SEO-006, PP8.11): searching happens in the browser, over the site's prebuilt index.</summary>
/// <param name="Head">Its head (not indexed).</param>
/// <param name="IndexHref">The prebuilt index file's address (PP8.10).</param>
public sealed record SearchPage(Head Head, string IndexHref) : PageData;

/// <summary>
/// A known site's own error page (RND-001). Only what page data can know is one: a failure to get page data at all is the SSR
/// server's own themed-neutral page (PP7.13a), never this.
/// </summary>
/// <param name="Head">Its head (not indexed).</param>
/// <param name="Reason">What went wrong, which decides the status it is answered with.</param>
/// <param name="Title">Its heading, in plain words.</param>
/// <param name="Message">What happened and what a reader can do, in plain words.</param>
public sealed record ErrorPage(Head Head, ErrorReason Reason, string Title, string Message) : PageData;

/// <summary>Why a known site answers with its error page.</summary>
public enum ErrorReason
{
    /// <summary>The site has no page at that address: answered 404.</summary>
    NotFound,
}
