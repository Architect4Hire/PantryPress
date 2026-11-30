using System.Security.Cryptography;
using System.Text;
using CsCheck;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Posts;

// PP5.4 (POST-003): a revision freezes the post as one canonical snapshot. The same words always make the same bytes - so
// the hash alone says whether two revisions hold the same post - the blogger's words come back exactly, and nothing is
// written that could not be read back as it was. The writer has no length rule of its own: how long a title may be is the
// column's and the save's (PP5.3, PP5.6).
public sealed class PostSnapshotTests
{
    private static readonly PostId Post = new(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    // The golden snapshots, approved by reading them: every property in order, nulls written, text escaped to ASCII, and
    // the body in the canonical form its own writer gives it (PP5.2). A change here changes the bytes, and with them every
    // revision's hash, so it is made only on purpose - and with PostSnapshotJson.CurrentVersion.
    private const string FullGolden =
        """{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"Lemon tart","slug":"lemon-tart","excerpt":"A sharp, silky tart with a crisp shell.","seoTitle":"Lemon tart with a crisp shell","metaDescription":"How to make a sharp, silky lemon tart.","canonicalUrl":"https://example.com/lemon-tart/","body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Zest first, then "},{"type":"text","marks":[{"type":"link","attrs":{"href":"https://example.com/juicing/"}},{"type":"bold"}],"text":"juice"}]},{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Cr\u00E8me br\u00FBl\u00E9e of citrus"}]},{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","marks":[{"type":"italic"}],"text":"Two lemons"}]}]}]}]}}}""";

    private const string BarestGolden =
        """{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"Draft","slug":"draft","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}}""";

    private static readonly string EscapedField = string.Concat(
        "quote ",
        ((char)34).ToString(),
        " backslash ",
        ((char)92).ToString(),
        " break ",
        ((char)10).ToString(),
        " tab ",
        ((char)9).ToString(),
        " markup <b> & 'it' + ",
        ((char)232).ToString(),
        " ",
        ((char)189).ToString(),
        " ",
        char.ConvertFromUtf32(0x1F34E));

    private const string EscapedGolden =
        """quote \u0022 backslash \\ break \n tab \t markup \u003Cb\u003E \u0026 \u0027it\u0027 \u002B \u00E8 \u00BD \uD83C\uDF4E""";

    [Fact]
    public void A_whole_post_is_written_as_its_golden_snapshot()
    {
        var document = PostSnapshotJson.Write(Full());

        Assert.Equal(FullGolden, document.Json);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(FullGolden)), document.Hash);
    }

    // The barest post the table takes: a draft with a title, a slug, and the empty body a new post holds.
    [Fact]
    public void The_barest_post_is_written_as_its_golden_snapshot()
    {
        Assert.Equal(BarestGolden, PostSnapshotJson.Write(Barest()).Json);
    }

    [Fact]
    public void The_golden_snapshot_is_read_back_and_written_again_as_the_same_bytes()
    {
        var read = PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, FullGolden);

        Assert.Equal(FullGolden, PostSnapshotJson.Write(read).Json);
        Assert.Equal(BarestGolden, PostSnapshotJson.Write(PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, BarestGolden)).Json);
    }

    // m4: how a field's characters are escaped decides its bytes, and so every revision's hash. The whole class of them is
    // pinned here - quotes, a backslash, a line break, a tab, the HTML-sensitive three, an accent, a fraction, an emoji -
    // for a field, which no other golden covers.
    [Fact]
    public void Every_character_class_is_escaped_the_same_way_in_a_field()
    {
        var snapshot = Barest() with { Excerpt = EscapedField };

        var written = PostSnapshotJson.Write(snapshot).Json;

        Assert.Contains(EscapedGolden, written, StringComparison.Ordinal);
        Assert.Equal(EscapedField, PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, written).Excerpt);
    }

    [Fact]
    public void The_bytes_are_ascii_and_the_hash_is_theirs()
    {
        var document = PostSnapshotJson.Write(Wording());
        var bytes = Encoding.UTF8.GetBytes(document.Json);

        Assert.All(bytes, b => Assert.True(b < 0x80, $"byte {b:x2} is outside ASCII"));
        Assert.Equal(SHA256.HashData(bytes), document.Hash);
        Assert.Equal(32, document.Hash.Length);
    }

    // The PP4.3 wording corpus - Unicode fractions and dashes, composed and decomposed accents, emoji and a joined
    // sequence, full-width digits, markup, tabs, line breaks, and edge spaces - comes back character for character, in
    // every place a post keeps text: its fields, a paragraph's runs, a heading, and a photo's description.
    [Fact]
    public void The_bloggers_wording_comes_back_exactly()
    {
        var snapshot = Wording();
        var read = PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, PostSnapshotJson.Write(snapshot).Json);

        Assert.Equal((Words[0], Words[1], Words[2]), (read.Title, read.Slug, read.Excerpt));
        Assert.Equal((Words[3], Words[4], Words[5]), (read.SeoTitle, read.MetaDescription, read.CanonicalUrl));
        AssertSame(snapshot, read);
        Assert.Equal(
            BodyWords,
            read.Body.Blocks.OfType<ParagraphBlock>().SelectMany(p => p.Text).Select(run => run.Text).ToList());
        Assert.Equal(Words[0], Assert.IsType<HeadingBlock>(read.Body.Blocks[^2]).Text);
        Assert.Equal(Words[1], Assert.IsType<ImageBlock>(read.Body.Blocks[^1]).Image.Alt);
    }

    // Any well-formed text, from anywhere in Unicode, comes back exactly, and is written again as the very same bytes.
    [Fact]
    public void Any_well_formed_text_round_trips_and_rewrites_identically()
    {
        // Every scalar but the surrogates and the control characters, which a block document's text never holds
        // (BlockText), so the body takes the same words as the fields.
        var scalar = Gen.Int[0, 0x10FFFF]
            .Where(c => (c is < 0xD800 or > 0xDFFF) && (c > 0xFFFF || !char.IsControl((char)c)))
            .Select(char.ConvertFromUtf32);
        var text = scalar.Array[1, 20].Select(parts => string.Concat(parts));

        text.Array[6, 6].Sample(texts =>
        {
            var snapshot = Fields(texts);
            var document = PostSnapshotJson.Write(snapshot);
            var read = PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, document.Json);

            AssertSame(snapshot, read);
            Assert.Equal(document.Json, PostSnapshotJson.Write(read).Json);
            Assert.Equal(document.Hash, PostSnapshotJson.Write(read).Hash);
        });
    }

    // Half of a surrogate pair cannot be kept exactly - SqlClient reads it back as U+FFFD - so it is not kept at all, at
    // every field and in the body alike.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_lone_surrogate_is_refused_at_every_field(int field)
    {
        var texts = Enumerable.Repeat("fine", 6).ToArray();
        texts[field] = "a lone \uD83C half";

        var refused = Assert.Throws<ArgumentException>(() => PostSnapshotJson.Write(Fields(texts)));
        Assert.Contains("lone surrogate", refused.Message, StringComparison.Ordinal);
    }

    // A body carrying half a surrogate pair is written as the replacement character by the encoder, not refused, because
    // the body's writer is PP5.2's and is not changed here. Nothing reaches it: every body comes from the reader, which
    // refuses a lone surrogate at its path, or from this reader, which reads what that writer wrote. Pinned, so the day a
    // body is built anywhere else this says what it would cost.
    [Fact]
    public void A_lone_surrogate_in_a_body_built_in_code_is_written_as_the_replacement_character()
    {
        var snapshot = Barest() with
        {
            Body = new BlockDocument([new ParagraphBlock([new TextRun("a lone \uD83C half", null, false, false)])]),
        };

        var read = PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, PostSnapshotJson.Write(snapshot).Json);

        Assert.Equal("a lone \uFFFD half", Assert.IsType<ParagraphBlock>(read.Body.Blocks[0]).Text.Single().Text);
    }

    // One writer decides how a block document is written (PP5.2): the snapshot embeds exactly those bytes, for the example
    // document that holds every block and mark too, so a revision's hash moves only when the post's words do.
    [Fact]
    public void The_body_is_the_very_bytes_its_own_writer_writes()
    {
        var body = PostRows.EveryBlock();
        var snapshot = Barest() with { Body = body };

        Assert.Contains(
            $"\"body\":{BlockDocumentJson.Write(body)}}}",
            PostSnapshotJson.Write(snapshot).Json,
            StringComparison.Ordinal);
        Assert.Equal(
            BlockDocumentJson.Write(body),
            BlockDocumentJson.Write(PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, PostSnapshotJson.Write(snapshot).Json).Body));
    }

    // A snapshot of a post row is the post as it stands, body included, read back from the canonical JSON the row holds; so
    // a post nobody has edited is frozen to the same bytes however often it is frozen.
    [Fact]
    public void A_snapshot_of_a_post_row_is_the_post_as_it_stands()
    {
        var post = PostRows.NewPost();
        post.SetBody(PostRows.EveryBlock());

        var snapshot = PostSnapshot.Of(post);

        Assert.Equal(
            (post.Id, post.Title, post.Slug, post.Excerpt, post.SeoTitle, post.MetaDescription, post.CanonicalUrl),
            (snapshot.Id, snapshot.Title, snapshot.Slug, snapshot.Excerpt, snapshot.SeoTitle, snapshot.MetaDescription,
                snapshot.CanonicalUrl));
        Assert.Equal(post.Body, BlockDocumentJson.Write(snapshot.Body));
        Assert.Equal(PostSnapshotJson.Write(snapshot).Hash, PostSnapshotJson.Write(PostSnapshot.Of(post)).Hash);
    }

    // A revision is never rewritten, so a format this build never wrote is a bug, not something to guess at.
    [Fact]
    public void A_format_this_build_never_wrote_is_refused()
    {
        var json = PostSnapshotJson.Write(Full()).Json;

        Assert.Throws<NotSupportedException>(() => PostSnapshotJson.Read(PostSnapshotJson.PublishedVersion + 1, json));
        Assert.Throws<NotSupportedException>(() => PostSnapshotJson.Read(0, json));
    }

    // Read as strictly as it was written: every property, in its order, and nothing else. Anything else was not written
    // here, so it throws rather than be read as a post.
    [Theory]
    [InlineData("""{"title":"T","id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}}""")]
    [InlineData("""{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}}""")]
    [InlineData("""{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}},"author":"someone"}""")]
    [InlineData("""{"id":"not-an-id","title":"T","slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}}""")]
    [InlineData("""{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":null,"slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}}""")]
    [InlineData("""["7c9e6679-7425-40de-944b-e07fc1f90ae7"]""")]
    public void A_snapshot_this_writer_never_wrote_is_refused(string json)
    {
        Assert.Throws<FormatException>(() => PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, json));
    }

    // A body that is not one the schema allows - an unknown block, a javascript: link, a level 1 heading - was never
    // written here either, and is refused by the body's own reader at its path.
    [Theory]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[{"type":"marquee"}]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[{"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"x"}]}]}}""")]
    [InlineData("""{"version":2,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""")]
    [InlineData("""{"version":1,"doc":{"type":"doc","content":[]}}""")]
    [InlineData("not json at all")]
    public void A_body_this_writer_never_wrote_is_refused(string body)
    {
        var json = $$"""{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"s","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{{body}}}""";

        Assert.Throws<FormatException>(() => PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, json));
    }

    // A record holding a list compares that list by reference, so two snapshots are the same when their fields and their
    // bodies' canonical bytes are.
    private static void AssertSame(PostSnapshot expected, PostSnapshot actual)
    {
        Assert.Equal(expected with { Body = Empty }, actual with { Body = Empty });
        Assert.Equal(BlockDocumentJson.Write(expected.Body), BlockDocumentJson.Write(actual.Body));
    }

    private static readonly BlockDocument Empty = BlockDocumentJson.Read(Domain.Modules.Posts.Post.EmptyBody);

    private static PostSnapshot Full() => new(
        Post,
        "Lemon tart",
        "lemon-tart",
        "A sharp, silky tart with a crisp shell.",
        "Lemon tart with a crisp shell",
        "How to make a sharp, silky lemon tart.",
        "https://example.com/lemon-tart/",
        new BlockDocument(
        [
            new ParagraphBlock(
            [
                new TextRun("Zest first, then ", null, false, false),
                new TextRun("juice", "https://example.com/juicing/", true, false),
            ]),
            new HeadingBlock(2, "Crème brûlée of citrus"),
            new BulletListBlock([new ListItem(new ParagraphBlock([new TextRun("Two lemons", null, false, true)]), null)]),
        ]));

    private static PostSnapshot Barest() =>
        new(Post, "Draft", "draft", null, null, null, null, BlockDocumentJson.Read(Domain.Modules.Posts.Post.EmptyBody));

    /// <summary>The six fields holding <paramref name="texts"/>, and a body holding them too.</summary>
    private static PostSnapshot Fields(IReadOnlyList<string> texts) => new(
        Post,
        texts[0],
        texts[1],
        texts[2],
        texts[3],
        texts[4],
        texts[5],
        new BlockDocument(
        [
            .. texts.Select(text => new ParagraphBlock([new TextRun(text, null, false, false)])),
            new HeadingBlock(3, texts[0]),
            new ImageBlock(new BlockImage(Guid.Parse("11111111-2222-4333-8444-555555555555"), texts[1])),
        ]));

    /// <summary>The PP4.3 wording corpus, which a post's fields take whole.</summary>
    private static IReadOnlyList<string> Words => RecipeSchemaTests.Wording;

    /// <summary>
    /// The corpus a body can hold: a block's text carries no line break, because the editor writes none into a paragraph
    /// (BlockText), so the corpus's one multi-line entry stays in the fields, which only refuse what cannot be kept at all.
    /// </summary>
    private static IReadOnlyList<string> BodyWords { get; } = [.. RecipeSchemaTests.Wording.Where(BlockText.IsWellFormed)];

    // The wording corpus, in the fields and in the body.
    private static PostSnapshot Wording() => new(
        Post,
        Words[0],
        Words[1],
        Words[2],
        Words[3],
        Words[4],
        Words[5],
        new BlockDocument(
        [
            .. BodyWords.Select(text => new ParagraphBlock([new TextRun(text, null, false, false)])),
            new HeadingBlock(2, Words[0]),
            new ImageBlock(new BlockImage(Guid.Parse("11111111-2222-4333-8444-555555555555"), Words[1])),
        ]));
}
