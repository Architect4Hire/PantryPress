using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Writes a block document in its one canonical form (POST-001; PP5.2): the envelope <c>{"version":1,"doc":…}</c> around
/// the JSON the admin editor writes, with ProseMirror's key order (<c>type</c>, <c>attrs</c>, <c>content</c>, <c>marks</c>,
/// <c>text</c>), every attribute a node has and none it lacks, no empty <c>content</c> or <c>marks</c>, marks in schema
/// order, and no white space. The same document always gives the same bytes, so a revision's hash (PP5.4) depends only on
/// what the post says; the bytes are pinned by a golden test. Pure.
/// <para>
/// It writes only what the schema allows. A document the reader made always passes; one built in code that breaks the
/// schema (a <c>javascript:</c> link, a level 1 heading, an empty run) is a bug in its maker, so it throws rather than
/// store something the reader would refuse to read back.
/// </para>
/// </summary>
public static class BlockDocumentJson
{
    // Named, not left to the default: the encoder decides the stored bytes and so every revision's hash. It escapes
    // everything outside ASCII, and the HTML-sensitive characters, the same way every time.
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false, Encoder = JavaScriptEncoder.Default };

    // How the API binds a body (ASP.NET Core's web defaults), for reading this writer's own output back.
    private static readonly JsonSerializerOptions ReadBack = new(JsonSerializerDefaults.Web);

    public static string Write(BlockDocument document) => Encoding.UTF8.GetString(WriteUtf8(document));

    /// <summary>
    /// The document <paramref name="json"/> holds, read back through the same schema that wrote it (PP5.4): a stored body
    /// or a revision's, never a caller's bytes, which <c>BlockDocumentReader</c> reads at the facade edge instead. Anything
    /// this writer did not write - broken JSON, a stored <c>null</c>, an unknown node, a document from a format this build
    /// has never written - is a <see cref="FormatException"/>, because nothing else is ever stored. Internal, like the rest
    /// of Business: a host reaches Posts through its contracts.
    /// </summary>
    internal static BlockDocument Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Checked(Bound(() => JsonSerializer.Deserialize<BlockDocumentInput>(json, ReadBack)));
    }

    /// <summary>The document <paramref name="element"/> holds, read like <see cref="Read(string)"/>.</summary>
    internal static BlockDocument Read(JsonElement element) =>
        Checked(Bound(() => element.Deserialize<BlockDocumentInput>(ReadBack)));

    private static BlockDocumentInput Bound(Func<BlockDocumentInput?> bind)
    {
        try
        {
            return bind() ?? throw Malformed("it is null");
        }
        catch (JsonException e)
        {
            throw Malformed(e.Message);
        }
    }

    private static BlockDocument Checked(BlockDocumentInput input)
    {
        var failures = new List<string>();
        var document = BlockDocumentReader.Read(input, string.Empty, (path, message) => failures.Add($"{path}: {message}"));
        return document is not null && failures.Count == 0
            ? document
            : throw Malformed(string.Join("; ", failures));
    }

    private static FormatException Malformed(string why) =>
        new($"A stored block document is not one this writer wrote: {why}.");

    public static byte[] WriteUtf8(BlockDocument document)
    {
        var bytes = Unchecked(document);
        var failures = new List<string>();
        var input = JsonSerializer.Deserialize<BlockDocumentInput>(bytes, ReadBack)
            ?? throw new InvalidOperationException("A block document wrote as null.");
        BlockDocumentReader.Read(input, string.Empty, (path, message) => failures.Add($"{path}: {message}"));
        return failures.Count == 0
            ? bytes
            : throw new InvalidOperationException(
                "A block document built in code breaks the schema, so it is not written: " + string.Join("; ", failures));
    }

    private static byte[] Unchecked(BlockDocument document)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", BlockDocument.CurrentVersion);
            writer.WriteStartObject("doc");
            writer.WriteString("type", BlockDocumentSchema.Doc);
            writer.WriteStartArray("content");
            foreach (var block in document.Blocks)
            {
                Block(writer, block);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static void Block(Utf8JsonWriter writer, Block block)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                Paragraph(writer, paragraph);
                break;
            case HeadingBlock heading:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Heading);
                writer.WriteStartObject("attrs");
                writer.WriteNumber("level", heading.Level);
                writer.WriteEndObject();
                if (heading.Text.Length != 0)
                {
                    writer.WriteStartArray("content");
                    Run(writer, new TextRun(heading.Text, null, false, false));
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
                break;
            case ListBlock list:
                List(writer, list);
                break;
            case QuoteBlock quote:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Blockquote);
                writer.WriteStartArray("content");
                foreach (var paragraph in quote.Paragraphs)
                {
                    Paragraph(writer, paragraph);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                break;
            case CalloutBlock callout:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Callout);
                writer.WriteStartObject("attrs");
                writer.WriteString("kind", callout.Kind switch
                {
                    CalloutKind.Tip => "tip",
                    CalloutKind.Note => "note",
                    _ => throw new InvalidOperationException($"No wire name for callout kind {callout.Kind}."),
                });
                writer.WriteEndObject();
                writer.WriteStartArray("content");
                foreach (var inner in callout.Content)
                {
                    Block(writer, inner);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                break;
            case ImageBlock image:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Image);
                writer.WriteStartObject("attrs");
                PhotoProperties(writer, image.Image);
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;
            case GalleryBlock gallery:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Gallery);
                writer.WriteStartObject("attrs");
                writer.WriteStartArray("images");
                foreach (var photo in gallery.Images)
                {
                    writer.WriteStartObject();
                    PhotoProperties(writer, photo);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;
            case VideoBlock video:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Video);
                writer.WriteStartObject("attrs");
                writer.WriteString("provider", video.Provider switch
                {
                    VideoProvider.Youtube => "youtube",
                    VideoProvider.Vimeo => "vimeo",
                    _ => throw new InvalidOperationException($"No wire name for video provider {video.Provider}."),
                });
                writer.WriteString("videoId", video.VideoId);
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;
            case RecipeCardBlock card:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.RecipeCard);
                writer.WriteStartObject("attrs");
                writer.WriteString("recipeId", card.RecipeId.ToString("D"));
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;
            case DividerBlock:
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.HorizontalRule);
                writer.WriteEndObject();
                break;
            default:
                throw new InvalidOperationException($"No canonical form for {block.GetType().Name}.");
        }
    }

    private static void Paragraph(Utf8JsonWriter writer, ParagraphBlock paragraph)
    {
        writer.WriteStartObject();
        writer.WriteString("type", BlockDocumentSchema.Paragraph);
        if (paragraph.Text.Count != 0)
        {
            writer.WriteStartArray("content");
            foreach (var run in paragraph.Text)
            {
                Run(writer, run);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void List(Utf8JsonWriter writer, ListBlock list)
    {
        writer.WriteStartObject();
        if (list is OrderedListBlock ordered)
        {
            writer.WriteString("type", BlockDocumentSchema.OrderedList);
            writer.WriteStartObject("attrs");
            writer.WriteNumber("start", ordered.Start);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteString("type", BlockDocumentSchema.BulletList);
        }

        writer.WriteStartArray("content");
        foreach (var item in list.Items)
        {
            writer.WriteStartObject();
            writer.WriteString("type", BlockDocumentSchema.ListItem);
            writer.WriteStartArray("content");
            Paragraph(writer, item.Paragraph);
            if (item.Nested is { } nested)
            {
                List(writer, nested);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void Run(Utf8JsonWriter writer, TextRun run)
    {
        writer.WriteStartObject();
        writer.WriteString("type", BlockDocumentSchema.Text);
        if (run.Link is not null || run.Bold || run.Italic)
        {
            writer.WriteStartArray("marks");
            if (run.Link is { } href)
            {
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Link);
                writer.WriteStartObject("attrs");
                writer.WriteString("href", href);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            if (run.Bold)
            {
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Bold);
                writer.WriteEndObject();
            }

            if (run.Italic)
            {
                writer.WriteStartObject();
                writer.WriteString("type", BlockDocumentSchema.Italic);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteString("text", run.Text);
        writer.WriteEndObject();
    }

    private static void PhotoProperties(Utf8JsonWriter writer, BlockImage photo)
    {
        writer.WriteString("mediaId", photo.MediaId.ToString("D"));
        writer.WriteString("alt", photo.Alt);
    }
}
