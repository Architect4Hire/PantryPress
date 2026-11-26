using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PantryPress.ApiService.Hosting;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;
using static PantryPress.Domain.Modules.Posts.Business.BlockDocumentReader;

namespace PantryPress.Tests.Posts;

// PP5.2 (POST-001, POST-002): the server's reader is the authority over a block document. It accepts the canonical form
// the editor writes and refuses everything else it can see, each failure at its own JSON path. Every refusal case below
// is built to fail one way only, so the test pins the path and the message. What the model binder settles first is
// BlockDocumentBindingTests'; depth and size, BlockDocumentLimitsTests'; the writer's bytes, BlockDocumentJsonTests'.
public sealed class BlockDocumentReaderTests
{
    /// <summary>
    /// The API's own reading of a body: ApiService's MVC JSON options, taken from its registration rather than copied, so a
    /// change there (duplicate keys, depth, unknown members) is a change here.
    /// </summary>
    internal static readonly JsonSerializerOptions Json = ApiJson();

    private static JsonSerializerOptions ApiJson()
    {
        var services = new ServiceCollection();
        services.AddApiControllers();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>().Value.JsonSerializerOptions;
    }

    internal const string Id1 = "3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b";
    internal const string Id2 = "0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e";

    internal const string Hi = """{"type":"text","text":"Hi"}""";
    internal const string Para = """{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}""";
    internal const string Empty = """{"type":"paragraph"}""";
    internal const string Bold = """{"type":"bold"}""";
    internal const string Italic = """{"type":"italic"}""";
    internal const string Item = """{"type":"listItem","content":[{"type":"paragraph"}]}""";

    internal static string Doc(params string[] blocks) =>
        """{"version":1,"doc":{"type":"doc","content":[""" + string.Join(",", blocks) + "]}}";

    internal static BlockDocumentInput Input(string json) => JsonSerializer.Deserialize<BlockDocumentInput>(json, Json)!;

    internal static (BlockDocument? Document, List<(string Path, string Message)> Failures) Read(string json, string prefix = "")
    {
        var failures = new List<(string, string)>();
        var document = BlockDocumentReader.Read(Input(json), prefix, (path, message) => failures.Add((path, message)));
        return (document, failures);
    }

    internal static string P(params string[] runs) => """{"type":"paragraph","content":[""" + string.Join(",", runs) + "]}";

    internal static string Run(string text, params string[] marks) => marks.Length == 0
        ? $$$"""{"type":"text","text":{{{JsonSerializer.Serialize(text)}}}}"""
        : $$$"""{"type":"text","marks":[{{{string.Join(",", marks)}}}],"text":{{{JsonSerializer.Serialize(text)}}}}""";

    internal static string Link(string href) => $$$"""{"type":"link","attrs":{"href":{{{JsonSerializer.Serialize(href)}}}}}""";

    internal static string Image(string mediaId = Id1, string alt = "A pie") =>
        $$$"""{"type":"image","attrs":{"mediaId":{{{JsonSerializer.Serialize(mediaId)}}},"alt":{{{JsonSerializer.Serialize(alt)}}}}}""";

    internal static string Card(string recipeId) => $$$"""{"type":"recipeCard","attrs":{"recipeId":"{{{recipeId}}}"}}""";

    internal static string Video(string provider, string videoId) =>
        $$$"""{"type":"video","attrs":{"provider":"{{{provider}}}","videoId":"{{{videoId}}}"}}""";

    internal static string Gallery(params string[] ids) =>
        """{"type":"gallery","attrs":{"images":[""" + string.Join(",", ids.Select(id => $$$"""{"mediaId":"{{{id}}}","alt":""}""")) + "]}}";

    internal static string Bullet(string? nested = null) => nested is null
        ? """{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph"}]}]}"""
        : $$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph"},{{{nested}}}]}]}""";

    /// <summary>A JSON string escape for one UTF-16 code unit, built at run time so the source holds no such escape.</summary>
    internal static string Escape(int codeUnit) => "\\" + "u" + codeUnit.ToString("x4", CultureInfo.InvariantCulture);

    internal static string NthId(int n) => new Guid(n, 0, 0, new byte[8]).ToString("D");

    // ---- What is accepted ----

    [Fact]
    public void A_document_of_every_block_reads_and_writes_back_unchanged()
    {
        var json = Doc(
            """{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Apple pie"}]}""",
            P(Run("A "), Run("bold", Bold), Run(" and "), Run("both", Bold, Italic), Run(" and "), Run("a link", Link("https://example.com/"), Italic)),
            Empty,
            """{"type":"heading","attrs":{"level":3}}""",
            Image(),
            Gallery(Id1, Id2),
            Bullet(Bullet(Bullet())),
            """{"type":"orderedList","attrs":{"start":3},"content":[{"type":"listItem","content":[{"type":"paragraph"}]}]}""",
            """{"type":"blockquote","content":[{"type":"paragraph"}]}""",
            $$$"""{"type":"callout","attrs":{"kind":"tip"},"content":[{{{Para}}},{{{Bullet()}}}]}""",
            $$$"""{"type":"callout","attrs":{"kind":"note"},"content":[{{{Para}}}]}""",
            Video("youtube", "dQw4w9WgXcQ"),
            Video("vimeo", "76979871"),
            Card(Id1),
            """{"type":"horizontalRule"}""");

        var (document, failures) = Read(json);

        Assert.Empty(failures);
        Assert.NotNull(document);
        Assert.Equal(json, BlockDocumentJson.Write(document));
    }

    [Fact]
    public void The_typed_document_says_what_the_json_says()
    {
        var (document, _) = Read(Doc(
            P(Run("Hi "), Run("there", Link("mailto:a@example.com"), Bold)),
            """{"type":"heading","attrs":{"level":3},"content":[{"type":"text","text":"Crust"}]}""",
            Video("vimeo", "42"),
            Card(Id2)));

        Assert.NotNull(document);
        var paragraph = Assert.IsType<ParagraphBlock>(document.Blocks[0]);
        Assert.Equal([new TextRun("Hi ", null, false, false), new TextRun("there", "mailto:a@example.com", true, false)], paragraph.Text);
        Assert.Equal(new HeadingBlock(3, "Crust"), document.Blocks[1]);
        Assert.Equal(new VideoBlock(VideoProvider.Vimeo, "42"), document.Blocks[2]);
        Assert.Equal(new RecipeCardBlock(Guid.Parse(Id2)), document.Blocks[3]);
    }

    // The default encoder escapes text outside ASCII; the meaning, and so a round trip, is unchanged.
    [Fact]
    public void Text_outside_ascii_is_kept_exactly_and_written_the_same_way_every_time()
    {
        var words = "Crème brûlée, 2½ cups, 🍎 & <tips>";
        var (document, failures) = Read(Doc(P(Run(words))));

        Assert.Empty(failures);
        Assert.Equal(words, Assert.IsType<ParagraphBlock>(document!.Blocks[0]).Text[0].Text);
        var written = BlockDocumentJson.Write(document);
        Assert.Equal(written, BlockDocumentJson.Write(Read(written).Document!));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Doc(P(Run(words)))), JsonNode.Parse(written)));
        Assert.All(written, c => Assert.True(c < 128));
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/a/b?c=d&e=f#g")]
    [InlineData("https://example.com:8443/path")]
    [InlineData("https://xn--bcher-kva.example/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://example.com/@baker/pies")]
    [InlineData("mailto:baker@example.com")]
    [InlineData("mailto:a@example.com,b@example.com?subject=Pie&body=Hello")]
    [InlineData("https://example.com/it's-pie%20time?a=%22b%22")]
    public void A_link_to_a_web_or_mail_address_is_kept(string href)
    {
        var json = Doc(P(Run("x", Link(href))));
        var (document, failures) = Read(json);

        Assert.Empty(failures);
        Assert.Equal(href, Assert.IsType<ParagraphBlock>(document!.Blocks[0]).Text[0].Link);
        Assert.Equal(json, BlockDocumentJson.Write(document));
    }

    [Fact]
    public void Neighbouring_runs_with_different_links_stay_two_runs()
    {
        var json = Doc(P(Run("a", Link("https://a.example/")), Run("b", Link("https://b.example/"))));
        var (document, failures) = Read(json);

        Assert.Empty(failures);
        Assert.Equal(2, Assert.IsType<ParagraphBlock>(document!.Blocks[0]).Text.Count);
        Assert.Equal(json, BlockDocumentJson.Write(document));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox")]
    [InlineData("HTTPS://example.com/")]
    [InlineData("Https://example.com/")]
    [InlineData("ftp://example.com/")]
    [InlineData("tel:+15551234")]
    [InlineData("/relative/path")]
    [InlineData("//example.com/")]
    [InlineData("example.com")]
    [InlineData("https://")]
    [InlineData("https:///path")]
    [InlineData("https://user@example.com/")]
    [InlineData("https://bank.example:pass@evil.example/")]
    [InlineData(" https://example.com/")]
    [InlineData("https://example.com/a b")]
    [InlineData("https://example.com/\tx")]
    [InlineData("https://example.com\\@evil.example/")]
    [InlineData("https://exämple.com/")]
    [InlineData("https://[::1/")]
    [InlineData("mailto:")]
    [InlineData("mailto:?subject=Pie")]
    [InlineData("mailto:nobody")]
    [InlineData("mailto:@example.com")]
    [InlineData("mailto:me@")]
    [InlineData("mailto:a@b@example.com")]
    [InlineData("mailto:a@example.com,")]
    [InlineData("")]
    [InlineData("https://example.com/\x7F")]
    [InlineData("java\nscript:alert(1)")]
    [InlineData("\0https://example.com/")]
    [InlineData("MAILTO:a@example.com")]
    [InlineData("Mailto:a@example.com")]
    [InlineData("https:example.com")]
    [InlineData("http:/example.com")]
    [InlineData("https://example.com:65536/")]
    [InlineData("mailto://evil.example/@x")]
    [InlineData("https://example.com/\"onmouseover=\"alert(1)")]
    [InlineData("https://example.com/<script>")]
    [InlineData("https://example.com/a>b")]
    [InlineData("https://example.com/a`b")]
    [InlineData("https://example.com/{x}")]
    [InlineData("https://example.com/a|b")]
    [InlineData("https://example.com/a^b")]
    [InlineData("mailto:\"onmouseover=alert(1)\"@example.com")]
    public void A_link_to_anything_else_is_refused(string href) =>
        AssertOneFailure(Doc(P(Run("x", Link(href)))), "doc.content[0].content[0].marks[0].attrs.href", BadLink);

    [Fact]
    public void A_link_is_at_most_2048_characters()
    {
        var longest = "https://example.com/" + new string('a', BlockDocumentLimits.MaxLinkLength - 20);
        Assert.Empty(Read(Doc(P(Run("x", Link(longest))))).Failures);

        AssertOneFailure(Doc(P(Run("x", Link(longest + "a")))), "doc.content[0].content[0].marks[0].attrs.href", LinkTooLong);
    }

    [Fact]
    public void Lists_nest_three_deep_and_a_numbered_list_may_start_at_9999()
    {
        Assert.Empty(Read(Doc(Bullet(Bullet(Bullet())))).Failures);
        Assert.Empty(Read(Doc($$$"""{"type":"orderedList","attrs":{"start":9999},"content":[{{{Item}}}]}""")).Failures);
    }

    [Fact]
    public void An_empty_description_and_one_of_500_characters_are_kept()
    {
        Assert.Empty(Read(Doc(Image(alt: ""))).Failures);
        Assert.Empty(Read(Doc(Image(alt: new string('a', BlockDocumentLimits.MaxAltLength)))).Failures);
    }

    [Fact]
    public void A_gallery_holds_2_to_24_photos_and_a_post_10_recipe_cards()
    {
        Assert.Empty(Read(Doc(Gallery([.. Enumerable.Range(1, BlockDocumentLimits.MaxGalleryImages).Select(NthId)]))).Failures);
        Assert.Empty(Read(Doc([.. Enumerable.Range(1, BlockDocumentLimits.MaxRecipeCards).Select(n => Card(NthId(n)))])).Failures);
    }

    [Fact]
    public void A_post_of_the_largest_size_is_kept()
    {
        Assert.Empty(Read(Doc([.. Enumerable.Repeat(Empty, BlockDocumentLimits.MaxTopLevelBlocks)])).Failures);
        Assert.Empty(Read(Doc(P(Run(new string('a', BlockDocumentLimits.MaxTextLength))))).Failures);
    }

    [Theory]
    [InlineData("youtube", "dQw4w9WgXcQ")]
    [InlineData("youtube", "a-b_c-d_e-f")]
    [InlineData("vimeo", "1")]
    [InlineData("vimeo", "123456789012")]
    public void A_video_is_a_host_and_an_id_of_that_hosts_shape(string provider, string videoId) =>
        Assert.Empty(Read(Doc(Video(provider, videoId))).Failures);

    [Fact]
    public void A_tab_in_text_is_kept()
    {
        Assert.Empty(Read(Doc(P(Run("a\tb")))).Failures);
    }

    // ---- What is refused, one way each ----

    public static TheoryData<string, string, string> Refusals => new()
    {
        // The envelope.
        { """{"version":2,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""", "version", UnknownVersion },
        { """{"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""", "version", UnknownVersion },
        { """{"version":1}""", "doc", NoContent },
        { """{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]},"html":"<p>x</p>"}""", "html", NotOurs },
        { """{"version":1,"doc":{"type":"document","content":[{"type":"paragraph"}]}}""", "doc.type", NotOurs },
        { """{"version":1,"doc":{"type":"doc","content":[]}}""", "doc.content", NotOurs },
        { """{"version":1,"doc":{"type":"doc"}}""", "doc.content", NotOurs },
        { """{"version":1,"doc":{"type":"doc","attrs":{"lang":"en"},"content":[{"type":"paragraph"}]}}""", "doc.attrs", NotOurs },

        // Blocks the schema does not have, or not here.
        { Doc("""{"type":"iframe","attrs":{"src":"https://evil.example/"}}"""), "doc.content[0].type", NotOurs },
        { Doc("""{"type":"html","text":"<script>alert(1)</script>"}"""), "doc.content[0].type", NotOurs },
        { Doc("""{"type":"table","content":[]}"""), "doc.content[0].type", NotOurs },
        { Doc("""{"type":"Paragraph"}"""), "doc.content[0].type", NotOurs },
        { Doc(Hi), "doc.content[0].type", NotOurs },
        { Doc(Item), "doc.content[0].type", NotOurs },
        { Doc("""{"content":[]}"""), "doc.content[0].type", NotOurs },
        { Doc("null"), "doc.content[0]", NotOurs },

        // A paragraph's own shape.
        { Doc("""{"type":"paragraph","style":"color:red"}"""), "doc.content[0].style", NotOurs },
        { Doc("""{"type":"paragraph","attrs":{"textAlign":"center"}}"""), "doc.content[0].attrs", NotOurs },
        { Doc("""{"type":"paragraph","content":[]}"""), "doc.content[0].content", NotOurs },
        { Doc("""{"type":"paragraph","text":"x"}"""), "doc.content[0].text", NotOurs },
        { Doc("""{"type":"paragraph","marks":[{"type":"bold"}]}"""), "doc.content[0].marks", NotOurs },
        { Doc(P(Image())), "doc.content[0].content[0].type", NotOurs },
        { Doc(P("""{"type":"hardBreak"}""")), "doc.content[0].content[0].type", NotOurs },
        { Doc(P("null")), "doc.content[0].content[0]", NotOurs },

        // Text runs.
        { Doc(P("""{"type":"text","text":""}""")), "doc.content[0].content[0].text", NotOurs },
        { Doc(P("""{"type":"text"}""")), "doc.content[0].content[0].text", NotOurs },
        { Doc(P("""{"type":"text","text":"a\nb"}""")), "doc.content[0].content[0].text", Broken },
        { Doc(P("""{"type":"text","text":"a""" + Escape(0x07) + "b\"}")), "doc.content[0].content[0].text", Broken },
        { Doc(P("""{"type":"text","text":"a""" + Escape(0x85) + "b\"}")), "doc.content[0].content[0].text", Broken },
        { Doc(P("""{"type":"text","attrs":{},"text":"x"}""")), "doc.content[0].content[0].attrs", NotOurs },
        { Doc(P("""{"type":"text","content":[],"text":"x"}""")), "doc.content[0].content[0].content", NotOurs },
        { Doc(P("""{"type":"text","text":"x","style":"x"}""")), "doc.content[0].content[0].style", NotOurs },
        { Doc(P(Run("a"), Run("b"))), "doc.content[0].content[1]", NotOurs },
        { Doc(P(Run("a", Bold), Run("b", Bold))), "doc.content[0].content[1]", NotOurs },
        { Doc(P(Run("a", Link("https://a.example/")), Run("b", Link("https://a.example/")))), "doc.content[0].content[1]", NotOurs },

        // Marks.
        { Doc(P(Run("x", """{"type":"underline"}"""))), "doc.content[0].content[0].marks[0].type", NotOurs },
        { Doc(P(Run("x", """{"type":"textStyle","attrs":{"color":"red"}}"""))), "doc.content[0].content[0].marks[0].type", NotOurs },
        { Doc(P(Run("x", "null"))), "doc.content[0].content[0].marks[0]", NotOurs },
        { Doc(P(Run("x", Italic, Bold))), "doc.content[0].content[0].marks[1]", NotOurs },
        { Doc(P(Run("x", Bold, Link("https://a.example/")))), "doc.content[0].content[0].marks[1]", NotOurs },
        { Doc(P(Run("x", Bold, Bold))), "doc.content[0].content[0].marks[1]", NotOurs },
        { Doc(P("""{"type":"text","marks":[],"text":"x"}""")), "doc.content[0].content[0].marks", NotOurs },
        { Doc(P(Run("x", """{"type":"bold","attrs":{}}"""))), "doc.content[0].content[0].marks[0].attrs", NotOurs },
        { Doc(P(Run("x", """{"type":"italic","rel":"x"}"""))), "doc.content[0].content[0].marks[0].rel", NotOurs },
        { Doc(P(Run("x", """{"type":"link"}"""))), "doc.content[0].content[0].marks[0].attrs", NotOurs },
        { Doc(P(Run("x", """{"type":"link","attrs":{"href":"https://a.example/","target":"_blank"}}"""))), "doc.content[0].content[0].marks[0].attrs.target", NotOurs },
        { Doc(P(Run("x", """{"type":"link","attrs":{"href":"https://a.example/","rel":"noopener"}}"""))), "doc.content[0].content[0].marks[0].attrs.rel", NotOurs },
        { Doc(P(Run("x", """{"type":"link","attrs":{"href":7}}"""))), "doc.content[0].content[0].marks[0].attrs.href", NotOurs },
        { Doc(P(Run("x", """{"type":"link","attrs":{}}"""))), "doc.content[0].content[0].marks[0].attrs.href", NotOurs },

        // Headings.
        { Doc("""{"type":"heading","attrs":{"level":1}}"""), "doc.content[0].attrs.level", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":4}}"""), "doc.content[0].attrs.level", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":"2"}}"""), "doc.content[0].attrs.level", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":2.0}}"""), "doc.content[0].attrs.level", NotOurs },
        { Doc("""{"type":"heading"}"""), "doc.content[0].attrs", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":2,"id":"intro"}}"""), "doc.content[0].attrs.id", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":2},"content":[{"type":"text","marks":[{"type":"bold"}],"text":"x"}]}"""), "doc.content[0].content[0].marks", NotOurs },
        { Doc("""{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"a"},{"type":"text","text":"b"}]}"""), "doc.content[0].content[1]", NotOurs },

        // Lists.
        { Doc("""{"type":"bulletList","content":[]}"""), "doc.content[0].content", NotOurs },
        { Doc("""{"type":"bulletList"}"""), "doc.content[0].content", NotOurs },
        { Doc($$$"""{"type":"bulletList","attrs":{"tight":true},"content":[{{{Item}}}]}"""), "doc.content[0].attrs", NotOurs },
        { Doc($$$"""{"type":"orderedList","content":[{{{Item}}}]}"""), "doc.content[0].attrs", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":1,"type":null},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.type", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":0},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.start", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":10000},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.start", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{{{Para}}}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc("""{"type":"bulletList","content":[null]}"""), "doc.content[0].content[0]", NotOurs },
        { Doc("""{"type":"bulletList","content":[{"type":"listItem"}]}"""), "doc.content[0].content[0].content", NotOurs },
        { Doc("""{"type":"bulletList","content":[{"type":"listItem","content":[]}]}"""), "doc.content[0].content[0].content", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Bullet()}}}]}]}"""), "doc.content[0].content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Para}}},{{{Para}}}]}]}"""), "doc.content[0].content[0].content[1].type", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Para}}},{{{Image()}}}]}]}"""), "doc.content[0].content[0].content[1].type", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Para}}},{{{Bullet()}}},{{{Bullet()}}}]}]}"""), "doc.content[0].content[0].content", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","attrs":{"checked":true},"content":[{{{Para}}}]}]}"""), "doc.content[0].content[0].attrs", NotOurs },
        { Doc(Bullet(Bullet(Bullet(Bullet())))), "doc.content[0].content[0].content[1].content[0].content[1].content[0].content[1]", ListTooDeep },

        // Quotes and callouts.
        { Doc("""{"type":"blockquote","content":[]}"""), "doc.content[0].content", NotOurs },
        { Doc("""{"type":"blockquote","content":[{"type":"heading","attrs":{"level":2}}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"blockquote","content":[{"type":"blockquote","content":[{{{Para}}}]}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"blockquote","content":[{{{Bullet()}}}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"warning"},"content":[{{{Para}}}]}"""), "doc.content[0].attrs.kind", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"Tip"},"content":[{{{Para}}}]}"""), "doc.content[0].attrs.kind", NotOurs },
        { Doc($$$"""{"type":"callout","content":[{{{Para}}}]}"""), "doc.content[0].attrs", NotOurs },
        { Doc("""{"type":"callout","attrs":{"kind":"tip"}}"""), "doc.content[0].content", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"tip"},"content":[{{{Card(Id1)}}}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"tip"},"content":[{{{Image()}}}]}"""), "doc.content[0].content[0].type", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"tip"},"content":[{"type":"callout","attrs":{"kind":"note"},"content":[{{{Para}}}]}]}"""), "doc.content[0].content[0].type", NotOurs },

        // Photos.
        { Doc(Image(mediaId: Id1.ToUpperInvariant())), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc(Image(mediaId: "{" + Id1 + "}")), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc(Image(mediaId: Id1.Replace("-", string.Empty, StringComparison.Ordinal))), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc(Image(mediaId: "00000000-0000-0000-0000-000000000000")), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc(Image(mediaId: "../../etc/passwd")), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc($$$"""{"type":"image","attrs":{"mediaId":42,"alt":""}}"""), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc($$$"""{"type":"image","attrs":{"mediaId":"{{{Id1}}}"}}"""), "doc.content[0].attrs.alt", NotOurs },
        { Doc($$$"""{"type":"image","attrs":{"mediaId":"{{{Id1}}}","alt":null}}"""), "doc.content[0].attrs.alt", NotOurs },
        { Doc($$$"""{"type":"image","attrs":{"mediaId":"{{{Id1}}}","alt":"","src":"https://hotlink.example/a.jpg"}}"""), "doc.content[0].attrs.src", NotOurs },
        { Doc($$$"""{"type":"image","attrs":{"mediaId":"{{{Id1}}}","alt":""},"content":[{{{Para}}}]}"""), "doc.content[0].content", NotOurs },
        { Doc(Image(alt: "two\nlines")), "doc.content[0].attrs.alt", AltBroken },
        { Doc(Image(alt: new string('a', BlockDocumentLimits.MaxAltLength + 1))), "doc.content[0].attrs.alt", AltTooLong },
        { Doc(Gallery(Id1)), "doc.content[0].attrs.images", GalleryCount },
        { Doc(Gallery([.. Enumerable.Range(1, BlockDocumentLimits.MaxGalleryImages + 1).Select(NthId)])), "doc.content[0].attrs.images", GalleryCount },
        { Doc(Gallery(Id1, Id2, Id1)), "doc.content[0].attrs.images[2].mediaId", GalleryTwice },
        { Doc("""{"type":"gallery","attrs":{"images":"all"}}"""), "doc.content[0].attrs.images", NotOurs },
        { Doc(Gallery(Id1, Id2).Replace("\"images\":", "\"mediaIds\":[],\"images\":", StringComparison.Ordinal)), "doc.content[0].attrs.mediaIds", NotOurs },
        { Doc($$$"""{"type":"gallery","attrs":{"images":["{{{Id1}}}",{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0]", NotOurs },
        { Doc($$$"""{"type":"gallery","attrs":{"images":[{"mediaId":"{{{Id1}}}","alt":"","src":"x"},{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0].src", NotOurs },
        { Doc($$$"""{"type":"gallery","attrs":{"images":[{"mediaId":"{{{Id1}}}"},{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0].alt", NotOurs },

        // Videos.
        { Doc(Video("dailymotion", "x7tgad0")), "doc.content[0].attrs.provider", BadVideo },
        { Doc(Video("YouTube", "dQw4w9WgXcQ")), "doc.content[0].attrs.provider", BadVideo },
        { Doc(Video("youtube", "dQw4w9WgXc")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("youtube", "dQw4w9WgXcQQ")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("youtube", "dQw4w9/gXcQ")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("vimeo", "0123")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("vimeo", "12a")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("vimeo", "1234567890123")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc("""{"type":"video","attrs":{"provider":"vimeo","videoId":42}}"""), "doc.content[0].attrs.videoId", BadVideo },
        { Doc("""{"type":"video","attrs":{"provider":"youtube","videoId":"dQw4w9WgXcQ","url":"https://evil.example/"}}"""), "doc.content[0].attrs.url", NotOurs },

        // Recipe cards and dividers.
        { Doc(Card("rcp_1")), "doc.content[0].attrs.recipeId", NotOurs },
        { Doc(Card(Id1), Card(Id1)), "doc.content[1].attrs.recipeId", RecipeTwice },
        { Doc([.. Enumerable.Range(1, BlockDocumentLimits.MaxRecipeCards + 1).Select(n => Card(NthId(n)))]), "doc.content[10]", TooManyRecipeCards },
        { Doc("""{"type":"horizontalRule","attrs":{}}"""), "doc.content[0].attrs", NotOurs },

        // Branches each refused once more (the test-gap review).
        { Doc("""{"type":"bulletList","content":[{"type":"listItem","content":[null]}]}"""), "doc.content[0].content[0].content[0]", NotOurs },
        { Doc($$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Para}}},null]}]}"""), "doc.content[0].content[0].content[1]", NotOurs },
        { Doc("""{"type":"blockquote"}"""), "doc.content[0].content", NotOurs },
        { Doc($$$"""{"type":"blockquote","content":[{{{Para}}},null]}"""), "doc.content[0].content[1]", NotOurs },
        { Doc("""{"type":"callout","attrs":{"kind":"tip"},"content":[]}"""), "doc.content[0].content", NotOurs },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"tip"},"content":[null,{{{Para}}}]}"""), "doc.content[0].content[0]", NotOurs },
        { Doc($$$"""{"type":"gallery","attrs":{"images":[{"alt":""},{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0].mediaId", NotOurs },
        { Doc("""{"type":"gallery","attrs":{"images":[]}}"""), "doc.content[0].attrs.images", GalleryCount },
        { Doc("""{"type":"image","attrs":{"alt":""}}"""), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc("""{"type":"video","attrs":{"provider":"youtube"}}"""), "doc.content[0].attrs.videoId", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":"3"},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.start", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":1.5},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.start", NotOurs },
        { Doc($$$"""{"type":"orderedList","attrs":{"start":-1},"content":[{{{Item}}}]}"""), "doc.content[0].attrs.start", NotOurs },
        { Doc(P(Run("x", """{"type":"italic","attrs":{}}"""))), "doc.content[0].content[0].marks[0].attrs", NotOurs },
        { Doc(P(Run("x", """{"attrs":{"href":"https://a.example/"}}"""))), "doc.content[0].content[0].marks[0].type", NotOurs },
        { """{"version":1,"doc":{"content":[{"type":"paragraph"}]}}""", "doc.type", NotOurs },
        { """{"version":1,"doc":null}""", "doc", NoContent },
        { Doc(Video("vimeo", "١٢٣")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("vimeo", "１２３")), "doc.content[0].attrs.videoId", BadVideo },
        { Doc(Video("youtube", "dQw4w9WgXcé")), "doc.content[0].attrs.videoId", BadVideo },

        // Size.
        { Doc([.. Enumerable.Repeat(Empty, BlockDocumentLimits.MaxTopLevelBlocks + 1)]), "doc.content", TooLong },
        { Doc(P(Run(new string('a', BlockDocumentLimits.MaxTextLength + 1)))), "doc", TooLong },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_document_the_editor_cannot_write_is_refused_at_its_path(string json, string path, string message) =>
        AssertOneFailure(json, path, message);

    [Fact]
    public void A_post_of_more_than_20000_parts_is_refused()
    {
        // 1,000 paragraphs of 20 runs each: 21,000 nodes, inside every other limit.
        var paragraph = P([.. Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? Run("a") : Run("b", Bold))]);

        AssertOneFailure(Doc([.. Enumerable.Repeat(paragraph, BlockDocumentLimits.MaxTopLevelBlocks)]), "doc", TooLong);
    }

    // Over the API, a broken character is refused by the JSON reader before this runs; a caller in process gets the same.
    [Fact]
    public void Half_of_a_surrogate_pair_is_refused()
    {
        var input = new BlockDocumentInput(
            1,
            new BlockNodeInput("doc", null, [new BlockNodeInput("paragraph", null, [new BlockNodeInput("text", null, null, null, "a" + (char)0xD800)], null, null)], null, null));
        var failures = new List<(string, string)>();

        Assert.Null(BlockDocumentReader.Read(input, string.Empty, (path, message) => failures.Add((path, message))));
        Assert.Equal([("doc.content[0].content[0].text", Broken)], failures);
    }

    [Fact]
    public void Over_the_api_a_broken_character_never_reaches_the_reader() =>
        Assert.ThrowsAny<JsonException>(() => Input(Doc(P("""{"type":"text","text":"a""" + Escape(0xD800) + "\"}"))));

    [Fact]
    public void Failures_carry_the_callers_prefix() =>
        Assert.Equal([("body.doc.content[0].type", NotOurs)], Read(Doc("""{"type":"iframe"}"""), "body.").Failures);

    [Fact]
    public void At_most_50_failures_are_reported_and_the_document_is_still_refused()
    {
        var (document, failures) = Read(Doc([.. Enumerable.Repeat("""{"type":"iframe"}""", 60)]));

        Assert.Null(document);
        Assert.Equal(BlockDocumentLimits.MaxReportedFailures, failures.Count);
    }

    [Fact]
    public void Every_failure_in_a_document_is_reported_not_only_the_first()
    {
        var (_, failures) = Read(Doc("""{"type":"iframe"}""", P(Run("x", Link("javascript:alert(1)"))), Video("vimeo", "0")));

        Assert.Equal(
            [
                ("doc.content[0].type", NotOurs),
                ("doc.content[1].content[0].marks[0].attrs.href", BadLink),
                ("doc.content[2].attrs.videoId", BadVideo),
            ],
            failures);
    }

    [Fact]
    public void The_messages_name_the_limits_they_enforce()
    {
        Assert.Contains(BlockDocumentLimits.MaxLinkLength.ToString("N0", CultureInfo.InvariantCulture), LinkTooLong, StringComparison.Ordinal);
        Assert.Contains($" {BlockDocumentLimits.MaxAltLength} ", AltTooLong, StringComparison.Ordinal);
        Assert.Contains($"{BlockDocumentLimits.MinGalleryImages} to {BlockDocumentLimits.MaxGalleryImages}", GalleryCount, StringComparison.Ordinal);
        Assert.Contains($" {BlockDocumentLimits.MaxRecipeCards} ", TooManyRecipeCards, StringComparison.Ordinal);
        Assert.Contains($" {BlockDocumentLimits.MaxListDepth} ", ListTooDeep, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_validator_registered_for_the_routes_reports_every_failure_at_its_path()
    {
        using var provider = new ServiceCollection().AddPosts().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IValidator<BlockDocumentInput>>();

        var error = await validator.CheckAsync(Input(Doc(P(Run("x", Link("javascript:x"))), Video("vimeo", "0"))), CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal(
            new Dictionary<string, string[]>
            {
                ["doc.content[0].content[0].marks[0].attrs.href"] = [BadLink],
                ["doc.content[1].attrs.videoId"] = [BadVideo],
            },
            error.Fields);
        Assert.Null(await validator.CheckAsync(Input(Doc(Para)), CancellationToken.None));
    }

    [Fact]
    public void Several_unknown_keys_are_each_named_in_ordinal_order() =>
        Assert.Equal(
            [("doc.content[0].Zeta", NotOurs), ("doc.content[0].alpha", NotOurs), ("doc.content[0].beta", NotOurs)],
            Read(Doc("""{"type":"paragraph","beta":1,"Zeta":2,"alpha":3}""")).Failures);

    [Fact]
    public void The_validators_check_reports_each_failure_under_the_callers_prefix()
    {
        var failures = new List<FluentValidation.Results.ValidationFailure>();

        BlockDocumentInputValidator.Check(Input(Doc("""{"type":"iframe"}""", Video("vimeo", "0"))), "body.", failures.Add);

        Assert.Equal(
            [("body.doc.content[0].type", NotOurs), ("body.doc.content[1].attrs.videoId", BadVideo)],
            failures.Select(f => (f.PropertyName, f.ErrorMessage)));
    }

    private static void AssertOneFailure(string json, string path, string message)
    {
        var (document, failures) = Read(json);

        Assert.Null(document);
        Assert.Equal([(path, message)], failures);
    }
}
