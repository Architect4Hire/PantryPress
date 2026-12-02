namespace PantryPress.ApiService.Http;

/// <summary>
/// The route's body is a file's own bytes, read as a stream by the facade, never bound (PP6.2). The OpenAPI document declares
/// one <c>application/octet-stream</c> binary body; whatever content type a client sends is ignored, because it is never what
/// decides what the file is - the route's own 415 says what does. The query parameters it names are declared required: the
/// action binds them as nullable so its facade's validator, not the binder, answers one left out, in plain words.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class BinaryBodyAttribute(string description, params string[] requiredQuery) : Attribute
{
    public string Description { get; } = description;

    public IReadOnlyList<string> RequiredQuery { get; } = requiredQuery;
}

/// <summary>
/// A 201 with no <c>Location</c>, because the created thing has no route to read it at yet (PP6.2: a photo's own read
/// arrives with PP6.6, which removes this). The OpenAPI document leaves the header off this route's 201 alone.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class CreatedWithoutLocationAttribute : Attribute;
