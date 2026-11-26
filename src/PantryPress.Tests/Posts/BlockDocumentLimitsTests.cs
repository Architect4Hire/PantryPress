using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using static PantryPress.Domain.Modules.Posts.Business.BlockDocumentReader;
using static PantryPress.Tests.Posts.BlockDocumentReaderTests;

namespace PantryPress.Tests.Posts;

// PP5.2: how deep a document nests and how much it holds. Every part is counted - blocks, list items, runs, quote and
// callout paragraphs, nested lists, gallery photos - and every word, alt text included, so each test below fails if one
// place stops counting. The cases sit exactly on a limit and one past it.
public sealed class BlockDocumentLimitsTests
{
    private const string FourthList = "content[0].content[1].content[0].content[1].content[0].content[1]";

    private static string Ordered(string? nested = null) => nested is null
        ? """{"type":"orderedList","attrs":{"start":1},"content":[{"type":"listItem","content":[{"type":"paragraph"}]}]}"""
        : $$$"""{"type":"orderedList","attrs":{"start":1},"content":[{"type":"listItem","content":[{"type":"paragraph"},{{{nested}}}]}]}""";

    private static string Callout(params string[] content) =>
        """{"type":"callout","attrs":{"kind":"tip"},"content":[""" + string.Join(",", content) + "]}";

    /// <summary>A paragraph of <paramref name="runs"/> one-letter runs, bold and plain by turns so none joins the next.</summary>
    private static string Runs(int runs) => P([.. Enumerable.Range(0, runs).Select(i => i % 2 == 0 ? Run("a") : Run("b", Bold))]);

    private static string[] Times(int count, string block) => [.. Enumerable.Repeat(block, count)];

    private static void AssertTooLong(string json) => Assert.Equal([("doc", TooLong)], Read(json).Failures);

    // ---- Depth ----

    [Fact]
    public void A_list_nested_far_past_the_limit_is_refused_once_without_reading_deeper()
    {
        static BlockNodeInput Node(string type, params BlockNodeInput[] content) =>
            new(type, null, content.Length == 0 ? null : content, null, null);

        var list = Node("bulletList", Node("listItem", Node("paragraph")));
        for (var i = 0; i < 10_000; i++)
        {
            list = Node("bulletList", Node("listItem", Node("paragraph"), list));
        }

        var failures = new List<(string, string)>();
        var document = BlockDocumentReader.Read(new BlockDocumentInput(1, Node("doc", list)), string.Empty, (path, message) => failures.Add((path, message)));

        Assert.Null(document);
        Assert.Equal([("doc.content[0]." + FourthList, ListTooDeep)], failures);
    }

    [Fact]
    public void Numbered_and_mixed_lists_share_the_depth_limit()
    {
        Assert.Empty(Read(Doc(Ordered(Bullet(Ordered())))).Failures);
        Assert.Equal([("doc.content[0]." + FourthList, ListTooDeep)], Read(Doc(Ordered(Bullet(Ordered(Bullet()))))).Failures);
    }

    [Fact]
    public void A_list_in_a_callout_nests_three_deep_and_no_more()
    {
        Assert.Empty(Read(Doc(Callout(Bullet(Bullet(Bullet()))))).Failures);
        Assert.Equal(
            [("doc.content[0].content[0]." + FourthList, ListTooDeep)],
            Read(Doc(Callout(Bullet(Bullet(Bullet(Bullet())))))).Failures);
    }

    // ---- Words ----

    [Fact]
    public void Words_in_every_run_count_toward_one_total()
    {
        var half = BlockDocumentLimits.MaxTextLength / 2;
        Assert.Empty(Read(Doc(P(Run(new string('a', half))), P(Run(new string('b', half))))).Failures);
        AssertTooLong(Doc(P(Run(new string('a', half))), P(Run(new string('b', half + 1)))));
    }

    [Fact]
    public void A_headings_words_count_toward_the_total()
    {
        var half = BlockDocumentLimits.MaxTextLength / 2;
        var heading = $$$"""{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"{{{new string('h', half)}}}"}]}""";

        Assert.Empty(Read(Doc(heading, P(Run(new string('a', half))))).Failures);
        AssertTooLong(Doc(heading, P(Run(new string('a', half + 1)))));
    }

    [Fact]
    public void A_photos_description_counts_toward_the_total()
    {
        var alt = new string('d', BlockDocumentLimits.MaxAltLength);
        var rest = BlockDocumentLimits.MaxTextLength - BlockDocumentLimits.MaxAltLength;

        Assert.Empty(Read(Doc(P(Run(new string('a', rest))), Image(alt: alt))).Failures);
        AssertTooLong(Doc(P(Run(new string('a', rest + 1))), Image(alt: alt)));
        AssertTooLong(Doc(P(Run(new string('a', rest + 1))), Gallery(Id1, Id2).Replace("\"alt\":\"\"}", $"\"alt\":\"{alt}\"}}", StringComparison.Ordinal)));
    }

    // ---- Parts ----

    [Fact]
    public void A_post_of_exactly_20000_parts_is_kept_and_one_more_is_not()
    {
        // 1,000 paragraphs of 19 runs: 1,000 + 19,000 parts.
        Assert.Empty(Read(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, Runs(19)))).Failures);
        AssertTooLong(Doc([.. Times(BlockDocumentLimits.MaxTopLevelBlocks - 1, Runs(19)), Runs(20)]));
    }

    [Fact]
    public void List_items_and_their_paragraphs_are_parts()
    {
        // A list of 7 items, each an item, a paragraph, and a run: 22 parts, 22,000 in all.
        var list = """{"type":"bulletList","content":[""" + string.Join(",", Enumerable.Repeat($$$"""{"type":"listItem","content":[{{{Para}}}]}""", 7)) + "]}";

        AssertTooLong(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, list)));
    }

    [Fact]
    public void A_nested_list_is_a_part()
    {
        // 4 items, each an item, an empty paragraph, a nested list, its item, and its paragraph: 21 parts, 21,000 in all.
        var item = $$$"""{"type":"listItem","content":[{"type":"paragraph"},{{{Bullet()}}}]}""";
        var list = """{"type":"bulletList","content":[""" + string.Join(",", Enumerable.Repeat(item, 4)) + "]}";

        AssertTooLong(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, list)));
    }

    [Fact]
    public void A_quotes_and_a_callouts_paragraphs_and_lists_are_parts()
    {
        // Each 10 paragraphs of one run (21 parts), or 5 one-item lists (21 parts): 21,000 in all.
        var quote = """{"type":"blockquote","content":[""" + string.Join(",", Enumerable.Repeat(Para, 10)) + "]}";
        var listItem = $$$"""{"type":"bulletList","content":[{"type":"listItem","content":[{{{Para}}}]}]}""";

        AssertTooLong(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, quote)));
        AssertTooLong(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, Callout([.. Enumerable.Repeat(Para, 10)]))));
        AssertTooLong(Doc(Times(BlockDocumentLimits.MaxTopLevelBlocks, Callout([.. Enumerable.Repeat(listItem, 5)]))));
    }

    [Fact]
    public void Each_photo_in_a_gallery_is_a_part()
    {
        // A gallery of 24 is 25 parts: 800 of them are 20,000 parts, and one more photo is one too many.
        var full = Gallery([.. Enumerable.Range(1, BlockDocumentLimits.MaxGalleryImages).Select(NthId)]);
        var short1 = Gallery([.. Enumerable.Range(1, BlockDocumentLimits.MaxGalleryImages - 1).Select(NthId)]);

        Assert.Empty(Read(Doc(Times(800, full))).Failures);
        AssertTooLong(Doc([.. Times(799, full), full, Para]));
        Assert.Empty(Read(Doc([.. Times(799, full), short1, Empty])).Failures);
    }
}
