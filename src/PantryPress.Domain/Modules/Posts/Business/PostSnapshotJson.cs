using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The one writer and reader of a revision's snapshot (PP5.4). Writing is canonical, so the same words always make the same
/// bytes and the same hash - which is what tells a save that adds nothing from one that does:
/// <list type="bullet">
/// <item>every property is written, null or not, in one fixed order, with no white space;</item>
/// <item>the body is <see cref="BlockDocumentJson"/>'s canonical form, embedded as it stands (PP5.2);</item>
/// <item>text is the blogger's exactly, with every character outside ASCII escaped, so the bytes are ASCII.</item>
/// </list>
/// Text that is not well-formed UTF-16 - a lone surrogate - is refused, never written as a replacement character, since the
/// blogger's wording is kept exactly or not at all. A revision is never rewritten, so a build that adds a format adds an arm
/// to <see cref="Read"/> for it and keeps every older one, or the history already written stops opening; anything else is
/// refused rather than guessed at. Pure.
/// <para>
/// There are three formats. <see cref="CurrentVersion"/> (1) is a post's words, which every draft revision holds and every
/// save and history comparison hashes. A published revision holds the same words, written the same way, then everything
/// else a page is built from (ARCH-004), so the build never reads the working copy: <see cref="FirstPublishedVersion"/> (2,
/// PP5.14) the categories and tags it was filed under, the recipe revisions its cards pinned, and the photos its body names;
/// <see cref="PublishedVersion"/> (3, PP6.1b) those, then the featured and pinnable images. Only format 3 is written now;
/// format 2 is read as a publish with neither image. <see cref="Read"/> answers the words of any of them, so history,
/// comparison, and restore read them all alike.
/// </para>
/// </summary>
internal static class PostSnapshotJson
{
    /// <summary>The words' format, which draft revisions are written in and saves are hashed in.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The first published format (PP5.14): the words, the filing, the pinned recipes, and the body's photos. Read, never written.</summary>
    public const int FirstPublishedVersion = 2;

    /// <summary>The published revision's format (PP6.1b): format 2's, then the featured and pinnable images.</summary>
    public const int PublishedVersion = 3;

    private static readonly string[] PostProperties =
        ["id", "title", "slug", "excerpt", "seoTitle", "metaDescription", "canonicalUrl", "body"];

    private static readonly string[] FirstPublishedProperties = [.. PostProperties, "categories", "tags", "recipes", "media"];

    private static readonly string[] PublishedProperties = [.. FirstPublishedProperties, "featuredImage", "pinnableImage"];

    private static readonly string[] ImageProperties = ["mediaId", "alt"];

    private static readonly string[] TermProperties = ["id", "name", "slug"];

    private static readonly string[] RecipeProperties = ["recipe", "revision"];

    // Named, not left to the default: the encoder decides the stored bytes and so every revision's hash. The same encoder
    // the body's writer uses, so the whole snapshot is ASCII.
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false, Encoder = JavaScriptEncoder.Default };

    private static readonly JsonDocumentOptions ReaderOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    public static PostSnapshotDocument Write(PostSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            Words(writer, snapshot);
            writer.WriteEndObject();
        }

        var bytes = buffer.WrittenSpan;
        return new PostSnapshotDocument(Encoding.UTF8.GetString(bytes), SHA256.HashData(bytes));
    }

    /// <summary>
    /// A published revision's snapshot, in <see cref="PublishedVersion"/>: the words exactly as <see cref="Write"/> writes
    /// them, then the filing, recipes, and photos, each list in its own order - the blogger's for the filing, the reader's
    /// for the cards and photos - then the featured and pinnable images, each an object or null, so the same publish always
    /// makes the same bytes and the same hash. Format 2's bytes are exactly these up to the images.
    /// </summary>
    public static PostSnapshotDocument WritePublished(PublishedPostSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            Words(writer, snapshot.Words);
            Terms(writer, PublishedProperties[8], snapshot.Categories);
            Terms(writer, PublishedProperties[9], snapshot.Tags);
            writer.WriteStartArray(PublishedProperties[10]);
            foreach (var recipe in snapshot.Recipes)
            {
                writer.WriteStartObject();
                writer.WriteString(RecipeProperties[0], recipe.RecipeId.ToString("D"));
                writer.WriteString(RecipeProperties[1], recipe.RevisionId.ToString("D"));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray(PublishedProperties[11]);
            foreach (var media in snapshot.Media)
            {
                writer.WriteStringValue(media.ToString("D"));
            }

            writer.WriteEndArray();
            Image(writer, PublishedProperties[12], snapshot.Images.Featured);
            Image(writer, PublishedProperties[13], snapshot.Images.Pinnable);
            writer.WriteEndObject();
        }

        var bytes = buffer.WrittenSpan;
        return new PostSnapshotDocument(Encoding.UTF8.GetString(bytes), SHA256.HashData(bytes));
    }

    private static void Words(Utf8JsonWriter writer, PostSnapshot snapshot)
    {
        writer.WriteString(PostProperties[0], snapshot.Id.Value.ToString("D"));
        Text(writer, PostProperties[1], snapshot.Title);
        Text(writer, PostProperties[2], snapshot.Slug);
        Text(writer, PostProperties[3], snapshot.Excerpt);
        Text(writer, PostProperties[4], snapshot.SeoTitle);
        Text(writer, PostProperties[5], snapshot.MetaDescription);
        Text(writer, PostProperties[6], snapshot.CanonicalUrl);

        // The body's own canonical bytes, embedded whole: one writer decides how a block document is written, and a
        // revision's hash moves only when the post's words do.
        writer.WritePropertyName(PostProperties[7]);
        writer.WriteRawValue(BlockDocumentJson.WriteUtf8(snapshot.Body));
    }

    private static void Image(Utf8JsonWriter writer, string name, PostImage? image)
    {
        if (image is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartObject(name);
        writer.WriteString(ImageProperties[0], image.MediaId.ToString("D"));
        Text(writer, ImageProperties[1], image.Alt);
        writer.WriteEndObject();
    }

    private static void Terms(Utf8JsonWriter writer, string name, IReadOnlyList<PostTermRef> terms)
    {
        writer.WriteStartArray(name);
        foreach (var term in terms)
        {
            writer.WriteStartObject();
            writer.WriteString(TermProperties[0], term.Id.ToString("D"));
            Text(writer, TermProperties[1], term.Name);
            Text(writer, TermProperties[2], term.Slug);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// The snapshot <paramref name="json"/> holds, written in format <paramref name="version"/>. It is read as strictly as
    /// it was written - every property, in its order, and nothing else - because a snapshot this writer did not make is a
    /// bug, and throws.
    /// </summary>
    public static PostSnapshot Read(int version, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = Parsed(json);
        return version switch
        {
            CurrentVersion => WordsOf(Properties(document.RootElement, PostProperties)),
            FirstPublishedVersion => WordsOf(Properties(document.RootElement, FirstPublishedProperties)),
            PublishedVersion => WordsOf(Properties(document.RootElement, PublishedProperties)),
            _ => throw new NotSupportedException($"Post snapshot format {version} is not one this build has ever written."),
        };
    }

    /// <summary>
    /// The whole of a published revision's snapshot, written in <see cref="PublishedVersion"/> or
    /// <see cref="FirstPublishedVersion"/>, read as strictly as it was written; format 2 held no images, so it reads as a
    /// publish of neither. A draft's format holds no filing or recipes, so it is refused rather than read as a publish of none.
    /// </summary>
    public static PublishedPostSnapshot ReadPublished(int version, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var names = version switch
        {
            FirstPublishedVersion => FirstPublishedProperties,
            PublishedVersion => PublishedProperties,
            _ => throw new NotSupportedException($"Post snapshot format {version} is not a published revision's."),
        };

        using var document = Parsed(json);
        var post = Properties(document.RootElement, names);
        return new PublishedPostSnapshot(
            WordsOf(post),
            TermsOf(post[8]),
            TermsOf(post[9]),
            [.. Items(post[10]).Select(r =>
            {
                var recipe = Properties(r, RecipeProperties);
                return new PublishedRecipe(Id(recipe[0]), Id(recipe[1]));
            })],
            [.. Items(post[11]).Select(Id)],
            version == PublishedVersion ? new PostImages(ImageOf(post[12]), ImageOf(post[13])) : PostImages.None);
    }

    private static PostImage? ImageOf(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var image = Properties(element, ImageProperties);
        return new PostImage(Id(image[0]), RequiredText(image[1]));
    }

    private static PostSnapshot WordsOf(JsonElement[] post) => new(
        new PostId(Id(post[0])),
        RequiredText(post[1]),
        RequiredText(post[2]),
        OptionalText(post[3]),
        OptionalText(post[4]),
        OptionalText(post[5]),
        OptionalText(post[6]),
        BlockDocumentJson.Read(post[7]));

    private static List<PostTermRef> TermsOf(JsonElement element) =>
    [
        .. Items(element).Select(t =>
        {
            var term = Properties(t, TermProperties);
            return new PostTermRef(Id(term[0]), RequiredText(term[1]), RequiredText(term[2]));
        }),
    ];

    private static IEnumerable<JsonElement> Items(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : throw Malformed("expected a list");

    // The column refuses anything that is not JSON (ISJSON), so this is unreachable from a stored row; a snapshot that is
    // not JSON is still a malformed snapshot rather than a reader's exception.
    private static JsonDocument Parsed(string json)
    {
        try
        {
            return JsonDocument.Parse(json, ReaderOptions);
        }
        catch (JsonException e)
        {
            throw Malformed(e.Message);
        }
    }

    private static void Text(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
            return;
        }

        RequireWellFormed(value, name);
        writer.WriteString(name, value);
    }

    /// <summary>
    /// A lone surrogate would be written as U+FFFD by the encoder and read back as something the blogger never wrote.
    /// Only that is refused here: a post's fields are plain text, and which characters one of them may hold at all is the
    /// save's to say (PP5.6), not this writer's. The body's own rule is <c>BlockText.IsWellFormed</c>, which is stricter
    /// because the editor writes no line break into a paragraph.
    /// </summary>
    internal static void RequireWellFormed(string value, string name)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                throw new ArgumentException(
                    $"The post's {name} holds a lone surrogate at {i}, which is not text; it cannot be kept exactly, so it is not kept at all.",
                    nameof(value));
            }
        }
    }

    // The object's values, which must be exactly these properties in exactly this order.
    private static JsonElement[] Properties(JsonElement element, string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Malformed($"expected an object with {string.Join(", ", names)}");
        }

        var properties = element.EnumerateObject().ToList();
        if (!properties.Select(p => p.Name).SequenceEqual(names, StringComparer.Ordinal))
        {
            throw Malformed($"expected exactly {string.Join(", ", names)}, in that order");
        }

        return [.. properties.Select(p => p.Value)];
    }

    private static Guid Id(JsonElement element) =>
        Guid.TryParseExact(RequiredText(element), "D", out var id) ? id : throw Malformed("expected an id");

    private static string RequiredText(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString()! : throw Malformed("expected text");

    private static string? OptionalText(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? null : RequiredText(element);

    private static FormatException Malformed(string what) => new($"A post snapshot is malformed: {what}.");
}
