using System.Text.Json;
using System.Text.Json.Serialization;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// A block document as a caller sends it (POST-001; PP5.2): <c>{ "version": 1, "doc": { "type": "doc", ... } }</c>, the
/// editor's own JSON inside a versioned envelope. It binds anything shaped like a tree, so that the schema's refusals come
/// from <c>BlockDocumentReader</c> at their own JSON paths. A key the format does not have is kept in
/// <see cref="Unknown"/> for the reader to name. A JSON <c>null</c> reads the same as a key left out. A value of the wrong
/// JSON kind (<c>"type": 5</c>, <c>"content": {}</c>, <c>"version": "1"</c>) and a broken character in text are refused
/// by the binder first, as a 400 the route declares.
/// </summary>
public sealed record BlockDocumentInput([property: JsonNumberHandling(JsonNumberHandling.Strict)] int? Version, BlockNodeInput? Doc)
{
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Unknown { get; init; }
}

/// <summary>
/// One node of the tree as sent: ProseMirror's JSON shape (<c>type</c>, <c>attrs</c>, <c>content</c>, <c>marks</c>,
/// <c>text</c>). Nothing here is trusted: the reader checks every part against the schema.
/// </summary>
public sealed record BlockNodeInput(
    string? Type,
    IReadOnlyDictionary<string, JsonElement>? Attrs,
    IReadOnlyList<BlockNodeInput?>? Content,
    IReadOnlyList<BlockMarkInput?>? Marks,
    string? Text)
{
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Unknown { get; init; }
}

/// <summary>One mark on a text node as sent: <c>link</c>, <c>bold</c>, or <c>italic</c>, and nothing else.</summary>
public sealed record BlockMarkInput(string? Type, IReadOnlyDictionary<string, JsonElement>? Attrs)
{
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Unknown { get; init; }
}
