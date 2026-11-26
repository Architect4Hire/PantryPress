using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.4 (POST-003): what the history screen shows between two versions. Fields are compared exactly; the body is compared
// block by block, by the canonical JSON of each block, so a change anywhere in a block - its words, its marks, a link, a
// level - makes it another block. Pure and deterministic: the same two versions always compare the same way.
public sealed class PostRevisionDiffTests
{
    private static readonly PostId Post = new(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    [Fact]
    public void The_same_post_compared_with_itself_changes_nothing()
    {
        var snapshot = Snapshot("a", "b", "c");

        var diff = PostRevisionDiff.Compare(snapshot, snapshot);

        Assert.All(diff.Fields, field => Assert.False(field.Changed));
        Assert.Equal("=a =b =c", Script(diff));
        Assert.All(diff.Blocks, block => Assert.Equal(PostBlockChangeKind.Unchanged, block.Kind));
    }

    // Every field is reported, changed or not, in one fixed order, with both values: the screen shows what it was and what
    // it is without asking twice.
    [Fact]
    public void Every_field_is_reported_with_both_values_in_a_fixed_order()
    {
        var before = new PostSnapshot(Post, "Lemon tart", "lemon-tart", "Sharp", "SEO", "Meta", "https://example.com/a/", Body("a"));
        var after = before with { Title = "Lime tart", Excerpt = null };

        var diff = PostRevisionDiff.Compare(before, after);

        Assert.Equal(
            [PostField.Title, PostField.Slug, PostField.Excerpt, PostField.SeoTitle, PostField.MetaDescription, PostField.CanonicalUrl],
            diff.Fields.Select(f => f.Field));
        var title = diff.Fields.Single(f => f.Field == PostField.Title);
        Assert.Equal(("Lemon tart", "Lime tart", true), (title.From, title.To, title.Changed));
        var excerpt = diff.Fields.Single(f => f.Field == PostField.Excerpt);
        Assert.Equal(("Sharp", null, true), (excerpt.From, excerpt.To, excerpt.Changed));
        Assert.Equal(
            [PostField.Slug, PostField.SeoTitle, PostField.MetaDescription, PostField.CanonicalUrl],
            diff.Fields.Where(f => !f.Changed).Select(f => f.Field));
    }

    // Exactly: nothing trimmed, no case folded, and a field left empty is not a field left out. The blogger's wording is
    // the thing being compared.
    [Theory]
    [InlineData("Lemon tart", "lemon tart")]
    [InlineData("Lemon tart", "Lemon tart ")]
    [InlineData("Lemon tart", " Lemon tart")]
    [InlineData(null, "")]
    [InlineData("", null)]
    public void Fields_are_compared_exactly(string? from, string? to)
    {
        var diff = PostRevisionDiff.Compare(Snapshot("a") with { Excerpt = from }, Snapshot("a") with { Excerpt = to });

        Assert.True(diff.Fields.Single(f => f.Field == PostField.Excerpt).Changed);
    }

    [Fact]
    public void A_field_that_did_not_move_is_unchanged_even_when_it_is_empty()
    {
        var diff = PostRevisionDiff.Compare(Snapshot("a") with { Excerpt = null }, Snapshot("a") with { Excerpt = null });

        Assert.All(diff.Fields, field => Assert.False(field.Changed));
    }

    [Theory]
    // A block added in the middle, at the front, and at the end.
    [InlineData("a|c", "a|b|c", "=a +b =c")]
    [InlineData("b|c", "a|b|c", "+a =b =c")]
    [InlineData("a|b", "a|b|c", "=a =b +c")]
    // A block removed, from each place.
    [InlineData("a|b|c", "a|c", "=a -b =c")]
    [InlineData("a|b|c", "b|c", "-a =b =c")]
    [InlineData("a|b|c", "a|b", "=a =b -c")]
    // A block edited in place: what went, then what arrived in its place.
    [InlineData("a|b|c", "a|B|c", "=a -b +B =c")]
    // A block moved down the post, and one moved up.
    [InlineData("a|b|c", "b|c|a", "-a =b =c +a")]
    [InlineData("a|b|c", "c|a|b", "+c =a =b -c")]
    // Everything replaced, and a post emptied down to one block.
    [InlineData("a|b", "x|y", "-a -b +x +y")]
    [InlineData("a|b|c", "a", "=a -b -c")]
    // Nothing in common at either end, with one block shared in the middle.
    [InlineData("x|b|y", "p|b|q", "-x +p =b -y +q")]
    public void The_body_is_compared_block_by_block(string from, string to, string expected)
    {
        var diff = PostRevisionDiff.Compare(
            Snapshot(from.Split('|')),
            Snapshot(to.Split('|')));

        Assert.Equal(expected, Script(diff));
    }

    // Where each block was and is: a block that stayed knows both places, one that arrived only its new one, one that went
    // only its old one. The screen puts a change where the reader would meet it.
    [Fact]
    public void Each_change_says_where_the_block_was_and_is()
    {
        var diff = PostRevisionDiff.Compare(Snapshot("a", "b", "c"), Snapshot("a", "B", "c"));

        Assert.Equal(
            [(PostBlockChangeKind.Unchanged, 0, 0), (PostBlockChangeKind.Removed, 1, null), (PostBlockChangeKind.Added, null, 1),
                (PostBlockChangeKind.Unchanged, 2, 2)],
            diff.Blocks.Select(b => (b.Kind, b.FromIndex, b.ToIndex)));
        Assert.All(
            diff.Blocks,
            block => Assert.Equal(
                block.Kind != PostBlockChangeKind.Added,
                block.FromIndex is not null));
        Assert.All(
            diff.Blocks,
            block => Assert.Equal(
                block.Kind != PostBlockChangeKind.Removed,
                block.ToIndex is not null));
    }

    // A change nothing but the canonical JSON would catch: the same words under a different mark, a different link, a
    // different heading level, a photo's description, a list's start number.
    [Theory]
    [MemberData(nameof(SameWordsDifferentBlocks))]
    public void A_block_is_another_block_when_anything_in_it_moved(Block before, Block after)
    {
        var diff = PostRevisionDiff.Compare(Of(before), Of(after));

        Assert.Equal([PostBlockChangeKind.Removed, PostBlockChangeKind.Added], diff.Blocks.Select(b => b.Kind));
    }

    public static TheoryData<Block, Block> SameWordsDifferentBlocks => new()
    {
        { Paragraph("one", bold: false), Paragraph("one", bold: true) },
        {
            new ParagraphBlock([new TextRun("one", "https://example.com/a/", false, false)]),
            new ParagraphBlock([new TextRun("one", "https://example.com/b/", false, false)])
        },
        { new HeadingBlock(2, "one"), new HeadingBlock(3, "one") },
        {
            new ImageBlock(new BlockImage(Guid.Parse("11111111-2222-4333-8444-555555555555"), "a cake")),
            new ImageBlock(new BlockImage(Guid.Parse("11111111-2222-4333-8444-555555555555"), "a tart"))
        },
        {
            new OrderedListBlock(1, [new ListItem(Paragraph("one", bold: false), null)]),
            new OrderedListBlock(2, [new ListItem(Paragraph("one", bold: false), null)])
        },
        { new DividerBlock(), new HeadingBlock(2, "one") },
    };

    // The same comparison twice is the same comparison: nothing here reads a clock, a culture, or a hash set's order.
    [Fact]
    public void Comparing_twice_gives_the_same_answer()
    {
        var before = Snapshot("a", "b", "c", "d", "e");
        var after = Snapshot("a", "c", "x", "d", "e", "f");

        Assert.Equal(Script(PostRevisionDiff.Compare(before, after)), Script(PostRevisionDiff.Compare(before, after)));
        Assert.Equal("=a -b =c +x =d =e +f", Script(PostRevisionDiff.Compare(before, after)));
    }

    // A post of many blocks with one edit in the middle: the ends are matched without the table, and the answer is the one
    // change. (BlockDocumentLimits.MaxTopLevelBlocks bounds both sides, so the table stays bounded whatever the edit.)
    [Fact]
    public void A_long_post_with_one_edit_reports_one_change()
    {
        var before = Enumerable.Range(0, 400).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var after = (string[])before.Clone();
        after[200] = "moved";

        var diff = PostRevisionDiff.Compare(Snapshot(before), Snapshot(after));

        Assert.Equal(401, diff.Blocks.Count);
        Assert.Equal(
            [PostBlockChangeKind.Removed, PostBlockChangeKind.Added],
            diff.Blocks.Where(b => b.Kind != PostBlockChangeKind.Unchanged).Select(b => b.Kind));
        var removed = diff.Blocks.Single(b => b.Kind == PostBlockChangeKind.Removed);
        var added = diff.Blocks.Single(b => b.Kind == PostBlockChangeKind.Added);
        Assert.Equal((200, (int?)null, (int?)null, 200), (removed.FromIndex, removed.ToIndex, added.FromIndex, added.ToIndex));
    }

    // The block a change carries is the block itself, so the screen renders the words rather than being told about them.
    [Fact]
    public void A_change_carries_the_block_it_is_about()
    {
        var diff = PostRevisionDiff.Compare(Snapshot("gone"), Snapshot("new"));

        Assert.Equal("gone", Words(diff.Blocks[0].Block));
        Assert.Equal("new", Words(diff.Blocks[1].Block));

        // And it is the editor's own node, canonically written, not a record with no wire shape.
        Assert.Equal(
            BlockDocumentJson.Write(new BlockDocument([Paragraph("gone", bold: false)])),
            "{\"version\":1,\"doc\":{\"type\":\"doc\",\"content\":[" + diff.Blocks[0].Block.GetRawText() + "]}}");
    }

    // PostRevisionDiff keys a block by its canonical JSON as a one-block document, which assumes every block the schema
    // allows is a document the schema allows on its own. If one were not, every comparison of a post holding it would
    // throw. Checked here against the example document that holds every block and mark (PP5.2).
    [Fact]
    public void Every_kind_of_block_can_be_compared_on_its_own()
    {
        var blocks = PostRows.EveryBlock().Blocks;

        Assert.NotEmpty(blocks);
        foreach (var block in blocks)
        {
            var diff = PostRevisionDiff.Compare(Of(block), Of(new DividerBlock()));

            Assert.Equal(
                block is DividerBlock
                    ? [PostBlockChangeKind.Unchanged]
                    : new[] { PostBlockChangeKind.Removed, PostBlockChangeKind.Added },
                diff.Blocks.Select(b => b.Kind));
        }
    }

    private static ParagraphBlock Paragraph(string text, bool bold) => new([new TextRun(text, null, bold, false)]);

    private static PostSnapshot Of(Block block) =>
        new(Post, "T", "s", null, null, null, null, new BlockDocument([block]));

    private static PostSnapshot Snapshot(params string[] paragraphs) =>
        new(Post, "T", "s", null, null, null, null, Body(paragraphs));

    private static BlockDocument Body(params string[] paragraphs) =>
        new([.. paragraphs.Select(text => (Block)Paragraph(text, bold: false))]);

    // One line a person can read: what became of each block, in the order the comparison gives them.
    private static string Script(PostContentDiff diff) =>
        string.Join(
            " ",
            diff.Blocks.Select(change =>
                (change.Kind switch
                {
                    PostBlockChangeKind.Unchanged => "=",
                    PostBlockChangeKind.Added => "+",
                    PostBlockChangeKind.Removed => "-",
                    _ => "?",
                }) + Words(change.Block)));

    // Every word in a node, read out of the editor's JSON the way a screen would; a node with no words answers its kind.
    private static string Words(JsonElement node) =>
        node.TryGetProperty("text", out var text) ? text.GetString()!
        : node.TryGetProperty("content", out var content) ? string.Concat(content.EnumerateArray().Select(Words))
        : node.GetProperty("type").GetString()!;
}
