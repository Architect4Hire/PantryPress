using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Reads a block document as sent and checks it against the schema (POST-001, POST-002; PP5.2). It is the authority: the
/// editor checks no attribute value in stored JSON (the PP5.1 spike), so nothing is believed because the editor sent it.
/// It accepts the canonical form the admin editor writes and refuses anything else it can see - an unknown node, mark,
/// attribute, or key; a block where it may not stand; marks repeated or out of order; an empty <c>content</c> or
/// <c>marks</c> list; two neighbouring runs with the same marks - each failure at its own JSON path, at most
/// <see cref="BlockDocumentLimits.MaxReportedFailures"/> of them. Pure: no I/O, no clock, no culture.
/// <para>
/// What it cannot see is the model binder's: the API reads bodies with ASP.NET Core's web defaults, so a key's case, the
/// order of keys, white space, and a key given twice (the last one wins) are settled before this runs, and a value of the
/// wrong JSON kind (<c>"type": 5</c>) is the binder's 400. None of that reaches storage: what is stored and hashed is
/// always <see cref="BlockDocumentJson"/>'s writing of the document this returns, never the bytes a caller sent.
/// </para>
/// </summary>
public static class BlockDocumentReader
{
    /// <summary>
    /// What the editor never sends: a client that is out of date, or not the editor at all. Worded for any caller - the
    /// editor and a publishing-API client alike - so the editor says what to do next itself (PP5.7).
    /// </summary>
    public const string NotOurs = "This part of the post isn't one we can keep.";

    public const string UnknownVersion = "This post is in a format we don't know.";

    public const string NoContent = "Send the post's content.";

    public const string Broken = "This has a character we can't keep. Retype it and try again.";

    public const string BadLink = "Link to a web address starting https:// or http://, or to an email address starting mailto:.";

    public const string LinkTooLong = "Keep each link to 2,048 characters.";

    public const string AltTooLong = "Keep the description of each photo to 500 characters.";

    public const string AltBroken = "Keep the description of each photo on one line, with no character we can't keep.";

    public const string GalleryCount = "A gallery holds 2 to 24 photos.";

    public const string GalleryTwice = "This photo is in the gallery twice.";

    public const string BadVideo = "Use a video on YouTube or Vimeo.";

    public const string TooManyRecipeCards = "A post holds up to 10 recipe cards.";

    public const string RecipeTwice = "This recipe is in the post twice.";

    public const string ListTooDeep = "Lists can be nested up to 3 levels deep.";

    public const string TooLong = "This post is too long to keep. Split it into two posts.";

    private static readonly string[] NoAttrs = [];

    /// <summary>
    /// The document read and checked, or null when anything failed; each failure goes to <paramref name="fail"/> as a JSON
    /// path (after <paramref name="prefix"/>) and a plain-language message.
    /// </summary>
    public static BlockDocument? Read(BlockDocumentInput input, string prefix, Action<string, string> fail)
    {
        var reading = new Reading(prefix, fail);
        var document = reading.Document(input);
        return reading.Failed ? null : document;
    }

    private sealed class Reading(string prefix, Action<string, string> fail)
    {
        private readonly HashSet<Guid> recipes = [];
        private int failures;
        private int nodes;
        private int textLength;

        public bool Failed => failures > 0;

        public BlockDocument? Document(BlockDocumentInput input)
        {
            Unknown(input.Unknown, string.Empty);
            if (input.Version != BlockDocument.CurrentVersion)
            {
                Fail("version", UnknownVersion);
            }

            if (input.Doc is not { } doc)
            {
                Fail("doc", NoContent);
                return null;
            }

            const string path = "doc";
            if (doc.Type != BlockDocumentSchema.Doc)
            {
                Fail(path + ".type", NotOurs);
                return null;
            }

            Element(doc, path, NoAttrs, contentAllowed: true);
            if (RequiredContent(doc, path) is not { } content)
            {
                return null;
            }

            if (content.Count > BlockDocumentLimits.MaxTopLevelBlocks)
            {
                Fail(path + ".content", TooLong);
            }

            var blocks = new List<Block>(content.Count);
            for (var i = 0; i < content.Count; i++)
            {
                if (TopLevel(content[i], $"{path}.content[{i}]") is { } block)
                {
                    blocks.Add(block);
                }
            }

            if (nodes > BlockDocumentLimits.MaxNodes || textLength > BlockDocumentLimits.MaxTextLength)
            {
                Fail(path, TooLong);
            }

            return new BlockDocument(blocks);
        }

        private Block? TopLevel(BlockNodeInput? node, string path)
        {
            if (node is null)
            {
                Fail(path, NotOurs);
                return null;
            }

            nodes++;
            switch (node.Type)
            {
                case BlockDocumentSchema.Paragraph:
                    return Paragraph(node, path);
                case BlockDocumentSchema.Heading:
                    return Heading(node, path);
                case BlockDocumentSchema.BulletList or BlockDocumentSchema.OrderedList:
                    return List(node, path, depth: 1);
                case BlockDocumentSchema.Blockquote:
                    return Quote(node, path);
                case BlockDocumentSchema.Callout:
                    return Callout(node, path);
                case BlockDocumentSchema.Image:
                    return Image(node, path);
                case BlockDocumentSchema.Gallery:
                    return Gallery(node, path);
                case BlockDocumentSchema.Video:
                    return Video(node, path);
                case BlockDocumentSchema.RecipeCard:
                    return RecipeCard(node, path);
                case BlockDocumentSchema.HorizontalRule:
                    Element(node, path, NoAttrs, contentAllowed: false);
                    return new DividerBlock();
                default:
                    Fail(path + ".type", NotOurs);
                    return null;
            }
        }

        private ParagraphBlock Paragraph(BlockNodeInput node, string path)
        {
            Element(node, path, NoAttrs, contentAllowed: true);
            return new ParagraphBlock(Runs(node.Content, path + ".content", marksAllowed: true));
        }

        private HeadingBlock Heading(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["level"], contentAllowed: true);
            var level = 2;
            if (attrs is not null && !(Int(attrs["level"], out level) && level is 2 or 3))
            {
                Fail(path + ".attrs.level", NotOurs);
            }

            // A heading takes no marks, so the rule that neighbouring runs differ leaves it one run at most.
            var runs = Runs(node.Content, path + ".content", marksAllowed: false);
            return new HeadingBlock(level, runs.Count == 0 ? string.Empty : runs[0].Text);
        }

        private ListBlock List(BlockNodeInput node, string path, int depth)
        {
            var ordered = node.Type == BlockDocumentSchema.OrderedList;
            var attrs = Element(node, path, ordered ? ["start"] : NoAttrs, contentAllowed: true);
            var start = 1;
            if (attrs is not null && !(Int(attrs["start"], out start) && start is >= 1 and <= BlockDocumentLimits.MaxOrderedListStart))
            {
                Fail(path + ".attrs.start", NotOurs);
            }

            var items = new List<ListItem>();
            if (depth > BlockDocumentLimits.MaxListDepth)
            {
                // Refused, and read no further: a caller in process has no JSON depth limit to stop it.
                Fail(path, ListTooDeep);
                return ordered ? new OrderedListBlock(start, items) : new BulletListBlock(items);
            }

            if (RequiredContent(node, path) is { } content)
            {
                for (var i = 0; i < content.Count; i++)
                {
                    if (Item(content[i], $"{path}.content[{i}]", depth) is { } item)
                    {
                        items.Add(item);
                    }
                }
            }

            return ordered ? new OrderedListBlock(start, items) : new BulletListBlock(items);
        }

        // A list item is a paragraph, then at most one list nested under it.
        private ListItem? Item(BlockNodeInput? node, string path, int depth)
        {
            if (node is null || node.Type != BlockDocumentSchema.ListItem)
            {
                Fail(node is null ? path : path + ".type", NotOurs);
                return null;
            }

            nodes++;
            Element(node, path, NoAttrs, contentAllowed: true);
            if (RequiredContent(node, path) is not { } content)
            {
                return null;
            }

            if (content.Count > 2)
            {
                Fail(path + ".content", NotOurs);
                return null;
            }

            var first = content[0];
            ParagraphBlock? paragraph = null;
            if (first?.Type == BlockDocumentSchema.Paragraph)
            {
                nodes++;
                paragraph = Paragraph(first, path + ".content[0]");
            }
            else
            {
                Fail(first is null ? path + ".content[0]" : path + ".content[0].type", NotOurs);
            }

            ListBlock? nested = null;
            if (content.Count == 2)
            {
                var second = content[1];
                if (second?.Type is BlockDocumentSchema.BulletList or BlockDocumentSchema.OrderedList)
                {
                    nodes++;
                    nested = List(second, path + ".content[1]", depth + 1);
                }
                else
                {
                    Fail(second is null ? path + ".content[1]" : path + ".content[1].type", NotOurs);
                }
            }

            return paragraph is null ? null : new ListItem(paragraph, nested);
        }

        private QuoteBlock Quote(BlockNodeInput node, string path)
        {
            Element(node, path, NoAttrs, contentAllowed: true);
            var paragraphs = new List<ParagraphBlock>();
            if (RequiredContent(node, path) is not { } content)
            {
                return new QuoteBlock(paragraphs);
            }

            for (var i = 0; i < content.Count; i++)
            {
                var child = content[i];
                var childPath = $"{path}.content[{i}]";
                if (child?.Type == BlockDocumentSchema.Paragraph)
                {
                    nodes++;
                    paragraphs.Add(Paragraph(child, childPath));
                }
                else
                {
                    Fail(child is null ? childPath : childPath + ".type", NotOurs);
                }
            }

            return new QuoteBlock(paragraphs);
        }

        // A callout holds paragraphs and lists: a tip's steps, a note's options. Never another callout, a photo, or a card.
        private CalloutBlock Callout(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["kind"], contentAllowed: true);
            var kind = CalloutKind.Tip;
            if (attrs is not null)
            {
                switch (StringValue(attrs["kind"]))
                {
                    case "tip":
                        kind = CalloutKind.Tip;
                        break;
                    case "note":
                        kind = CalloutKind.Note;
                        break;
                    default:
                        Fail(path + ".attrs.kind", NotOurs);
                        break;
                }
            }

            var blocks = new List<Block>();
            if (RequiredContent(node, path) is not { } content)
            {
                return new CalloutBlock(kind, blocks);
            }

            for (var i = 0; i < content.Count; i++)
            {
                var child = content[i];
                var childPath = $"{path}.content[{i}]";
                switch (child?.Type)
                {
                    case BlockDocumentSchema.Paragraph:
                        nodes++;
                        blocks.Add(Paragraph(child, childPath));
                        break;
                    case BlockDocumentSchema.BulletList or BlockDocumentSchema.OrderedList:
                        nodes++;
                        blocks.Add(List(child, childPath, depth: 1));
                        break;
                    default:
                        Fail(child is null ? childPath : childPath + ".type", NotOurs);
                        break;
                }
            }

            return new CalloutBlock(kind, blocks);
        }

        private ImageBlock? Image(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["mediaId", "alt"], contentAllowed: false);
            if (attrs is null)
            {
                return null;
            }

            var image = Photo(attrs["mediaId"], attrs["alt"], path + ".attrs");
            return image is null ? null : new ImageBlock(image);
        }

        private GalleryBlock? Gallery(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["images"], contentAllowed: false);
            if (attrs is null)
            {
                return null;
            }

            var imagesPath = path + ".attrs.images";
            var images = attrs["images"];
            if (images.ValueKind != JsonValueKind.Array)
            {
                Fail(imagesPath, NotOurs);
                return null;
            }

            var count = images.GetArrayLength();
            if (count is < BlockDocumentLimits.MinGalleryImages or > BlockDocumentLimits.MaxGalleryImages)
            {
                Fail(imagesPath, GalleryCount);
            }

            var photos = new List<BlockImage>(count);
            var seen = new HashSet<Guid>();
            var index = 0;
            foreach (var entry in images.EnumerateArray())
            {
                nodes++;
                var entryPath = $"{imagesPath}[{index++}]";
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    Fail(entryPath, NotOurs);
                    continue;
                }

                JsonElement? mediaId = null;
                JsonElement? alt = null;
                foreach (var property in entry.EnumerateObject())
                {
                    if (Name(property) is not { } name)
                    {
                        Fail(entryPath, Broken);
                        continue;
                    }

                    switch (name)
                    {
                        case "mediaId" when mediaId is null:
                            mediaId = property.Value;
                            break;
                        case "alt" when alt is null:
                            alt = property.Value;
                            break;
                        default:
                            Fail($"{entryPath}.{name}", NotOurs);
                            break;
                    }
                }

                if (mediaId is null || alt is null)
                {
                    Fail(mediaId is null ? entryPath + ".mediaId" : entryPath + ".alt", NotOurs);
                    continue;
                }

                if (Photo(mediaId.Value, alt.Value, entryPath) is { } photo)
                {
                    if (seen.Add(photo.MediaId))
                    {
                        photos.Add(photo);
                    }
                    else
                    {
                        Fail(entryPath + ".mediaId", GalleryTwice);
                    }
                }
            }

            return new GalleryBlock(photos);
        }

        private BlockImage? Photo(JsonElement mediaId, JsonElement alt, string path)
        {
            var id = Id(mediaId);
            if (id is null)
            {
                Fail(path + ".mediaId", NotOurs);
            }

            var text = StringValue(alt, out var broken);
            if (text is null)
            {
                Fail(path + ".alt", broken ? AltBroken : NotOurs);
            }
            else if (!BlockText.IsWellFormed(text))
            {
                Fail(path + ".alt", AltBroken);
                text = null;
            }
            else if (text.Length > BlockDocumentLimits.MaxAltLength)
            {
                Fail(path + ".alt", AltTooLong);
                text = null;
            }
            else
            {
                textLength += text.Length;
            }

            return id is { } value && text is not null ? new BlockImage(value, text) : null;
        }

        private VideoBlock? Video(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["provider", "videoId"], contentAllowed: false);
            if (attrs is null)
            {
                return null;
            }

            VideoProvider? provider = StringValue(attrs["provider"]) switch
            {
                "youtube" => VideoProvider.Youtube,
                "vimeo" => VideoProvider.Vimeo,
                _ => null,
            };
            if (provider is null)
            {
                Fail(path + ".attrs.provider", BadVideo);
                return null;
            }

            var videoId = StringValue(attrs["videoId"]);
            if (videoId is null || !BlockVideos.IsVideoId(provider.Value, videoId))
            {
                Fail(path + ".attrs.videoId", BadVideo);
                return null;
            }

            return new VideoBlock(provider.Value, videoId);
        }

        private RecipeCardBlock? RecipeCard(BlockNodeInput node, string path)
        {
            var attrs = Element(node, path, ["recipeId"], contentAllowed: false);
            if (attrs is null)
            {
                return null;
            }

            if (Id(attrs["recipeId"]) is not { } recipeId)
            {
                Fail(path + ".attrs.recipeId", NotOurs);
                return null;
            }

            if (!recipes.Add(recipeId))
            {
                Fail(path + ".attrs.recipeId", RecipeTwice);
                return null;
            }

            if (recipes.Count > BlockDocumentLimits.MaxRecipeCards)
            {
                Fail(path, TooManyRecipeCards);
                return null;
            }

            return new RecipeCardBlock(recipeId);
        }

        private List<TextRun> Runs(IReadOnlyList<BlockNodeInput?>? content, string path, bool marksAllowed)
        {
            var runs = new List<TextRun>();
            if (content is null)
            {
                return runs;
            }

            for (var i = 0; i < content.Count; i++)
            {
                var runPath = $"{path}[{i}]";
                if (Run(content[i], runPath, marksAllowed) is not { } run)
                {
                    continue;
                }

                if (runs.Count != 0 && runs[^1] is var previous
                    && previous.Link == run.Link && previous.Bold == run.Bold && previous.Italic == run.Italic)
                {
                    Fail(runPath, NotOurs);
                }

                runs.Add(run);
            }

            return runs;
        }

        private TextRun? Run(BlockNodeInput? node, string path, bool marksAllowed)
        {
            if (node is null || node.Type != BlockDocumentSchema.Text)
            {
                Fail(node is null ? path : path + ".type", NotOurs);
                return null;
            }

            nodes++;
            Unknown(node.Unknown, path + ".");
            if (node.Attrs is not null)
            {
                Fail(path + ".attrs", NotOurs);
            }

            if (node.Content is not null)
            {
                Fail(path + ".content", NotOurs);
            }

            var text = node.Text;
            if (string.IsNullOrEmpty(text))
            {
                Fail(path + ".text", NotOurs);
                text = null;
            }
            else if (!BlockText.IsWellFormed(text))
            {
                Fail(path + ".text", Broken);
                text = null;
            }
            else
            {
                textLength += text.Length;
            }

            string? link = null;
            var bold = false;
            var italic = false;
            if (node.Marks is { } marks)
            {
                if (!marksAllowed || marks.Count == 0)
                {
                    Fail(path + ".marks", NotOurs);
                }
                else
                {
                    var last = -1;
                    for (var k = 0; k < marks.Count; k++)
                    {
                        var markPath = $"{path}.marks[{k}]";
                        var mark = marks[k];
                        var rank = mark is null ? -1 : IndexOf(BlockDocumentSchema.MarkTypes, mark.Type);
                        if (mark is null || rank < 0)
                        {
                            Fail(mark is null ? markPath : markPath + ".type", NotOurs);
                            continue;
                        }

                        if (rank <= last)
                        {
                            Fail(markPath, NotOurs);
                        }

                        last = rank;
                        Unknown(mark.Unknown, markPath + ".");
                        switch (mark.Type)
                        {
                            case BlockDocumentSchema.Link:
                                link = Link(mark, markPath);
                                break;
                            case BlockDocumentSchema.Bold:
                                bold = true;
                                NoMarkAttrs(mark, markPath);
                                break;
                            default:
                                italic = true;
                                NoMarkAttrs(mark, markPath);
                                break;
                        }
                    }
                }
            }

            return text is null ? null : new TextRun(text, link, bold, italic);
        }

        private string? Link(BlockMarkInput mark, string path)
        {
            if (mark.Attrs is null)
            {
                Fail(path + ".attrs", NotOurs);
                return null;
            }

            foreach (var key in mark.Attrs.Keys)
            {
                if (key != "href")
                {
                    Fail($"{path}.attrs.{key}", NotOurs);
                }
            }

            var broken = false;
            if (!mark.Attrs.TryGetValue("href", out var value) || StringValue(value, out broken) is not { } href)
            {
                Fail(path + ".attrs.href", broken ? Broken : NotOurs);
                return null;
            }

            if (href.Length > BlockDocumentLimits.MaxLinkLength)
            {
                Fail(path + ".attrs.href", LinkTooLong);
                return null;
            }

            if (!BlockLinks.IsAllowed(href))
            {
                Fail(path + ".attrs.href", BadLink);
                return null;
            }

            return href;
        }

        private void NoMarkAttrs(BlockMarkInput mark, string path)
        {
            if (mark.Attrs is not null)
            {
                Fail(path + ".attrs", NotOurs);
            }
        }

        /// <summary>
        /// The checks every element node shares: no unknown key, no marks or text, attributes exactly as named (none when
        /// <paramref name="names"/> is empty), and content only where allowed and never an empty list. Answers the
        /// attributes when every named one is there, else null.
        /// </summary>
        private IReadOnlyDictionary<string, JsonElement>? Element(BlockNodeInput node, string path, string[] names, bool contentAllowed)
        {
            Unknown(node.Unknown, path + ".");
            if (node.Marks is not null)
            {
                Fail(path + ".marks", NotOurs);
            }

            if (node.Text is not null)
            {
                Fail(path + ".text", NotOurs);
            }

            if (node.Content is { } content && (!contentAllowed || content.Count == 0))
            {
                Fail(path + ".content", NotOurs);
            }

            if (names.Length == 0)
            {
                if (node.Attrs is not null)
                {
                    Fail(path + ".attrs", NotOurs);
                }

                return null;
            }

            if (node.Attrs is not { } attrs)
            {
                Fail(path + ".attrs", NotOurs);
                return null;
            }

            foreach (var key in attrs.Keys)
            {
                if (IndexOf(names, key) < 0)
                {
                    Fail($"{path}.attrs.{key}", NotOurs);
                }
            }

            var complete = true;
            foreach (var name in names)
            {
                if (!attrs.ContainsKey(name))
                {
                    Fail($"{path}.attrs.{name}", NotOurs);
                    complete = false;
                }
            }

            return complete ? attrs : null;
        }

        /// <summary>
        /// The content of a node that must hold some, or null. Missing content is reported here; an empty list was already
        /// reported by <see cref="Element"/>, and is not reported twice.
        /// </summary>
        private IReadOnlyList<BlockNodeInput?>? RequiredContent(BlockNodeInput node, string path)
        {
            if (node.Content is null)
            {
                Fail(path + ".content", NotOurs);
                return null;
            }

            return node.Content.Count == 0 ? null : node.Content;
        }

        private void Unknown(IDictionary<string, JsonElement>? unknown, string path)
        {
            if (unknown is null)
            {
                return;
            }

            foreach (var key in unknown.Keys.Order(StringComparer.Ordinal))
            {
                Fail(path + key, NotOurs);
            }
        }

        private void Fail(string path, string message)
        {
            if (++failures <= BlockDocumentLimits.MaxReportedFailures)
            {
                fail(prefix + path, message);
            }
        }

        private static int IndexOf(IReadOnlyList<string> list, string? value)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string? StringValue(JsonElement value) => StringValue(value, out _);

        /// <summary>
        /// A string attribute's value, or null. Attributes are bound as raw JSON, so their escapes are read only here, and
        /// half of a surrogate pair written as an escape (<c>"Pie \ud83c"</c>, an emoji cut in two) would throw from
        /// <see cref="JsonElement.GetString"/>. It is a broken character, refused like any other (<paramref name="broken"/>),
        /// never a server error.
        /// </summary>
        private static string? StringValue(JsonElement value, out bool broken)
        {
            broken = false;
            if (value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            try
            {
                return value.GetString();
            }
            catch (InvalidOperationException)
            {
                broken = true;
                return null;
            }
        }

        private static string? Name(JsonProperty property)
        {
            try
            {
                return property.Name;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool Int(JsonElement value, out int number)
        {
            number = 0;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
        }

        // An id as the server writes it: a GUID in lower-case "D" form, never the empty one.
        private static Guid? Id(JsonElement value) =>
            StringValue(value) is { Length: 36 } text
            && Guid.TryParseExact(text, "D", out var id)
            && id != Guid.Empty
            && string.Equals(id.ToString("D"), text, StringComparison.Ordinal)
                ? id
                : null;
    }
}
