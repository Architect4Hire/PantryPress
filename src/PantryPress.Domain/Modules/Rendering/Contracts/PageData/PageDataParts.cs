namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

// The pieces every page-data kind shares (PP7.2b). Everything here is presentation-ready: text as readers see it, addresses
// as the page links to them, dates already written in the site's locale and time zone, so the SSR server formats nothing.

/// <summary>A link as a page shows it: its words and where it goes, a path on the site or an absolute address.</summary>
/// <param name="Label">The words of the link.</param>
/// <param name="Href">Where it goes.</param>
public sealed record Link(string Label, string Href);

/// <summary>An instant as a page shows it.</summary>
/// <param name="Iso">The instant in UTC, ISO 8601 (<c>2026-12-01T14:00:00Z</c>), for <c>&lt;time datetime&gt;</c>.</param>
/// <param name="Text">The same instant written for readers in the site's locale and time zone (<c>December 1, 2026</c>).</param>
public sealed record DateText(string Iso, string Text);

/// <summary>A length of time as a page shows it.</summary>
/// <param name="Iso">ISO 8601, hours and minutes only (<c>PT2H20M</c>), as schema.org reads it.</param>
/// <param name="Text">For readers (<c>2 hr 20 min</c>).</param>
public sealed record Duration(string Iso, string Text);

/// <summary>What goes in a page's <c>&lt;head&gt;</c> (SEO-001).</summary>
/// <param name="Title">The document's title.</param>
/// <param name="Description">The meta description; none for none.</param>
/// <param name="CanonicalUrl">The canonical address, absolute; none where a page has none (an error page).</param>
/// <param name="Robots">Whether search engines may index the page.</param>
/// <param name="OpenGraph">Open Graph and Pinterest data (PP8.7); none until it is built.</param>
/// <param name="JsonLd">
/// The page's structured data as one JSON-LD document, already serialized and escaped for a script element (PP7.10); none for
/// none.
/// </param>
public sealed record Head(
    string Title,
    string? Description,
    string? CanonicalUrl,
    PageRobots Robots,
    OpenGraph? OpenGraph,
    string? JsonLd);

/// <summary>Whether search engines may index a page.</summary>
public enum PageRobots
{
    /// <summary>Indexed and followed.</summary>
    Index,

    /// <summary>Neither indexed nor kept: search, print, and error pages.</summary>
    Noindex,
}

/// <summary>A page's Open Graph data (SEO-001; filled by PP8.7).</summary>
/// <param name="Title">The title shared.</param>
/// <param name="Description">The description shared; none for none.</param>
/// <param name="Url">The canonical address.</param>
/// <param name="Image">The image shared; none for none.</param>
public sealed record OpenGraph(string Title, string? Description, string Url, Image? Image);

/// <summary>
/// A photo as readers are sent it (RND-006, MED-002): what readers are sent is made from the normalized copy, so no
/// metadata reaches it. The component chooses <c>sizes</c>, loading, and priority, because they depend on where it is shown.
/// </summary>
/// <param name="Alt">The page's words for it; empty means decoration (<c>alt=""</c>).</param>
/// <param name="Width">Its width at its largest, in pixels.</param>
/// <param name="Height">Its height at its largest, in pixels.</param>
/// <param name="Src">The largest JPEG: the fallback a browser that reads no source takes.</param>
/// <param name="Sources">One <c>srcset</c> per format, best first: AVIF, WebP, then JPEG.</param>
public sealed record Image(string Alt, int Width, int Height, string Src, IReadOnlyList<ImageSource> Sources);

/// <summary>Every width of one photo in one format.</summary>
/// <param name="Format">The format.</param>
/// <param name="Srcset">The widths, as a <c>srcset</c> (<c>/media/…/640.avif 640w, …</c>).</param>
public sealed record ImageSource(ImageFormat Format, string Srcset);

/// <summary>A format readers are sent a photo in.</summary>
public enum ImageFormat
{
    /// <summary><c>image/avif</c>.</summary>
    Avif,

    /// <summary><c>image/webp</c>.</summary>
    Webp,

    /// <summary><c>image/jpeg</c>.</summary>
    Jpeg,
}

/// <summary>A post as a list shows it: the home page, an archive, a category, a tag.</summary>
/// <param name="Title">The post's title.</param>
/// <param name="Href">Its address.</param>
/// <param name="Excerpt">Its excerpt; none for none.</param>
/// <param name="Image">Its featured image; none for none.</param>
/// <param name="Published">When it was first published.</param>
public sealed record PostSummary(string Title, string Href, string? Excerpt, Image? Image, DateText Published);

/// <summary>Where a paged list is, and the pages beside it.</summary>
/// <param name="Page">This page, counted from 1.</param>
/// <param name="PageCount">How many pages there are, at least 1.</param>
/// <param name="Previous">The page before; none on the first.</param>
/// <param name="Next">The page after; none on the last.</param>
public sealed record Pagination(int Page, int PageCount, string? Previous, string? Next);
