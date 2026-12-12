using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

/// <summary>
/// The one way page data is written and read (ARCH-005; PP7.2b), by the build (PP7.11), the page-data endpoint (PP7.13), and
/// the generator of the site's TypeScript. Writing is deterministic: the same document always writes the same bytes, in the
/// records' order, every property present (a missing value is <c>null</c>, never left out), every map in ordinal order of its
/// keys, enums in kebab-case (api-contract.md), each union's <c>kind</c> first. Reading is strict: a property missing,
/// unknown, repeated, or in another case, <c>null</c> where the contract allows none (a list's item and a map's value
/// included), an enum not spelled exactly, and an unknown <c>kind</c>, are each refused. Both hold the rules a type cannot
/// (<see cref="Problem"/>), so a document that breaks one is never written and never served.
/// </summary>
public static partial class PageDataJson
{
    /// <summary>The settings every page-data document is written and read with.</summary>
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    /// <summary>The same settings, indented: for examples a person reads, never for what is stored or served.</summary>
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    /// <summary>Writes a document; one that breaks a rule is a bug in what built it (<see cref="InvalidOperationException"/>).</summary>
    public static string Write(PageDataDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Problem(document) is { } problem)
        {
            throw new InvalidOperationException($"Page data that breaks its contract is never written: {problem}");
        }

        return JsonSerializer.Serialize(document, Options);
    }

    /// <summary>Reads a document, refusing anything the contract does not allow (<see cref="JsonException"/>).</summary>
    public static PageDataDocument Read(string json)
    {
        var document = JsonSerializer.Deserialize<PageDataDocument>(json, Options)
            ?? throw new JsonException("A page-data document is never null.");
        return Problem(document) is { } problem ? throw new JsonException(problem) : document;
    }

    /// <summary>
    /// What, if anything, breaks a rule no type can hold. The theme is written into the site root's attributes and a
    /// <c>&lt;style&gt;</c> block, so its names and values are held to a shape that cannot leave either; a card's default
    /// variant is a real one; a video's id is one its host could have.
    /// </summary>
    public static string? Problem(PageDataDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var theme = document.SiteData.Theme;
        return Map(theme.Attributes, AttributeName(), "an attribute")
            ?? Map(theme.Tokens.Light, LightToken(), "a light token")
            ?? Map(theme.Tokens.Dark, DarkToken(), "a dark token")
            ?? Map(theme.Tokens.Shared, SharedToken(), "a shared token")
            ?? theme.Classes.Where(c => !Word().IsMatch(c)).Select(c => $"'{c}' is not a class the site root may carry.").FirstOrDefault()
            ?? Cards(document.Page).Select(CardProblem).FirstOrDefault(p => p is not null);
    }

    private static string? Map(IReadOnlyDictionary<string, string> map, Regex names, string what)
    {
        foreach (var (name, value) in map)
        {
            if (!names.IsMatch(name))
            {
                return $"'{name}' is not {what}'s name.";
            }

            if (value.Length == 0 || value.Any(c => char.IsControl(c) || "<>{};\\".Contains(c, StringComparison.Ordinal)))
            {
                return $"{what} '{name}' has a value that could leave its place.";
            }
        }

        return null;
    }

    private static IEnumerable<RecipeCard> Cards(PageData page) => page switch
    {
        PostPage post => post.Body.OfType<RecipeCardSegment>().Select(s => s.Card),
        PrintPage print => [print.Card],
        _ => [],
    };

    private static string? CardProblem(RecipeCard card)
    {
        if (card.DefaultVariant < 0 || card.DefaultVariant >= card.Variants.Count)
        {
            return $"Card '{card.Anchor}' names default variant {card.DefaultVariant} of {card.Variants.Count}.";
        }

        return card.Video is { } video && !VideoId().IsMatch(video.Id)
            ? $"Card '{card.Anchor}' names a video id its host could not have."
            : null;
    }

    [GeneratedRegex("^data-[a-z]+(-[a-z]+)*$")]
    private static partial Regex AttributeName();

    [GeneratedRegex("^--L-[a-z]+(-[a-z]+)*$")]
    private static partial Regex LightToken();

    [GeneratedRegex("^--D-[a-z]+(-[a-z]+)*$")]
    private static partial Regex DarkToken();

    [GeneratedRegex("^--[a-z]+(-[a-z]+)*$")]
    private static partial Regex SharedToken();

    [GeneratedRegex("^[a-z]+(-[a-z]+)*$")]
    private static partial Regex Word();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex VideoId();

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = indented,
            IndentSize = 2,
            NewLine = "\n",
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,

            // Page data is read by JSON.parse on the SSR server and never placed in HTML as it is, so only what JSON itself
            // requires is escaped: sanitized HTML and the blogger's words keep their characters, and the documents stay small.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(new KebabCaseEnums());
        options.Converters.Add(new OrdinalStringMap());
        options.Converters.Add(new ListsWithoutNulls());
        options.MakeReadOnly();
        return options;
    }

    // Enums by their kebab-case names (api-contract.md), or the wire name a member declares, read exactly:
    // JsonStringEnumConverter would also read a name in any case, so a drifted writer would go unnoticed.
    private sealed class KebabCaseEnums : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(KebabCaseEnum<>).MakeGenericType(typeToConvert))!;
    }

    private sealed class KebabCaseEnum<T> : JsonConverter<T>
        where T : struct, Enum
    {
        private static readonly Dictionary<T, string> Names = Enum.GetValues<T>().ToDictionary(
            v => v,
            v => typeof(T).GetField(v.ToString())?.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name
                ?? JsonNamingPolicy.KebabCaseLower.ConvertName(v.ToString()));

        private static readonly Dictionary<string, T> Values = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException($"A {typeof(T).Name} is written as its name.");
            }

            var name = reader.GetString()!;
            return Values.TryGetValue(name, out var value)
                ? value
                : throw new JsonException($"'{name}' is not a {typeof(T).Name}.");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Names.TryGetValue(value, out var name)
                ? name
                : throw new JsonException($"{value} is not a named {typeof(T).Name}."));
    }

    // A map of strings, written in ordinal order of its keys whatever order it was filled in, read refusing a null value or a
    // repeated key.
    private sealed class OrdinalStringMap : JsonConverter<IReadOnlyDictionary<string, string>>
    {
        public override IReadOnlyDictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("A map is an object.");
            }

            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var key = reader.GetString()!;
                reader.Read();
                if (reader.TokenType != JsonTokenType.String)
                {
                    throw new JsonException($"The map's '{key}' is not a string.");
                }

                if (!map.TryAdd(key, reader.GetString()!))
                {
                    throw new JsonException($"The map names '{key}' twice.");
                }
            }

            return map;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (key, text) in value.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.WriteString(key, text ?? throw new JsonException($"The map's '{key}' is null."));
            }

            writer.WriteEndObject();
        }
    }

    // A list never holds a null, which the serializer's own nullability checks do not reach.
    private sealed class ListsWithoutNulls : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(IReadOnlyList<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(ListWithoutNulls<>).MakeGenericType(typeToConvert.GetGenericArguments()))!;
    }

    private sealed class ListWithoutNulls<T> : JsonConverter<IReadOnlyList<T>>
    {
        public override IReadOnlyList<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("A list is an array.");
            }

            var items = new List<T>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.Null)
                {
                    throw new JsonException("A list holds no null.");
                }

                items.Add(JsonSerializer.Deserialize<T>(ref reader, options)!);
            }

            return items;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var item in value)
            {
                if (item is null)
                {
                    throw new JsonException("A list holds no null.");
                }

                JsonSerializer.Serialize(writer, item, options);
            }

            writer.WriteEndArray();
        }
    }
}
