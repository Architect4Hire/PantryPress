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
/// blogger's wording is kept exactly or not at all. A revision is never rewritten, so a build that bumps
/// <see cref="CurrentVersion"/> adds an arm to <see cref="Read"/> for the new format and keeps every older one, or the
/// history already written stops opening; today there is one format, and anything else is refused rather than guessed at.
/// Pure.
/// </summary>
internal static class PostSnapshotJson
{
    /// <summary>The format this writes. A new format is a new number, and the reader keeps every old one.</summary>
    public const int CurrentVersion = 1;

    private static readonly string[] PostProperties =
        ["id", "title", "slug", "excerpt", "seoTitle", "metaDescription", "canonicalUrl", "body"];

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
            writer.WriteEndObject();
        }

        var bytes = buffer.WrittenSpan;
        return new PostSnapshotDocument(Encoding.UTF8.GetString(bytes), SHA256.HashData(bytes));
    }

    /// <summary>
    /// The snapshot <paramref name="json"/> holds, written in format <paramref name="version"/>. It is read as strictly as
    /// it was written - every property, in its order, and nothing else - because a snapshot this writer did not make is a
    /// bug, and throws.
    /// </summary>
    public static PostSnapshot Read(int version, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (version != CurrentVersion)
        {
            throw new NotSupportedException($"Post snapshot format {version} is not one this build has ever written.");
        }

        using var document = Parsed(json);
        var post = Properties(document.RootElement, PostProperties);
        return new PostSnapshot(
            new PostId(Id(post[0])),
            RequiredText(post[1]),
            RequiredText(post[2]),
            OptionalText(post[3]),
            OptionalText(post[4]),
            OptionalText(post[5]),
            OptionalText(post[6]),
            BlockDocumentJson.Read(post[7]));
    }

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
