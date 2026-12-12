using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using PantryPress.ContractTypes;
using PantryPress.Domain.Modules.Rendering.Business;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Tests.Rendering;

// PP7.3 (RND-002, API-007): the allow-list sanitizer. Every payload of the XSS corpus comes out holding only the documented
// tags, attributes, and addresses - checked here against the table as rendering.md documents it, written out again rather
// than read from BodyHtmlAllowList - and comes out unchanged when sanitized again. Only the sanitizer names the library;
// only its maker can make SanitizedHtml; nothing makes an HTML segment of page data until PP7.11's one builder does, from
// SanitizedHtml; and the example documents' HTML is HTML that could really ship.
public sealed partial class BodyHtmlSanitizerTests
{
    private static readonly string CorpusPath = Path.Combine(ThisDirectory(), "Corpus", "xss-payloads.txt");

    // rendering.md, "Sanitizer": each tag and the attributes it may carry. Values are checked by the address rules below.
    private static readonly Dictionary<string, string[]> Documented = new(StringComparer.Ordinal)
    {
        ["p"] = [],
        ["strong"] = [],
        ["em"] = [],
        ["a"] = ["href"],
        ["h2"] = ["id"],
        ["h3"] = ["id"],
        ["ul"] = [],
        ["ol"] = ["start"],
        ["li"] = [],
        ["blockquote"] = [],
        ["aside"] = ["class"],
        ["hr"] = [],
        ["figure"] = ["class"],
        ["picture"] = [],
        ["source"] = ["type", "srcset", "sizes"],
        ["img"] = ["src", "srcset", "sizes", "width", "height", "alt", "loading", "fetchpriority"],
        ["iframe"] = ["src", "title", "loading", "allow", "referrerpolicy", "sandbox"],
    };

    private const string FullFrameAttributes =
        "src=\"https://player.vimeo.com/video/76979871?dnt=1\" title=\"Video from Vimeo\" loading=\"lazy\""
        + " allow=\"autoplay; encrypted-media; fullscreen; picture-in-picture\" referrerpolicy=\"strict-origin-when-cross-origin\""
        + " sandbox=\"allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox\"";

    private const string FullFrame = "<iframe " + FullFrameAttributes + "></iframe>";

    public static TheoryData<int, string> Corpus()
    {
        var data = new TheoryData<int, string>();
        foreach (var (line, payload) in ReadCorpus())
        {
            data.Add(line, payload);
        }

        return data;
    }

    [Fact]
    public void The_corpus_is_large_and_holds_no_payload_twice()
    {
        var payloads = ReadCorpus().Select(p => p.Payload).ToList();

        Assert.True(payloads.Count >= 150, $"The corpus holds {payloads.Count} payloads.");
        Assert.Equal(payloads.Count, payloads.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void A_payload_comes_out_holding_only_the_allow_list(int line, string payload)
    {
        var output = BodyHtmlSanitizer.Sanitize(payload).Value;

        AssertOnlyTheAllowList(output, $"line {line}");
        Assert.Equal(output, BodyHtmlSanitizer.Sanitize(output).Value);
    }

    [Theory]
    [InlineData("<p onclick=\"alert(1)\">hi</p>", "<p>hi</p>")]
    [InlineData("<script>alert(1)</script>ok", "ok")]
    [InlineData("<p>before<script>alert(1)</script>after</p>", "<p>beforeafter</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "<a>x</a>")]
    [InlineData("<a href=\"java&#x09;script:alert(1)\">x</a>", "<a>x</a>")]
    [InlineData("<a href=\"//xss.example/\">x</a>", "<a>x</a>")]
    [InlineData("<a href=\"https://example.com/a?b=1&amp;c=2\">x</a>", "<a href=\"https://example.com/a?b=1&amp;c=2\">x</a>")]
    [InlineData("<a href=\"mailto:robin@example.com\">x</a>", "<a href=\"mailto:robin@example.com\">x</a>")]
    [InlineData("<img src=\"data:image/png;base64,iVBORw0KGgo=\">", "")]
    [InlineData("<img src=\"//xss.example/a.jpg\" alt=\"x\">", "")]
    [InlineData("<img src=\"/media/a/1.jpg\" onerror=\"alert(1)\" alt=\"A pie\">", "<img src=\"/media/a/1.jpg\" alt=\"A pie\">")]
    [InlineData("<iframe src=\"https://xss.example/\"></iframe>", "")]
    [InlineData("<iframe src=\"https://www.youtube.com/embed/dQw4w9WgXcQ\"></iframe>", "")]
    [InlineData(
        "<iframe src=\"https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ\" srcdoc=\"&lt;script&gt;\" sandbox=\"allow-scripts allow-top-navigation\"></iframe>",
        "")]
    [InlineData("<iframe src=\"https://player.vimeo.com/video/76979871?dnt=1\"></iframe>", "")]
    [InlineData(FullFrame, FullFrame)]
    [InlineData("<p>x</p>" + FullFrame + "<p>y</p>", "<p>x</p>" + FullFrame + "<p>y</p>")]
    [InlineData(
        "<iframe srcdoc=\"&lt;script&gt;\" " + FullFrameAttributes + "></iframe>",
        "<iframe " + FullFrameAttributes + "></iframe>")]
    [InlineData("<aside class=\"tip note\">x</aside>", "<aside>x</aside>")]
    [InlineData("<img src=\"/media/a/1.jpg\" alt=\"Salt &amp;{pepper};\">", "<img src=\"/media/a/1.jpg\" alt=\"Salt &amp;{pepper};\">")]
    [InlineData("<p title=\"x\" lang=\"&amp;{alert(1)};\">x</p>", "<p>x</p>")]
    [InlineData("<p class=\"tip\" style=\"color:red\">x</p>", "<p>x</p>")]
    [InlineData("<h2 id=\"x y\">x</h2>", "<h2>x</h2>")]
    [InlineData("<h2 id=\"main\">x</h2>", "<h2>x</h2>")]
    [InlineData("<h2 id=\"recipe-1\">x</h2>", "<h2>x</h2>")]
    [InlineData("<h2 id=\"recipe-1-steps\">x</h2>", "<h2>x</h2>")]
    [InlineData("<h2 id=\"adsbygoogle\">x</h2>", "<h2>x</h2>")]
    [InlineData("<h2 id=\"recipes\">x</h2>", "<h2 id=\"recipes\">x</h2>")]
    [InlineData("<div><p>x</p></div>", "")]
    [InlineData("<svg><p>x</p></svg>", "<p>x</p>")]
    [InlineData("<!--<img src=x onerror=alert(1)>--><p>x</p>", "<p>x</p>")]
    [InlineData("<p>5 &lt; 6 &amp; 7 &gt; 4 \"quoted\" 'single'</p>", "<p>5 &lt; 6 &amp; 7 &gt; 4 \"quoted\" 'single'</p>")]
    public void A_known_payload_comes_out_as_expected(string input, string expected) =>
        Assert.Equal(expected, BodyHtmlSanitizer.Sanitize(input).Value);

    [Fact]
    public void The_same_html_from_many_threads_comes_out_the_same()
    {
        var payloads = ReadCorpus().Select(p => p.Payload).ToArray();
        var once = payloads.Select(p => BodyHtmlSanitizer.Sanitize(p).Value).ToArray();

        var parallel = new string[payloads.Length];
        Parallel.For(0, payloads.Length * 4, i => parallel[i % payloads.Length] = BodyHtmlSanitizer.Sanitize(payloads[i % payloads.Length]).Value);

        Assert.Equal(once, parallel);
    }

    // The allow-list's own value rules, each held at its edges.
    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("http://example.com/a?b=1&c=2#d", true)]
    [InlineData("mailto:robin@example.com", true)]
    [InlineData("mailto:", false)]
    [InlineData("HTTPS://example.com/", false)]
    [InlineData("//example.com/", false)]
    [InlineData("/relative", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://example.com/\"x", false)]
    [InlineData("https://example.com/ x", false)]
    [InlineData("https://example.com/<x", false)]
    [InlineData("https://user:pass@example.com/", false)]
    [InlineData("https://example.com/a@b", true)]
    [InlineData("https://", false)]
    [InlineData("https:///path", false)]
    public void A_link_is_an_absolute_web_or_mail_address(string href, bool allowed) =>
        Assert.Equal(allowed, BodyHtmlAllowList.IsWebLink(href));

    [Theory]
    [InlineData("/media/9c41d2e7/1600.jpg", true)]
    [InlineData("/media/a/b/c-d_e.avif", true)]
    [InlineData("/media/", false)]
    [InlineData("/media/../a.jpg", false)]
    [InlineData("/media/a/../b.jpg", false)]
    [InlineData("/media/./a.jpg", false)]
    [InlineData("/media/a/.hidden", false)]
    [InlineData("/media//xss.example/a.jpg", false)]
    [InlineData("/media/a.jpg?x=1", false)]
    [InlineData("/media/a.jpg#x", false)]
    [InlineData("//xss.example/media/a.jpg", false)]
    [InlineData("https://xss.example/media/a.jpg", false)]
    [InlineData("/MEDIA/a.jpg", false)]
    [InlineData("data:image/png;base64,AAAA", false)]
    public void A_photo_is_a_path_under_the_sites_media(string path, bool allowed) =>
        Assert.Equal(allowed, BodyHtmlAllowList.IsMediaPath(path));

    [Theory]
    [InlineData("/media/a/640.jpg 640w", true)]
    [InlineData("/media/a/640.jpg 640w, /media/a/1280.jpg 1280w", true)]
    [InlineData("/media/a/640.jpg 640w,/media/a/1280.jpg 1280w", false)]
    [InlineData("/media/a/640.jpg 2x", false)]
    [InlineData("/media/a/640.jpg 0640w", false)]
    [InlineData("/media/a/640.jpg", false)]
    [InlineData("/media/a/640.jpg 640w, //xss.example/a.jpg 1280w", false)]
    public void A_srcset_is_media_paths_with_widths(string srcset, bool allowed) =>
        Assert.Equal(allowed, BodyHtmlAllowList.IsMediaSrcset(srcset));

    [Theory]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", true)]
    [InlineData("https://www.youtube-nocookie.com/embed/a-b_c-d_e-f", true)]
    [InlineData("https://player.vimeo.com/video/76979871?dnt=1", true)]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXc", false)]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?autoplay=1", false)]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", false)]
    [InlineData("http://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", false)]
    [InlineData("https://player.vimeo.com/video/76979871", false)]
    [InlineData("https://player.vimeo.com/video/076979871?dnt=1", false)]
    [InlineData("https://player.vimeo.com/video/76979871?dnt=1&autoplay=1", false)]
    public void A_frame_is_one_of_the_two_embeds(string src, bool allowed) =>
        Assert.Equal(allowed, BodyHtmlAllowList.IsVideoEmbed(src));

    // The allow-list in code is the one rendering.md documents.
    [Fact]
    public void The_allow_list_is_the_documented_one()
    {
        Assert.Equal(Documented.Keys.Order(StringComparer.Ordinal), BodyHtmlAllowList.Tags.Keys.Order(StringComparer.Ordinal));
        foreach (var (tag, attributes) in Documented)
        {
            Assert.Equal(attributes.Order(StringComparer.Ordinal), BodyHtmlAllowList.Tags[tag].Keys.Order(StringComparer.Ordinal));
        }

        var rule = File.ReadAllText(Path.Combine(DomainSource.Project.Parent!.Parent!.FullName, ".claude", "rules", "rendering.md"));
        foreach (var tag in Documented.Keys)
        {
            Assert.Contains($"`{tag}`", rule, StringComparison.Ordinal);
        }
    }

    // external.md's one-library rule, as for the image library: only the sanitizer names it, and only Domain carries it.
    [Fact]
    public void Only_the_sanitizer_names_the_html_library()
    {
        var source = DomainSource.Project.Parent!.FullName;
        var sanitizer = Path.Combine(DomainSource.Modules.FullName, "Rendering", "Business", "BodyHtmlSanitizer.cs");
        Assert.True(File.Exists(sanitizer));
        var domainProject = Path.Combine("PantryPress.Domain", "PantryPress.Domain.csproj");
        var scanned = 0;
        foreach (var file in SourceFiles(source))
        {
            scanned++;
            var text = File.ReadAllText(file.FullName);
            var relative = Path.GetRelativePath(source, file.FullName);
            if (file.Extension == ".csproj")
            {
                Assert.Equal(
                    string.Equals(relative, domainProject, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                    HtmlPackage().Matches(text).Count);
            }
            else if (!string.Equals(file.FullName, sanitizer, StringComparison.OrdinalIgnoreCase))
            {
                Assert.False(HtmlLibrary().IsMatch(text), $"{relative} names the HTML library; sanitize through BodyHtmlSanitizer.");
            }
        }

        Assert.True(scanned > 100, "The scan found too few source files to be looking in the right place.");
    }

    // The compiler holds it: no constructor but private, so only SanitizedHtml's own maker - which runs the library - makes one.
    [Fact]
    public void Only_its_maker_makes_sanitized_html()
    {
        var constructors = typeof(SanitizedHtml).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.NotEmpty(constructors);
        Assert.All(constructors, constructor => Assert.True(constructor.IsPrivate, constructor.ToString()));
        Assert.Equal("<p>x</p>", BodyHtmlSanitizer.Sanitize("<p onclick=\"alert(1)\">x</p>").Value);
    }

    // RND-002 (architecture review): HTML reaches page data only as SanitizedHtml. Until PP7.11's builder - the one file that
    // will map SanitizedHtml.Value into a segment - nothing outside the build tool's examples makes a segment at all.
    [Fact]
    public void Nothing_makes_an_html_segment_of_page_data_yet()
    {
        var makers = SourceFiles(DomainSource.Project.Parent!.FullName)
            .Where(f => f.Extension == ".cs" && !f.FullName.Contains($"{Path.DirectorySeparatorChar}PantryPress.ContractTypes{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(f => MakesHtmlSegment().IsMatch(File.ReadAllText(f.FullName)))
            .Select(f => f.FullName)
            .ToList();

        Assert.Empty(makers);
    }

    [Theory]
    [InlineData("new HtmlSegment(html.Value)", true)]
    [InlineData("new PageHtmlSegment (html)", true)]
    [InlineData("HtmlSegment segment = new(html);", true)]
    [InlineData("case HtmlSegment segment:", false)]
    public void The_segment_scan_sees_a_maker(string code, bool makes) => Assert.Equal(makes, MakesHtmlSegment().IsMatch(code));

    // The site's examples - and its goldens, which render them - hold HTML that could ship: the sanitizer changes none of it.
    [Fact]
    public void The_example_documents_hold_html_that_could_ship()
    {
        var segments = PageDataExamples.All.SelectMany(e => e.Document.Page switch
        {
            PostPage post => post.Body.OfType<HtmlSegment>().Select(h => h.Html),
            SitePage page => page.Body.OfType<PageHtmlSegment>().Select(h => h.Html),
            _ => [],
        }).ToList();

        Assert.NotEmpty(segments);
        Assert.All(segments, html => Assert.Equal(html, BodyHtmlSanitizer.Sanitize(html).Value));
    }

    [Theory]
    [InlineData("using Ganss.Xss;", true)]
    [InlineData("using AngleSharp.Dom;", true)]
    [InlineData("var s = new HtmlSanitizer(options);", true)]
    [InlineData("var html = BodyHtmlSanitizer.Sanitize(text);", false)]
    public void The_library_scan_sees_a_use(string code, bool names) => Assert.Equal(names, HtmlLibrary().IsMatch(code));

    internal static void AssertOnlyTheAllowList(string html, string where)
    {
        var body = Parse(html);
        foreach (var element in body.QuerySelectorAll("*"))
        {
            Assert.True(element.NamespaceUri == NamespaceNames.HtmlUri, $"{where}: <{element.LocalName}> is not HTML.");
            Assert.True(Documented.TryGetValue(element.LocalName, out var allowed), $"{where}: <{element.LocalName}> is not allowed.");
            foreach (var attribute in element.Attributes)
            {
                Assert.True(allowed.Contains(attribute.Name), $"{where}: {attribute.Name} on <{element.LocalName}> is not allowed.");
                AssertSafeValue(element.LocalName, attribute.Name, attribute.Value, where);
            }
        }

        Assert.Empty(body.Descendants<IComment>());
    }

    internal static IElement Parse(string html) => new HtmlParser().ParseDocument("<!DOCTYPE html><html><body>" + html).Body!;

    // Independent of the allow-list's own rules: what each address may be, by the documented rule.
    private static void AssertSafeValue(string tag, string attribute, string value, string where)
    {
        if (attribute is "href" or "src" or "srcset")
        {
            var compact = new string([.. value.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c))]);
            Assert.DoesNotContain("javascript:", compact, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("data:", compact, StringComparison.OrdinalIgnoreCase);
        }

        switch (attribute)
        {
            case "href":
                Assert.Matches(@"\A(?:https://|http://|mailto:)[!-~]+\z", value);
                break;
            case "src" when tag == "iframe":
                Assert.Matches(@"\A(?:https://www\.youtube-nocookie\.com/embed/[A-Za-z0-9_-]{11}|https://player\.vimeo\.com/video/[1-9][0-9]*\?dnt=1)\z", value);
                break;
            case "src":
                Assert.Matches(@"\A/media/[A-Za-z0-9_-][A-Za-z0-9._/-]*\z", value);
                Assert.DoesNotContain("//", value, StringComparison.Ordinal);
                Assert.DoesNotContain("/.", value, StringComparison.Ordinal);
                break;
            case "srcset":
                foreach (var candidate in value.Split(", "))
                {
                    Assert.Matches(@"\A/media/[A-Za-z0-9_-][A-Za-z0-9._/-]* [1-9][0-9]*w\z", candidate);
                }

                break;
            case "class":
                Assert.Contains(value, tag == "aside" ? new[] { "tip", "note" } : ["image", "gallery", "video"]);
                break;
            case "id":
                Assert.Matches(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z", value);
                Assert.False(BodyAnchors.IsReserved(value), $"{where}: id {value} is the page's own.");
                break;
            case "sandbox":
                Assert.DoesNotContain("allow-top-navigation", value, StringComparison.Ordinal);
                Assert.DoesNotContain("allow-forms", value, StringComparison.Ordinal);
                break;
            default:
                break;
        }

        _ = where;
    }

    private static IEnumerable<(int Line, string Payload)> ReadCorpus()
    {
        var lines = File.ReadAllLines(CorpusPath);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || line.StartsWith("# ", StringComparison.Ordinal) || line == "#")
            {
                continue;
            }

            yield return (i + 1, Decode(line));
        }
    }

    private static string Decode(string line) => line
        .Replace("{LF}", "\n", StringComparison.Ordinal)
        .Replace("{CR}", "\r", StringComparison.Ordinal)
        .Replace("{TAB}", "\t", StringComparison.Ordinal)
        .Replace("{NUL}", ((char)0x0000).ToString(), StringComparison.Ordinal)
        .Replace("{FF}", ((char)0x000C).ToString(), StringComparison.Ordinal)
        .Replace("{VT}", ((char)0x000B).ToString(), StringComparison.Ordinal)
        .Replace("{NBSP}", ((char)0x00A0).ToString(), StringComparison.Ordinal)
        .Replace("{ZWSP}", ((char)0x200B).ToString(), StringComparison.Ordinal)
        .Replace("{BOM}", ((char)0xFEFF).ToString(), StringComparison.Ordinal);

    private static IEnumerable<FileInfo> SourceFiles(string source)
    {
        foreach (var project in new DirectoryInfo(source).GetDirectories("PantryPress.*").Where(d => d.Name != "PantryPress.Tests"))
        {
            var generated = new[] { Path.Combine(project.FullName, "bin"), Path.Combine(project.FullName, "obj") };
            foreach (var file in project.EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(f => f.Extension is ".cs" or ".csproj")
                .Where(f => !generated.Any(g => f.FullName.StartsWith(g + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
            {
                yield return file;
            }
        }
    }

    [GeneratedRegex(@"\bGanss\.Xss\b|\bAngleSharp\b|\bnew\s+HtmlSanitizer\b|\bHtmlSanitizerOptions\b")]
    private static partial Regex HtmlLibrary();

    [GeneratedRegex(@"PackageReference\s+Include=""(?:HtmlSanitizer|AngleSharp[\w.]*)""")]
    private static partial Regex HtmlPackage();

    [GeneratedRegex(@"\bnew\s+(?:Page)?HtmlSegment\s*\(|\b(?:Page)?HtmlSegment\??\s+\w+\s*=\s*new\s*\(")]
    private static partial Regex MakesHtmlSegment();

    private static string ThisDirectory([CallerFilePath] string thisFile = "") => Path.GetDirectoryName(thisFile)!;
}
