using System.Collections.Frozen;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The addresses a post may not take, because the site's own pages answer on them (POST-007; PP5.6). A post owns
/// <c>/{slug}/</c> at the root of its site, so every other thing the public site answers for at the root - its archives,
/// its feeds, its search - has to keep its own word, or a post would quietly take the site's archive away from its
/// readers.
/// <para>
/// A code-only list, versioned here, never taken from a request and never per site: the public routes it protects are the
/// platform's, the same on every blog. PP8 builds those routes and extends this list in the same prompt as the route it
/// adds; <see cref="Version"/> rises with every change, so a test can pin what this build keeps. Nothing is ever removed
/// without a plan for the posts that would then be reachable at two addresses.
/// </para>
/// <para>
/// Site pages (PP10) share <c>/{slug}/</c> with posts and are kept apart from them by the posts table's own unique index
/// and the pages table's, which cannot see each other; that is PP10's to settle, not this list's.
/// </para>
/// </summary>
internal static class ReservedPostSlugs
{
    /// <summary>Rises whenever the list changes, so what this build keeps can be pinned by a test.</summary>
    public const int Version = 1;

    /// <summary>
    /// The words, in the order they are written, each one lower-case and a well-formed address in its own right (a test
    /// proves it, so no entry can be one no post could have taken anyway).
    /// </summary>
    public static readonly FrozenSet<string> All = new[]
    {
        // The API and the assets the site's own pages load.
        "api",
        "assets",
        "static",

        // The archives (PP8.1, PP8.3). Both spellings of each, so neither reading of the route is lost.
        "archive",
        "archives",
        "categories",
        "category",
        "tag",
        "tags",
        "author",
        "authors",

        // Paging, searching, and printing (PP8.4, PP8.11, PP7.9).
        "page",
        "pages",
        "search",
        "print",

        // Feeds and the files search engines ask for (PP8.7, PP8.8).
        "atom",
        "feed",
        "feeds",
        "rss",
        "robots",
        "sitemap",
        "sitemaps",

        // The reader-facing endpoints and the preview (POST-008, PP12, PP13).
        "comments",
        "preview",
        "subscribe",
        "unsubscribe",
        "contact",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="slug"/> is one of the site's own words. Compared exactly: every entry is lower-case ASCII
    /// and so is every address that reaches here, so no culture decides this.
    /// </summary>
    public static bool Holds(string slug) => All.Contains(slug);
}
