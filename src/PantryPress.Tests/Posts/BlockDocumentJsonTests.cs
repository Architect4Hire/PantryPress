using System.Globalization;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using static PantryPress.Tests.Posts.BlockDocumentReaderTests;

namespace PantryPress.Tests.Posts;

// PP5.2: the canonical writer. Its bytes become every revision's hash (PP5.4), so they are pinned here exactly - escapes
// and all - and edited by hand only, never re-approved in bulk. It writes only what the schema allows: a document built in
// code that breaks the schema is a bug in its maker, and is refused rather than stored.
public sealed class BlockDocumentJsonTests
{
    /// <summary>The escape the writer uses for one UTF-16 code unit: upper-case hex, built at run time.</summary>
    private static string U(int codeUnit) => "\\" + "u" + codeUnit.ToString("X4", CultureInfo.InvariantCulture);

    [Fact]
    public void The_canonical_bytes_are_pinned()
    {
        var words = "Crème " + "½ " + char.ConvertFromUtf32(0x1F34E) + " <b> & 'it' \"so\" + \\ done";
        var json = Doc(P(Run(words, Link("https://example.com/?a=1&b=2"))), Image(alt: "Pie à la mode"));

        var written = BlockDocumentJson.Write(Read(json).Document!);

        var expected =
            """{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","marks":[{"type":"link","attrs":{"href":"https://example.com/?a=1"""
            + U(0x26) + "b=2\"}}],\"text\":\"Cr" + U(0xE8) + "me " + U(0xBD) + " " + U(0xD83C) + U(0xDF4E) + " " + U(0x3C) + "b" + U(0x3E)
            + " " + U(0x26) + " " + U(0x27) + "it" + U(0x27) + " " + U(0x22) + "so" + U(0x22) + " " + U(0x2B) + " \\\\ done\"}]},"
            + "{\"type\":\"image\",\"attrs\":{\"mediaId\":\"" + Id1 + "\",\"alt\":\"Pie " + U(0xE0) + " la mode\"}}]}}";
        Assert.Equal(expected, written);
    }

    [Fact]
    public void The_same_document_gives_the_same_bytes_whatever_order_it_arrived_in()
    {
        var canonical = Doc(P(Run("x", Link("https://a.example/"), Bold)), Image());
        const string shuffled = """
            {"doc":{"content":[
              {"content":[{"text":"x","marks":[{"attrs":{"href":"https://a.example/"},"type":"link"},{"type":"bold"}],"type":"text"}],"type":"paragraph"},
              {"attrs":{"alt":"A pie","mediaId":"3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b"},"type":"image"}],
             "type":"doc"},"version":1}
            """;

        Assert.Equal(canonical, BlockDocumentJson.Write(Read(shuffled).Document!));
        Assert.Equal(BlockDocumentJson.WriteUtf8(Read(canonical).Document!), BlockDocumentJson.WriteUtf8(Read(shuffled).Document!));
    }

    private sealed record AlienBlock : Block;

    private static readonly Dictionary<string, BlockDocument> HandBuilt = new(StringComparer.Ordinal)
    {
        ["a javascript link"] = new([new ParagraphBlock([new TextRun("x", "javascript:alert(1)", false, false)])]),
        ["a level 1 heading"] = new([new HeadingBlock(1, "Title")]),
        ["a video id with a quote"] = new([new VideoBlock(VideoProvider.Youtube, "a\"onload=x")]),
        ["an empty run"] = new([new ParagraphBlock([new TextRun(string.Empty, null, false, false)])]),
        ["two runs with the same marks"] = new([new ParagraphBlock([new TextRun("a", null, true, false), new TextRun("b", null, true, false)])]),
        ["a recipe card in a callout"] = new([new CalloutBlock(CalloutKind.Tip, [new RecipeCardBlock(Guid.Parse(Id1))])]),
        ["an empty photo id"] = new([new ImageBlock(new BlockImage(Guid.Empty, string.Empty))]),
        ["a gallery of one"] = new([new GalleryBlock([new BlockImage(Guid.Parse(Id1), string.Empty)])]),
        ["a list too deep"] = new([Deep(4)]),
        ["no blocks"] = new([]),
        ["a callout kind with no name"] = new([new CalloutBlock((CalloutKind)99, [new ParagraphBlock([])])]),
        ["a video host with no name"] = new([new VideoBlock((VideoProvider)99, "1")]),
        ["a block the writer does not know"] = new([new AlienBlock()]),
    };

    public static TheoryData<string> HandBuiltNames => [.. HandBuilt.Keys];

    [Theory]
    [MemberData(nameof(HandBuiltNames))]
    public void A_document_built_in_code_that_breaks_the_schema_is_never_written(string name) =>
        Assert.Throws<InvalidOperationException>(() => BlockDocumentJson.WriteUtf8(HandBuilt[name]));

    private static ListBlock Deep(int depth) => new BulletListBlock(
        [new ListItem(new ParagraphBlock([]), depth > 1 ? Deep(depth - 1) : null)]);

    private static readonly Block[] OneOfEach =
    [
        new ParagraphBlock([new TextRun("x", "mailto:a@example.com", true, true)]),
        new HeadingBlock(2, "Crust"),
        new BulletListBlock([new ListItem(new ParagraphBlock([]), null)]),
        new OrderedListBlock(4, [new ListItem(new ParagraphBlock([]), Deep(2))]),
        new QuoteBlock([new ParagraphBlock([])]),
        new CalloutBlock(CalloutKind.Note, [new ParagraphBlock([]), Deep(1)]),
        new ImageBlock(new BlockImage(Guid.Parse(Id1), "A pie")),
        new GalleryBlock([new BlockImage(Guid.Parse(Id1), string.Empty), new BlockImage(Guid.Parse(Id2), "b")]),
        new VideoBlock(VideoProvider.Vimeo, "42"),
        new RecipeCardBlock(Guid.Parse(Id2)),
        new DividerBlock(),
    ];

    [Fact]
    public void Every_kind_of_block_has_a_canonical_form_the_reader_reads_back()
    {
        var kinds = typeof(Block).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Block)) && !t.IsAbstract)
            .Select(t => t.Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal(kinds, OneOfEach.Select(b => b.GetType().Name).Order(StringComparer.Ordinal));

        foreach (var block in OneOfEach)
        {
            var written = BlockDocumentJson.Write(new BlockDocument([block]));
            Assert.Equal(written, BlockDocumentJson.Write(Read(written).Document!));
        }
    }

    [Fact]
    public void Every_callout_kind_and_video_host_is_written_and_read_back_as_itself()
    {
        foreach (var kind in Enum.GetValues<CalloutKind>())
        {
            var read = Read(BlockDocumentJson.Write(new BlockDocument([new CalloutBlock(kind, [new ParagraphBlock([])])]))).Document!;
            Assert.Equal(kind, Assert.IsType<CalloutBlock>(read.Blocks[0]).Kind);
        }

        foreach (var provider in Enum.GetValues<VideoProvider>())
        {
            var read = Read(BlockDocumentJson.Write(new BlockDocument([new VideoBlock(provider, provider == VideoProvider.Youtube ? "dQw4w9WgXcQ" : "42")]))).Document!;
            Assert.Equal(provider, Assert.IsType<VideoBlock>(read.Blocks[0]).Provider);
        }
    }


    // PP5.4 reads a stored document back through this reader: a body on a post's row, or a revision's snapshot. Only this
    // writer's own output is ever stored, so anything else is a bug - broken JSON, a stored null, a format this build never
    // wrote, or a document the schema refuses - and says so rather than being read as a post.
    [Theory]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[{"type":"marquee"}]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[{"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"x"}]}]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","marks":[{"type":"link","attrs":{"href":"javascript:alert(1)"}}],"text":"x"}]}]}}""")]
    public void A_stored_document_this_writer_never_wrote_is_a_format_exception(string json)
    {
        var refused = Assert.Throws<FormatException>(() => BlockDocumentJson.Read(json));

        Assert.Contains("not one this writer wrote", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_kind_of_block_round_trips_through_the_stored_reader()
    {
        foreach (var block in OneOfEach)
        {
            var written = BlockDocumentJson.Write(new BlockDocument([block]));

            Assert.Equal(written, BlockDocumentJson.Write(BlockDocumentJson.Read(written)));
        }
    }
}
