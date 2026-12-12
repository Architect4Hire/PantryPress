using System.Globalization;
using System.Text;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// The files of one photo in a post's body, as the page-data build found them (PP7.11): what <see cref="Image"/> holds but
/// its words, which are the post's own for each use (PP6.1a).
/// </summary>
/// <param name="Width">Its width at its largest, in pixels.</param>
/// <param name="Height">Its height at its largest, in pixels.</param>
/// <param name="Src">The largest JPEG, a path under <see cref="BodyHtmlAllowList.MediaPathPrefix"/>.</param>
/// <param name="Sources">One <c>srcset</c> per format, best first.</param>
internal sealed record BodyPhoto(int Width, int Height, string Src, IReadOnlyList<ImageSource> Sources);

/// <summary>What a body is rendered with beyond its blocks.</summary>
/// <param name="Photos">The files of every photo the body may show, by media id; a photo not here is left out.</param>
/// <param name="HasFeaturedImage">
/// Whether the page shows a featured image above the body. Without one, the body's first photo, when it comes among its
/// first <see cref="BlockHtmlRenderer.LeadBlocks"/> blocks, is the page's largest paint and is asked for first (RND-006).
/// </param>
/// <param name="Labels">The words a callout is labelled with, in the site's language; English when none are given.</param>
internal sealed record BodyRenderContext(IReadOnlyDictionary<Guid, BodyPhoto> Photos, bool HasFeaturedImage, CalloutLabels? Labels = null);

/// <summary>
/// The visible words that say what a callout is (WCAG 1.3.1): written into the HTML as text, because a class alone tells a
/// screen reader nothing and a theme's CSS-made label is no label (F87). PP7.11 gives the site's own words.
/// </summary>
/// <param name="Tip">A tip's label.</param>
/// <param name="Note">A note's label.</param>
internal sealed record CalloutLabels(string Tip, string Note)
{
    public static CalloutLabels English { get; } = new("Tip", "Note");
}

/// <summary>A piece of a rendered body, in order: sanitized HTML, or the place of a recipe card.</summary>
internal abstract record RenderedBodyPart;

/// <summary>Blocks as sanitized HTML, for an <c>HtmlSegment</c>.</summary>
internal sealed record RenderedHtml(SanitizedHtml Html) : RenderedBodyPart;

/// <summary>Where a recipe card goes, and the anchor its card carries (the jump link's target is the first).</summary>
internal sealed record RenderedRecipeCard(Guid RecipeId, string Anchor) : RenderedBodyPart;

/// <summary>A rendered body.</summary>
/// <param name="Parts">The body in order; never two HTML parts side by side, and none empty.</param>
/// <param name="MissingPhotos">The photos the body names that the context had no files for, each once, in order.</param>
internal sealed record RenderedBody(IReadOnlyList<RenderedBodyPart> Parts, IReadOnlyList<Guid> MissingPhotos);

/// <summary>
/// A post's block document as HTML (RND-002; PP7.3), when page data is built: every block the reader accepted, written with
/// only the tags and attributes of <see cref="BodyHtmlAllowList"/>, every word encoded, and the whole passed through
/// <see cref="BodyHtmlSanitizer"/>, whose output is what ships. Pure and deterministic: the same document and context give
/// the same bytes.
/// <para>
/// What it writes:
/// <list type="bullet">
/// <item>A paragraph is <c>p</c>; marks nest <c>a</c>, <c>strong</c>, <c>em</c> in the schema's order, and neighbouring runs
/// with one address are one link, never two side by side to the same place. A paragraph or a
/// heading with no words but white space is left out: it shows nothing, and an empty heading misleads a screen reader. An
/// empty list item stays, because its place in the list is the blogger's.</item>
/// <item>A heading is <c>h2</c> or <c>h3</c> with an id (<see cref="BodyAnchors"/>).</item>
/// <item>Lists are <c>ul</c> and <c>ol</c> (<c>start</c> when not 1); an item's paragraph is its text, with no <c>p</c>.</item>
/// <item>A quote is <c>blockquote</c>; a callout is <c>aside class="tip|note"</c> opening with its label as text
/// (<c>&lt;p&gt;&lt;strong&gt;Tip&lt;/strong&gt;&lt;/p&gt;</c>). Either is left out when nothing in it shows.</item>
/// <item>A photo is <c>figure class="image"</c> around a <c>picture</c>: AVIF and WebP sources, then the JPEG, with its
/// width, height, and the post's words for it (empty is decoration). A gallery is <c>figure class="gallery"</c>. Every
/// photo is lazy but one: with no featured image above the body, its first photo - a gallery's first included - is the
/// page's largest paint when it comes among the first <see cref="LeadBlocks"/> blocks, and is asked for first. A photo the
/// context has no files for is left out and reported, never shown broken.</item>
/// <item>A video is <c>figure class="video"</c> around a lazy, sandboxed frame of <see cref="VideoEmbeds"/>.</item>
/// <item>A divider is <c>hr</c>. A recipe card ends the HTML before it and is a part of its own.</item>
/// </list>
/// </para>
/// </summary>
internal static class BlockHtmlRenderer
{
    /// <summary>
    /// How wide a body photo is shown, for the browser to choose a width before the layout is known: the column, until the
    /// layout shell (PP7.5) settles it.
    /// </summary>
    public const string PhotoSizes = "(min-width: 48rem) 45rem, 100vw";

    /// <summary>How wide one photo of a gallery is shown: two to a row.</summary>
    public const string GalleryPhotoSizes = "(min-width: 48rem) 22rem, 50vw";

    /// <summary>How many shown blocks may come before a photo that is still the first thing a reader sees.</summary>
    public const int LeadBlocks = 3;

    public static RenderedBody Render(BlockDocument document, BodyRenderContext context)
    {
        var (parts, missing) = RenderUnsanitized(document, context);
        return new RenderedBody(
            [.. parts.Select(part => part switch
            {
                UnsanitizedHtml html => new RenderedHtml(BodyHtmlSanitizer.Sanitize(html.Html)),
                _ => part,
            })],
            missing);
    }

    /// <summary>The renderer's own HTML before the sanitizer, for the tests that prove the sanitizer changes none of it.</summary>
    internal static (IReadOnlyList<RenderedBodyPart> Parts, IReadOnlyList<Guid> MissingPhotos) RenderUnsanitized(
        BlockDocument document,
        BodyRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);
        return new Writer(context).Write(document);
    }

    /// <summary>HTML not yet sanitized; never leaves this class but for its tests.</summary>
    internal sealed record UnsanitizedHtml(string Html) : RenderedBodyPart;

    private sealed class Writer(BodyRenderContext context)
    {
        private readonly List<RenderedBodyPart> parts = [];
        private readonly List<Guid> missing = [];
        private readonly BodyAnchors anchors = new();
        private readonly StringBuilder html = new();
        private readonly CalloutLabels labels = context.Labels ?? CalloutLabels.English;
        private int shown;
        private bool leadDecided;

        public (IReadOnlyList<RenderedBodyPart>, IReadOnlyList<Guid>) Write(BlockDocument document)
        {
            foreach (var block in document.Blocks)
            {
                var before = html.Length;
                var cardsBefore = parts.Count;
                TopLevel(block);
                if (html.Length != before || parts.Count != cardsBefore)
                {
                    shown++;
                }
            }

            Flush();
            return (parts, missing);
        }

        private void TopLevel(Block block)
        {
            switch (block)
            {
                case RecipeCardBlock card:
                    Flush();
                    parts.Add(new RenderedRecipeCard(card.RecipeId, anchors.NextRecipeCard()));
                    break;
                default:
                    Inner(block);
                    break;
            }
        }

        private void Flush()
        {
            if (html.Length > 0)
            {
                parts.Add(new UnsanitizedHtml(html.ToString()));
                html.Clear();
            }
        }

        private void Inner(Block block)
        {
            switch (block)
            {
                case ParagraphBlock paragraph when Shows(paragraph):
                    html.Append("<p>");
                    Runs(paragraph.Text);
                    html.Append("</p>");
                    break;
                case ParagraphBlock:
                    break;
                case HeadingBlock heading when !string.IsNullOrWhiteSpace(heading.Text):
                    {
                        var tag = heading.Level == 2 ? "h2" : "h3";
                        html.Append('<').Append(tag).Append(" id=\"").Append(anchors.ForHeading(heading.Text)).Append("\">");
                        Text(heading.Text);
                        html.Append("</").Append(tag).Append('>');
                        break;
                    }
                case HeadingBlock:
                    break;
                case ListBlock list:
                    List(list);
                    break;
                case QuoteBlock quote when quote.Paragraphs.Any(Shows):
                    html.Append("<blockquote>");
                    foreach (var paragraph in quote.Paragraphs)
                    {
                        Inner(paragraph);
                    }

                    html.Append("</blockquote>");
                    break;
                case QuoteBlock:
                    break;
                case CalloutBlock callout when callout.Content.Any(part => part is not ParagraphBlock paragraph || Shows(paragraph)):
                    html.Append("<aside class=\"").Append(callout.Kind == CalloutKind.Tip ? "tip" : "note").Append("\"><p><strong>");
                    Text(callout.Kind == CalloutKind.Tip ? labels.Tip : labels.Note);
                    html.Append("</strong></p>");
                    foreach (var part in callout.Content)
                    {
                        Inner(part);
                    }

                    html.Append("</aside>");
                    break;
                case CalloutBlock:
                    break;
                case ImageBlock image:
                    Image(image.Image);
                    break;
                case GalleryBlock gallery:
                    Gallery(gallery);
                    break;
                case VideoBlock video:
                    {
                        // The id's shape was checked at the save (BlockVideos); one that is not an embed here is a builder's bug, never
                        // a frame the sanitizer quietly drops.
                        var address = VideoEmbeds.Address(video.Provider, video.VideoId);
                        if (!BodyHtmlAllowList.IsVideoEmbed(address))
                        {
                            throw new ArgumentException("A video block holds an id its host's embed cannot take.", nameof(block));
                        }

                        html.Append("<figure class=\"video\"><iframe src=\"");
                        Attribute(address);
                        html.Append("\" title=\"").Append(VideoEmbeds.Title(video.Provider))
                            .Append("\" loading=\"lazy\" allow=\"").Append(BodyHtmlAllowList.VideoAllow)
                            .Append("\" referrerpolicy=\"").Append(BodyHtmlAllowList.VideoReferrerPolicy)
                            .Append("\" sandbox=\"").Append(BodyHtmlAllowList.VideoSandbox)
                            .Append("\"></iframe></figure>");
                        break;
                    }
                case DividerBlock:
                    html.Append("<hr>");
                    break;
                case RecipeCardBlock:
                    throw new ArgumentException("A recipe card stands at the top level of a post (PP5.2).", nameof(block));
                default:
                    throw new ArgumentOutOfRangeException(nameof(block), block.GetType().Name, "Not a block of the post schema.");
            }
        }

        private static bool Shows(ParagraphBlock paragraph) => paragraph.Text.Any(run => !string.IsNullOrWhiteSpace(run.Text));

        private void List(ListBlock list)
        {
            if (list is OrderedListBlock ordered)
            {
                html.Append(ordered.Start == 1 ? "<ol>" : $"<ol start=\"{ordered.Start.ToString(CultureInfo.InvariantCulture)}\">");
            }
            else
            {
                html.Append("<ul>");
            }

            foreach (var item in list.Items)
            {
                html.Append("<li>");
                Runs(item.Paragraph.Text);
                if (item.Nested is not null)
                {
                    List(item.Nested);
                }

                html.Append("</li>");
            }

            html.Append(list is OrderedListBlock ? "</ol>" : "</ul>");
        }

        private void Runs(IReadOnlyList<TextRun> runs)
        {
            string? link = null;
            foreach (var run in runs)
            {
                if (!string.Equals(run.Link, link, StringComparison.Ordinal))
                {
                    html.Append(link is not null ? "</a>" : string.Empty);
                    if (run.Link is not null)
                    {
                        html.Append("<a href=\"");
                        Attribute(run.Link);
                        html.Append("\">");
                    }

                    link = run.Link;
                }

                html.Append(run.Bold ? "<strong>" : string.Empty).Append(run.Italic ? "<em>" : string.Empty);
                Text(run.Text);
                html.Append(run.Italic ? "</em>" : string.Empty).Append(run.Bold ? "</strong>" : string.Empty);
            }

            html.Append(link is not null ? "</a>" : string.Empty);
        }

        // Whether the photo about to be written is the page's largest paint: the body's first, with no featured image above
        // it, among its first lead blocks. Decided once, at the first photo shown.
        private bool Lead()
        {
            if (context.HasFeaturedImage || leadDecided)
            {
                return false;
            }

            leadDecided = true;
            return shown < LeadBlocks;
        }

        private void Image(BlockImage image)
        {
            if (Photo(image.MediaId) is not { } photo)
            {
                return;
            }

            html.Append("<figure class=\"image\">");
            Picture(photo, image.Alt, PhotoSizes, Lead());
            html.Append("</figure>");
        }

        private void Gallery(GalleryBlock gallery)
        {
            var pictures = gallery.Images.Select(image => (image, photo: Photo(image.MediaId))).Where(p => p.photo is not null).ToList();
            if (pictures.Count == 0)
            {
                return;
            }

            html.Append("<figure class=\"gallery\">");
            foreach (var (image, photo) in pictures)
            {
                Picture(photo!, image.Alt, GalleryPhotoSizes, Lead());
            }

            html.Append("</figure>");
        }

        private BodyPhoto? Photo(Guid mediaId)
        {
            if (context.Photos.TryGetValue(mediaId, out var photo))
            {
                return photo;
            }

            if (!missing.Contains(mediaId))
            {
                missing.Add(mediaId);
            }

            return null;
        }

        private void Picture(BodyPhoto photo, string alt, string sizes, bool eager)
        {
            if (photo.Width <= 0 || photo.Height <= 0)
            {
                throw new ArgumentException("A photo readers are sent has a size.", nameof(photo));
            }

            html.Append("<picture>");
            foreach (var source in photo.Sources.Where(s => s.Format != ImageFormat.Jpeg))
            {
                html.Append("<source type=\"").Append(source.Format == ImageFormat.Avif ? "image/avif" : "image/webp")
                    .Append("\" srcset=\"");
                Attribute(source.Srcset);
                html.Append("\" sizes=\"").Append(sizes).Append("\">");
            }

            html.Append("<img src=\"");
            Attribute(photo.Src);
            html.Append('"');
            if (photo.Sources.FirstOrDefault(s => s.Format == ImageFormat.Jpeg) is { } jpeg)
            {
                html.Append(" srcset=\"");
                Attribute(jpeg.Srcset);
                html.Append("\" sizes=\"").Append(sizes).Append('"');
            }

            html.Append(" width=\"").Append(photo.Width.ToString(CultureInfo.InvariantCulture))
                .Append("\" height=\"").Append(photo.Height.ToString(CultureInfo.InvariantCulture))
                .Append("\" alt=\"");
            Attribute(alt);
            html.Append(eager ? "\" fetchpriority=\"high\">" : "\" loading=\"lazy\">");
            html.Append("</picture>");
        }

        // Text as the sanitizer's own writer encodes it (HtmlFormatter), so passing it changes nothing: the blogger's words,
        // with only what HTML would read as markup or an entity escaped.
        private void Text(string text)
        {
            foreach (var c in text)
            {
                _ = c switch
                {
                    '&' => html.Append("&amp;"),
                    '<' => html.Append("&lt;"),
                    '>' => html.Append("&gt;"),
                    (char)0x00A0 => html.Append("&nbsp;"),
                    _ => html.Append(c),
                };
            }
        }

        private void Attribute(string value)
        {
            foreach (var c in value)
            {
                _ = c switch
                {
                    '&' => html.Append("&amp;"),
                    '"' => html.Append("&quot;"),
                    '<' => html.Append("&lt;"),
                    '>' => html.Append("&gt;"),
                    (char)0x00A0 => html.Append("&nbsp;"),
                    _ => html.Append(c),
                };
            }
        }
    }
}
