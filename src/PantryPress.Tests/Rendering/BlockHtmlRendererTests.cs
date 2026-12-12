using CsCheck;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Rendering.Business;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Tests.Rendering;

// PP7.3 (RND-002, RND-006): a post's blocks as HTML. Every block is written exactly as rendering.md documents it; the
// sanitizer changes none of what the renderer writes, so the allow-list and the renderer agree byte for byte; the blogger's
// words come back out exactly; anchors, photos, and recipe cards fall where they should; and the same body always gives the
// same bytes.
public sealed class BlockHtmlRendererTests
{
    private static readonly Guid PhotoA = Guid.Parse("0b8d6a1e-2f4c-4f7e-9d1a-5c3b2a1f0e9d");
    private static readonly Guid PhotoB = Guid.Parse("7e2f9c41-1a3b-4c5d-8e6f-9a0b1c2d3e4f");
    private static readonly Guid Gone = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly Guid RecipeOne = Guid.Parse("a1a1a1a1-b2b2-4c3c-8d4d-e5e5e5e5e5e5");
    private static readonly Guid RecipeTwo = Guid.Parse("f6f6f6f6-0707-4808-8909-0a0a0a0a0a0a");

    private static readonly IReadOnlyDictionary<Guid, BodyPhoto> Photos = new Dictionary<Guid, BodyPhoto>
    {
        [PhotoA] = Photo("a", 1600, 1067),
        [PhotoB] = Photo("b", 800, 1200),
    };

    private const string Sizes = "(min-width: 48rem) 45rem, 100vw";
    private const string GallerySizes = "(min-width: 48rem) 22rem, 50vw";

    [Fact]
    public void Every_block_is_written_as_documented()
    {
        var body = BlockHtmlRenderer.Render(EveryBlock(), new BodyRenderContext(Photos, HasFeaturedImage: true));

        Assert.Empty(body.MissingPhotos);
        Assert.Collection(
            body.Parts,
            part => Assert.Equal(
                "<p>Hello <strong>world</strong>, <a href=\"https://example.com/a?b=1&amp;c=2\"><strong><em>here</em></strong></a>"
                + "<a href=\"mailto:robin@example.com\">mail</a><em>!</em></p>"
                + "<h2 id=\"the-shell\">The shell</h2>"
                + "<h3 id=\"creme-brulee\">Crème brûlée</h3>"
                + "<ul><li>one<ol start=\"3\"><li>a</li></ol></li><li></li></ul>"
                + "<ol><li>x</li></ol>"
                + "<blockquote><p>quoted</p></blockquote>"
                + "<aside class=\"tip\"><p><strong>Tip</strong></p><p>tip</p><ul><li>t</li></ul></aside>"
                + "<aside class=\"note\"><p><strong>Note</strong></p><p>note</p></aside>"
                + "<figure class=\"image\">" + Picture("a", 1600, 1067, "A pie", Sizes, eager: false) + "</figure>"
                + "<figure class=\"gallery\">" + Picture("a", 1600, 1067, string.Empty, GallerySizes, eager: false)
                + Picture("b", 800, 1200, "B", GallerySizes, eager: false) + "</figure>"
                + "<figure class=\"video\"><iframe src=\"https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ\" title=\"Video from YouTube\""
                + " loading=\"lazy\" allow=\"autoplay; encrypted-media; fullscreen; picture-in-picture\""
                + " referrerpolicy=\"strict-origin-when-cross-origin\""
                + " sandbox=\"allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox\"></iframe></figure>"
                + "<figure class=\"video\"><iframe src=\"https://player.vimeo.com/video/76979871?dnt=1\" title=\"Video from Vimeo\""
                + " loading=\"lazy\" allow=\"autoplay; encrypted-media; fullscreen; picture-in-picture\""
                + " referrerpolicy=\"strict-origin-when-cross-origin\""
                + " sandbox=\"allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox\"></iframe></figure>"
                + "<hr>",
                Html(part)),
            part => Assert.Equal(new RenderedRecipeCard(RecipeOne, "recipe-1"), part),
            part => Assert.Equal("<p>after</p>", Html(part)),
            part => Assert.Equal(new RenderedRecipeCard(RecipeTwo, "recipe-2"), part));
    }

    // The renderer and the allow-list agree: everything the renderer can write passes the sanitizer unchanged.
    public static TheoryData<string> Bodies() => [.. Documents().Keys];

    [Theory]
    [MemberData(nameof(Bodies))]
    public void The_sanitizer_changes_nothing_the_renderer_writes(string name)
    {
        var (document, context) = Documents()[name];
        var (parts, _) = BlockHtmlRenderer.RenderUnsanitized(document, context);
        var rendered = BlockHtmlRenderer.Render(document, context);

        Assert.Equal(parts.Count, rendered.Parts.Count);
        foreach (var (raw, sanitized) in parts.Zip(rendered.Parts))
        {
            if (raw is BlockHtmlRenderer.UnsanitizedHtml html)
            {
                Assert.Equal(html.Html, Html(sanitized));
                BodyHtmlSanitizerTests.AssertOnlyTheAllowList(html.Html, name);
            }
            else
            {
                Assert.Equal(raw, sanitized);
            }
        }
    }

    [Fact]
    public void The_same_body_gives_the_same_bytes()
    {
        var context = new BodyRenderContext(Photos, HasFeaturedImage: false);

        var first = BlockHtmlRenderer.Render(EveryBlock(), context);
        var second = BlockHtmlRenderer.Render(EveryBlock(), context);

        Assert.Equal(first.Parts.Select(Describe), second.Parts.Select(Describe));
    }

    // RND-002: text is encoded. Words that look like markup stay words, and read back exactly as the blogger wrote them.
    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\"><img src=x onerror=alert(1)>")]
    [InlineData("&lt;b&gt; is not bold &amp; never was")]
    [InlineData("Tom & Jerry's \"best\" pie <3")]
    [InlineData("javascript:alert(1)")]
    [InlineData("tab\there")]
    [InlineData("Salt &{pepper};")]
    [InlineData("&{alert(1)};")]
    public void Words_that_look_like_markup_stay_words(string words)
    {
        var document = new BlockDocument(
        [
            new ParagraphBlock([new TextRun(words, null, false, false)]),
            new HeadingBlock(2, words),
            new ImageBlock(new BlockImage(PhotoA, words)),
        ]);

        var html = SingleHtml(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, HasFeaturedImage: true)));
        var body = BodyHtmlSanitizerTests.Parse(html);

        Assert.Equal(words, body.QuerySelector("p")!.TextContent);
        Assert.Equal(words, body.QuerySelector("h2")!.TextContent);
        Assert.Equal(words, body.QuerySelector("img")!.GetAttribute("alt"));
        Assert.Equal(["p", "h2", "figure"], body.Children.Select(c => c.LocalName));
        BodyHtmlSanitizerTests.AssertOnlyTheAllowList(html, words);
    }

    [Fact]
    public void A_no_break_space_is_kept_as_one()
    {
        var nbsp = ((char)0x00A0).ToString();
        var document = new BlockDocument([new ParagraphBlock([new TextRun("350" + nbsp + "F", null, false, false)])]);

        var html = SingleHtml(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true)));

        Assert.Equal("<p>350&nbsp;F</p>", html);
        Assert.Equal("350" + nbsp + "F", BodyHtmlSanitizerTests.Parse(html).TextContent);
    }

    // Any words a post may hold (BlockText: well-formed, no control character but a tab) come back exactly, in a paragraph
    // with any marks, a heading, and a photo's words, and pass the sanitizer unchanged.
    [Fact]
    public void Any_words_come_back_exactly()
    {
        var character = Gen.Frequency(
            (4, Gen.Char[(char)0x20, (char)0x7E]),
            (2, Gen.Char["<>&\"'\t{};"]),
            (1, Gen.Char[(char)0x00A0, (char)0x02FF]),
            (1, Gen.Char[(char)0x4E00, (char)0x4E20]));
        var words = Gen.String[character, 1, 40].Where(w => !string.IsNullOrWhiteSpace(w));
        var run = Gen.Select(words, Gen.Bool, Gen.Bool, Gen.Bool, (text, link, bold, italic) =>
            new TextRun(text, link ? "https://example.com/?a=1&b=2" : null, bold, italic));

        Gen.Select(run.Array[1, 4], words).Sample(iter: 2_000, assert: (runs, heading) =>
        {
            var document = new BlockDocument(
            [
                new ParagraphBlock(runs),
                new HeadingBlock(3, heading),
                new ImageBlock(new BlockImage(PhotoA, heading)),
            ]);
            var context = new BodyRenderContext(Photos, true);
            var raw = Assert.IsType<BlockHtmlRenderer.UnsanitizedHtml>(Assert.Single(BlockHtmlRenderer.RenderUnsanitized(document, context).Parts));
            var html = SingleHtml(BlockHtmlRenderer.Render(document, context));
            var body = BodyHtmlSanitizerTests.Parse(html);

            Assert.Equal(raw.Html, html);
            Assert.Equal(string.Concat(runs.Select(r => r.Text)), body.QuerySelector("p")!.TextContent);
            Assert.Equal(heading, body.QuerySelector("h3")!.TextContent);
            Assert.Equal(heading, body.QuerySelector("img")!.GetAttribute("alt"));
        });
    }

    [Theory]
    [InlineData("The shell", "the-shell")]
    [InlineData("  Crème   brûlée!  ", "creme-brulee")]
    [InlineData("Grandma's pie", "grandmas-pie")]
    [InlineData("Grandma’s pie", "grandmas-pie")]
    [InlineData("Straße & Smørrebrød", "strasse-smorrebrod")]
    [InlineData("Œufs à la neige", "oeufs-a-la-neige")]
    [InlineData("Step 1: chill", "step-1-chill")]
    [InlineData("抹茶", "section")]
    [InlineData("!!!", "section")]
    [InlineData("A very long heading that goes on and on about the many virtues of cold butter in pastry", "a-very-long-heading-that-goes-on-and-on-about-the-many-virtu")]
    public void A_heading_id_is_its_words(string words, string id)
    {
        Assert.Equal(id, BodyAnchors.Slug(words));
        Assert.True(BodyHtmlAllowList.IsId(id));
        Assert.True(id.Length <= BodyAnchors.MaxHeadingIdLength);
    }

    [Fact]
    public void No_two_anchors_in_a_body_are_the_same()
    {
        var document = new BlockDocument(
        [
            new HeadingBlock(2, "Recipe 1"),
            new HeadingBlock(2, "Notes"),
            new HeadingBlock(3, "Notes"),
            new HeadingBlock(2, "Notes 2"),
            new HeadingBlock(2, "Comments"),
            new HeadingBlock(2, "Main"),
            new RecipeCardBlock(RecipeOne),
            new HeadingBlock(2, "Recipe"),
        ]);

        var body = BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true));
        var ids = body.Parts.OfType<RenderedHtml>()
            .SelectMany(part => BodyHtmlSanitizerTests.Parse(part.Html.Value).QuerySelectorAll("[id]").Select(e => e.Id!))
            .Concat(body.Parts.OfType<RenderedRecipeCard>().Select(card => card.Anchor))
            .ToList();

        Assert.Equal(["heading-recipe-1", "notes", "notes-2", "notes-2-2", "comments-2", "main-2", "heading-recipe", "recipe-1"], ids);
    }

    // Every word the page keeps for itself, and every recipe card's shape, as a heading - twice - still gets an id of its own.
    [Fact]
    public void A_heading_never_takes_the_pages_own_ids()
    {
        var anchors = new BodyAnchors();
        var words = BodyAnchors.ShellIds.Concat(["Recipe 1", "Recipe 12", "Recipe", "Recipe 1 steps", "heading recipe", "Heading recipe 1"]).ToList();

        var ids = words.Concat(words).Select(anchors.ForHeading).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id =>
        {
            Assert.True(BodyHtmlAllowList.IsId(id), id);
            Assert.DoesNotContain(id, BodyAnchors.ShellIds);
            Assert.DoesNotMatch(@"\Arecipe-[0-9]+", id);
            Assert.False(BodyAnchors.IsReserved(id), id);
        });
    }

    [Fact]
    public void Recipe_cards_split_the_html_and_are_numbered_in_order()
    {
        var document = new BlockDocument(
        [
            new RecipeCardBlock(RecipeOne),
            new RecipeCardBlock(RecipeTwo),
            new ParagraphBlock([]),
        ]);

        var body = BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true));

        Assert.Equal([new RenderedRecipeCard(RecipeOne, "recipe-1"), new RenderedRecipeCard(RecipeTwo, "recipe-2")], body.Parts);
    }

    [Fact]
    public void Nothing_that_shows_nothing_is_written()
    {
        var blank = new ParagraphBlock([new TextRun("  ", null, false, false)]);
        var document = new BlockDocument(
        [
            new ParagraphBlock([]),
            blank,
            new HeadingBlock(2, string.Empty),
            new HeadingBlock(3, " "),
            new QuoteBlock([new ParagraphBlock([]), blank]),
            new CalloutBlock(CalloutKind.Tip, [new ParagraphBlock([])]),
            new GalleryBlock([new BlockImage(Gone, "x"), new BlockImage(Guid.Parse("22222222-3333-4444-8555-666666666666"), "y")]),
        ]);

        var body = BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true));

        Assert.Empty(body.Parts);
    }

    [Fact]
    public void An_empty_list_item_keeps_its_place_and_a_callout_with_a_list_shows()
    {
        var document = new BlockDocument(
        [
            new CalloutBlock(CalloutKind.Note, [new BulletListBlock([new ListItem(new ParagraphBlock([]), null)])]),
            new QuoteBlock([new ParagraphBlock([]), new ParagraphBlock([new TextRun("kept", null, false, false)])]),
        ]);

        var html = SingleHtml(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true)));

        Assert.Equal("<aside class=\"note\"><p><strong>Note</strong></p><ul><li></li></ul></aside><blockquote><p>kept</p></blockquote>", html);
    }

    [Fact]
    public void A_photo_with_no_files_is_left_out_and_reported_once()
    {
        var document = new BlockDocument(
        [
            new ImageBlock(new BlockImage(Gone, "gone")),
            new GalleryBlock([new BlockImage(Gone, "again"), new BlockImage(PhotoB, "B")]),
        ]);

        var body = BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true));

        Assert.Equal([Gone], body.MissingPhotos);
        Assert.Equal(
            "<figure class=\"gallery\">" + Picture("b", 800, 1200, "B", GallerySizes, eager: false) + "</figure>",
            SingleHtml(body));
    }

    // RND-006: with no featured image, the body's first photo is the page's largest paint when it comes among the first
    // three blocks that show - after a short opening, the usual food-blog start - and is asked for first; every other is lazy.
    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 2, true)]
    [InlineData(false, 3, false)]
    [InlineData(true, 0, false)]
    public void The_photo_that_opens_the_page_loads_first(bool featured, int paragraphsBefore, bool eager)
    {
        Block[] blocks =
        [
            new ParagraphBlock([]),
            .. Enumerable.Range(0, paragraphsBefore).Select(i => (Block)Paragraph($"words {i}")),
            new ImageBlock(new BlockImage(PhotoA, "A")),
            new ImageBlock(new BlockImage(PhotoB, "B")),
        ];

        var images = Images(BlockHtmlRenderer.Render(new BlockDocument(blocks), new BodyRenderContext(Photos, featured)));

        Assert.Equal(eager ? "high" : null, images[0].GetAttribute("fetchpriority"));
        Assert.Equal(eager ? null : "lazy", images[0].GetAttribute("loading"));
        Assert.All(images.Skip(1), image => Assert.Equal("lazy", image.GetAttribute("loading")));
    }

    [Fact]
    public void A_gallery_that_opens_the_page_loads_its_first_photo_first()
    {
        var document = new BlockDocument(
        [
            new GalleryBlock([new BlockImage(Gone, "gone"), new BlockImage(PhotoA, "A"), new BlockImage(PhotoB, "B")]),
            new ImageBlock(new BlockImage(PhotoA, "again")),
        ]);

        var images = Images(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, HasFeaturedImage: false)));

        Assert.Equal(["high", null, null], images.Select(i => i.GetAttribute("fetchpriority")));
        Assert.Equal([null, "lazy", "lazy"], images.Select(i => i.GetAttribute("loading")));
    }

    // One address, one link: a link whose words are partly bold is one link to a screen reader, never two side by side.
    [Fact]
    public void Neighbouring_runs_with_one_address_are_one_link()
    {
        var document = new BlockDocument(
        [
            new ParagraphBlock(
            [
                new TextRun("the ", "https://example.com/a", false, false),
                new TextRun("best", "https://example.com/a", true, false),
                new TextRun(" tart", "https://example.com/a", false, true),
                new TextRun(" and ", null, false, false),
                new TextRun("more", "https://example.com/b", false, false),
                new TextRun("!", "https://example.com/a", false, false),
            ]),
        ]);

        var html = SingleHtml(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true)));

        Assert.Equal(
            "<p><a href=\"https://example.com/a\">the <strong>best</strong><em> tart</em></a> and "
            + "<a href=\"https://example.com/b\">more</a><a href=\"https://example.com/a\">!</a></p>",
            html);
    }

    // WCAG 1.3.1: what a callout is, said in words a screen reader reads - the site's own, encoded like any.
    [Fact]
    public void A_callout_says_what_it_is_in_the_sites_words()
    {
        var document = new BlockDocument(
        [
            new CalloutBlock(CalloutKind.Tip, [Paragraph("a")]),
            new CalloutBlock(CalloutKind.Note, [Paragraph("b")]),
        ]);

        var html = SingleHtml(BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true, new CalloutLabels("Astuce", "Note & <à lire>"))));

        Assert.Equal(
            "<aside class=\"tip\"><p><strong>Astuce</strong></p><p>a</p></aside>"
            + "<aside class=\"note\"><p><strong>Note &amp; &lt;à lire&gt;</strong></p><p>b</p></aside>",
            html);
    }

    [Fact]
    public void A_photo_without_a_size_is_a_builders_bug()
    {
        var photos = new Dictionary<Guid, BodyPhoto> { [PhotoA] = Photo("a", 0, 100) };

        Assert.Throws<ArgumentException>(() =>
            BlockHtmlRenderer.Render(new BlockDocument([new ImageBlock(new BlockImage(PhotoA, "A"))]), new BodyRenderContext(photos, true)));
    }

    [Fact]
    public void A_recipe_card_below_the_top_level_is_a_bug()
    {
        var document = new BlockDocument([new CalloutBlock(CalloutKind.Tip, [new RecipeCardBlock(RecipeOne)])]);

        Assert.Throws<ArgumentException>(() => BlockHtmlRenderer.Render(document, new BodyRenderContext(Photos, true)));
    }

    [Theory]
    [InlineData(VideoProvider.Youtube, "dQw4w9WgXc")]
    [InlineData(VideoProvider.Youtube, "dQw4w9WgXcQ\"x")]
    [InlineData(VideoProvider.Vimeo, "0123")]
    [InlineData(VideoProvider.Vimeo, "76979871&autoplay=1")]
    public void A_video_id_no_embed_can_take_is_a_builders_bug(VideoProvider provider, string id) =>
        Assert.Throws<ArgumentException>(() =>
            BlockHtmlRenderer.Render(new BlockDocument([new VideoBlock(provider, id)]), new BodyRenderContext(Photos, true)));

    [Theory]
    [InlineData(VideoProvider.Youtube, "dQw4w9WgXcQ", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", "Video from YouTube")]
    [InlineData(VideoProvider.Vimeo, "76979871", "https://player.vimeo.com/video/76979871?dnt=1", "Video from Vimeo")]
    public void A_video_is_built_from_its_host_and_id(VideoProvider provider, string id, string address, string title)
    {
        Assert.Equal(address, VideoEmbeds.Address(provider, id));
        Assert.Equal(title, VideoEmbeds.Title(provider));
        Assert.True(BodyHtmlAllowList.IsVideoEmbed(address));
    }

    private static BlockDocument EveryBlock() => new(
    [
        new ParagraphBlock(
        [
            new TextRun("Hello ", null, false, false),
            new TextRun("world", null, true, false),
            new TextRun(", ", null, false, false),
            new TextRun("here", "https://example.com/a?b=1&c=2", true, true),
            new TextRun("mail", "mailto:robin@example.com", false, false),
            new TextRun("!", null, false, true),
        ]),
        new ParagraphBlock([]),
        new HeadingBlock(2, "The shell"),
        new HeadingBlock(3, "Crème brûlée"),
        new BulletListBlock(
        [
            new ListItem(Paragraph("one"), new OrderedListBlock(3, [new ListItem(Paragraph("a"), null)])),
            new ListItem(new ParagraphBlock([]), null),
        ]),
        new OrderedListBlock(1, [new ListItem(Paragraph("x"), null)]),
        new QuoteBlock([Paragraph("quoted")]),
        new CalloutBlock(CalloutKind.Tip, [Paragraph("tip"), new BulletListBlock([new ListItem(Paragraph("t"), null)])]),
        new CalloutBlock(CalloutKind.Note, [Paragraph("note")]),
        new ImageBlock(new BlockImage(PhotoA, "A pie")),
        new GalleryBlock([new BlockImage(PhotoA, string.Empty), new BlockImage(PhotoB, "B")]),
        new VideoBlock(VideoProvider.Youtube, "dQw4w9WgXcQ"),
        new VideoBlock(VideoProvider.Vimeo, "76979871"),
        new DividerBlock(),
        new RecipeCardBlock(RecipeOne),
        Paragraph("after"),
        new RecipeCardBlock(RecipeTwo),
    ]);

    private static Dictionary<string, (BlockDocument, BodyRenderContext)> Documents() => new(StringComparer.Ordinal)
    {
        ["every block, featured image"] = (EveryBlock(), new BodyRenderContext(Photos, true)),
        ["every block, no featured image"] = (EveryBlock(), new BodyRenderContext(Photos, false)),
        ["photo first"] = (new BlockDocument([new ImageBlock(new BlockImage(PhotoA, "\"A\" & <B>"))]), new BodyRenderContext(Photos, false)),
        ["gallery first, labels of its own"] = (new BlockDocument(
        [
            new GalleryBlock([new BlockImage(PhotoA, "A"), new BlockImage(PhotoB, string.Empty)]),
            new CalloutBlock(CalloutKind.Tip, [Paragraph("t")]),
        ]), new BodyRenderContext(Photos, false, new CalloutLabels("Astuce \"&\" <x>", "Note"))),
        ["one link across marks"] = (new BlockDocument(
        [
            new ParagraphBlock(
            [
                new TextRun("a", "https://example.com/?q=1&r=2", false, false),
                new TextRun("b", "https://example.com/?q=1&r=2", true, true),
                new TextRun("c", null, false, true),
            ]),
        ]), new BodyRenderContext(Photos, true)),
        ["every mark"] = (new BlockDocument(
        [
            new ParagraphBlock(
            [
                new TextRun("a", null, true, true),
                new TextRun("b", "https://example.com/", false, true),
                new TextRun("c", "http://example.com/x#y", true, false),
                new TextRun("d", "https://example.com/", true, true),
                new TextRun("e & <f>", null, false, false),
            ]),
        ]), new BodyRenderContext(Photos, true)),
        ["deep lists"] = (new BlockDocument(
        [
            new OrderedListBlock(9_999,
            [
                new ListItem(Paragraph("1"), new BulletListBlock(
                [
                    new ListItem(Paragraph("2"), new OrderedListBlock(2, [new ListItem(Paragraph("3"), null)])),
                ])),
            ]),
        ]), new BodyRenderContext(Photos, true)),
    };

    private static ParagraphBlock Paragraph(string text) => new([new TextRun(text, null, false, false)]);

    private static BodyPhoto Photo(string folder, int width, int height) => new(
        width,
        height,
        $"/media/{folder}/{width}.jpg",
        [
            new ImageSource(ImageFormat.Avif, $"/media/{folder}/640.avif 640w, /media/{folder}/{width}.avif {width}w"),
            new ImageSource(ImageFormat.Webp, $"/media/{folder}/640.webp 640w, /media/{folder}/{width}.webp {width}w"),
            new ImageSource(ImageFormat.Jpeg, $"/media/{folder}/640.jpg 640w, /media/{folder}/{width}.jpg {width}w"),
        ]);

    private static string Picture(string folder, int width, int height, string alt, string sizes, bool eager) =>
        $"<picture><source type=\"image/avif\" srcset=\"/media/{folder}/640.avif 640w, /media/{folder}/{width}.avif {width}w\" sizes=\"{sizes}\">"
        + $"<source type=\"image/webp\" srcset=\"/media/{folder}/640.webp 640w, /media/{folder}/{width}.webp {width}w\" sizes=\"{sizes}\">"
        + $"<img src=\"/media/{folder}/{width}.jpg\" srcset=\"/media/{folder}/640.jpg 640w, /media/{folder}/{width}.jpg {width}w\" sizes=\"{sizes}\""
        + $" width=\"{width}\" height=\"{height}\" alt=\"{alt}\""
        + (eager ? " fetchpriority=\"high\">" : " loading=\"lazy\">")
        + "</picture>";

    private static List<AngleSharp.Dom.IElement> Images(RenderedBody body) =>
        [.. body.Parts.OfType<RenderedHtml>().SelectMany(part => BodyHtmlSanitizerTests.Parse(part.Html.Value).QuerySelectorAll("img"))];

    private static string Html(RenderedBodyPart part) => Assert.IsType<RenderedHtml>(part).Html.Value;

    private static string SingleHtml(RenderedBody body) => Html(Assert.Single(body.Parts));

    private static string Describe(RenderedBodyPart part) => part switch
    {
        RenderedHtml html => html.Html.Value,
        RenderedRecipeCard card => $"card {card.RecipeId} {card.Anchor}",
        _ => part.ToString()!,
    };
}
