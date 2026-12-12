using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// Every tag, attribute, and value a post's body may hold as HTML (RND-002; PP7.3, owner-approved), and nothing else: what
/// <see cref="BlockHtmlRenderer"/> writes, and all <see cref="BodyHtmlSanitizer"/> keeps. A tag not listed is removed with
/// what it holds; an attribute not listed for its tag, or whose value fails its rule, is removed from it. The table is
/// documented in <c>rendering.md</c> ("Sanitizer"); a change to one is a change to both, and to the renderer, because the
/// renderer's every block must pass the sanitizer byte for byte (<c>BlockHtmlRendererTests</c>).
/// <para>
/// Addresses: a link is absolute <c>https:</c>, <c>http:</c>, or <c>mailto:</c> (the block reader's own rule, PP5.2); a
/// photo is a path on the site under <see cref="MediaPathPrefix"/>, never an address with a scheme or a host, and never
/// <c>data:</c> - the RESTRICTION's <c>data:image</c> exception is left empty, because every photo is a file; a frame is one
/// of the two embed addresses of <see cref="VideoEmbeds"/> (YouTube and Vimeo, owner-approved), built from a host and an id,
/// never an address the blogger pasted.
/// </para>
/// </summary>
internal static partial class BodyHtmlAllowList
{
    /// <summary>Where every photo readers are sent is served, on the site's own host (PP7.11 writes its paths under it).</summary>
    public const string MediaPathPrefix = "/media/";

    /// <summary>The <c>allow</c> list of a video's frame: what the players need, and nothing that reads the reader.</summary>
    public const string VideoAllow = "autoplay; encrypted-media; fullscreen; picture-in-picture";

    /// <summary>
    /// The frame's sandbox: the player runs its own script on its own origin, and its "watch on" link opens a window of its
    /// own. Never a top navigation, a form, or a download.
    /// </summary>
    public const string VideoSandbox = "allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox";

    /// <summary>
    /// The players read where they are embedded (YouTube refuses to play without it); the origin alone, never the page's
    /// path.
    /// </summary>
    public const string VideoReferrerPolicy = "strict-origin-when-cross-origin";

    /// <summary>The tags, and for each the attributes it may carry with the rule each value must meet.</summary>
    public static FrozenDictionary<string, FrozenDictionary<string, Func<string, bool>>> Tags { get; } = new Dictionary<string, Dictionary<string, Func<string, bool>>>
    {
        ["p"] = [],
        ["strong"] = [],
        ["em"] = [],
        ["a"] = new() { ["href"] = IsWebLink },
        ["h2"] = new() { ["id"] = IsId },
        ["h3"] = new() { ["id"] = IsId },
        ["ul"] = [],
        ["ol"] = new() { ["start"] = IsCount },
        ["li"] = [],
        ["blockquote"] = [],
        ["aside"] = new() { ["class"] = value => value is "tip" or "note" },
        ["hr"] = [],
        ["figure"] = new() { ["class"] = value => value is "image" or "gallery" or "video" },
        ["picture"] = [],
        ["source"] = new()
        {
            ["type"] = value => value is "image/avif" or "image/webp",
            ["srcset"] = IsMediaSrcset,
            ["sizes"] = IsSizes,
        },
        ["img"] = new()
        {
            ["src"] = IsMediaPath,
            ["srcset"] = IsMediaSrcset,
            ["sizes"] = IsSizes,
            ["width"] = IsCount,
            ["height"] = IsCount,
            ["alt"] = _ => true,
            ["loading"] = value => value is "lazy",
            ["fetchpriority"] = value => value is "high",
        },
        ["iframe"] = new()
        {
            ["src"] = IsVideoEmbed,
            ["title"] = _ => true,
            ["loading"] = value => value is "lazy",
            ["allow"] = value => value is VideoAllow,
            ["referrerpolicy"] = value => value is VideoReferrerPolicy,
            ["sandbox"] = value => value is VideoSandbox,
        },
    }.ToFrozenDictionary(tag => tag.Key, tag => tag.Value.ToFrozenDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>The schemes a link may use, for the library's own screening ahead of the rules above.</summary>
    public static IReadOnlyList<string> LinkSchemes { get; } = ["https", "http", "mailto"];

    /// <summary>Whether <paramref name="tag"/> may carry <paramref name="attribute"/> with <paramref name="value"/>.</summary>
    public static bool Allows(string tag, string attribute, string value) =>
        Tags.TryGetValue(tag, out var attributes) && attributes.TryGetValue(attribute, out var rule) && rule(value);

    /// <summary>
    /// An absolute <c>https:</c>, <c>http:</c>, or <c>mailto:</c> address, spelled exactly so, of printable ASCII with none
    /// of the characters RFC 3986 never leaves unescaped - the shape the block reader accepted (PP5.2), checked again here
    /// because HTML may come from somewhere else (an import, PP17).
    /// </summary>
    public static bool IsWebLink(string value)
    {
        if (!(value.StartsWith("https://", StringComparison.Ordinal)
            || value.StartsWith("http://", StringComparison.Ordinal)
            || value.StartsWith("mailto:", StringComparison.Ordinal)))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is < '!' or > '~' or '\\' or '"' or '<' or '>' or '`' or '{' or '}' or '|' or '^')
            {
                return false;
            }
        }

        if (value.StartsWith("mailto:", StringComparison.Ordinal))
        {
            return value.Length > "mailto:".Length;
        }

        // The authority as written, up to the first '/', '?', or '#': there is one, and no user name before the host.
        var rest = value.AsSpan(value.IndexOf("//", StringComparison.Ordinal) + 2);
        var end = rest.IndexOfAny('/', '?', '#');
        var authority = end < 0 ? rest : rest[..end];
        return !authority.IsEmpty && !authority.Contains('@');
    }

    /// <summary>A path on the site's own host under <see cref="MediaPathPrefix"/>: no scheme, no host, no step up, no query.</summary>
    public static bool IsMediaPath(string value) =>
        MediaPath().IsMatch(value) && !value.Contains("//", StringComparison.Ordinal) && !value.Contains("/.", StringComparison.Ordinal);

    /// <summary>A <c>srcset</c> of media paths, each with its width: <c>/media/… 640w, /media/… 1280w</c>.</summary>
    public static bool IsMediaSrcset(string value)
    {
        var candidates = value.Split(", ");
        foreach (var candidate in candidates)
        {
            var space = candidate.IndexOf(' ', StringComparison.Ordinal);
            if (space <= 0 || !IsMediaPath(candidate[..space]) || !Width().IsMatch(candidate[(space + 1)..]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A <c>sizes</c> list: media conditions and lengths, nothing that could be a function or an address.</summary>
    public static bool IsSizes(string value) => value.Length <= 200 && Sizes().IsMatch(value);

    /// <summary>
    /// A heading's anchor: lower-case ASCII words joined by single hyphens, and never one the page or a recipe card keeps for
    /// itself (<see cref="BodyAnchors.IsReserved"/>), so HTML from anywhere cannot take the skip link's or a card's place.
    /// </summary>
    public static bool IsId(string value) => value.Length <= 80 && Id().IsMatch(value) && !BodyAnchors.IsReserved(value);

    /// <summary>A whole number from 1, with no sign or leading zero.</summary>
    public static bool IsCount(string value) => value.Length <= 5 && Count().IsMatch(value);

    /// <summary>One of the two embed addresses <see cref="VideoEmbeds"/> builds.</summary>
    public static bool IsVideoEmbed(string value) => YoutubeEmbed().IsMatch(value) || VimeoEmbed().IsMatch(value);

    [GeneratedRegex(@"\A/media/[A-Za-z0-9_-][A-Za-z0-9._/-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex MediaPath();

    [GeneratedRegex(@"\A[1-9][0-9]{0,4}w\z", RegexOptions.CultureInvariant)]
    private static partial Regex Width();

    [GeneratedRegex(@"\A[a-z0-9().,:% -]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sizes();

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();

    [GeneratedRegex(@"\A[1-9][0-9]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Count();

    [GeneratedRegex(@"\Ahttps://www\.youtube-nocookie\.com/embed/[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant)]
    private static partial Regex YoutubeEmbed();

    [GeneratedRegex(@"\Ahttps://player\.vimeo\.com/video/[1-9][0-9]{0,11}\?dnt=1\z", RegexOptions.CultureInvariant)]
    private static partial Regex VimeoEmbed();
}
