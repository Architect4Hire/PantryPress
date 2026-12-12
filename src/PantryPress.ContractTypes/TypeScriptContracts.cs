using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace PantryPress.ContractTypes;

/// <summary>
/// Writes TypeScript for a set of .NET contracts from the serializer's own view of them (PP7.2b): the names, order, and
/// nullability of each property, the kebab-case names of each enum, and each union's <c>kind</c> are read from the
/// <see cref="JsonTypeInfo"/> the contracts are written with, never worked out separately, so the TypeScript says what the JSON
/// is. Records become read-only interfaces, enums literal unions (no TypeScript enum, so nothing reaches the browser), unions
/// a type of their members, lists read-only arrays, and string maps read-only records. Anything else is refused.
/// </summary>
public sealed class TypeScriptContracts
{
    private readonly JsonSerializerOptions options;
    private readonly Queue<Type> pending = new();
    private readonly HashSet<Type> seen = [];
    private readonly Dictionary<Type, string> discriminators = [];
    private readonly Dictionary<string, Type> names = new(StringComparer.Ordinal);
    private readonly StringBuilder output = new();

    private TypeScriptContracts(JsonSerializerOptions options) => this.options = options;

    /// <summary>
    /// The TypeScript for <paramref name="root"/> and every type it reaches, in the order first reached, each declared once.
    /// </summary>
    public static string Write(Type root, JsonSerializerOptions options, string header)
    {
        var writer = new TypeScriptContracts(options);
        writer.output.Append(header);
        writer.Reach(root);
        while (writer.pending.Count > 0)
        {
            writer.Declare(writer.pending.Dequeue());
        }

        return writer.output.ToString();
    }

    private void Reach(Type type)
    {
        if (seen.Add(type))
        {
            if (names.TryGetValue(type.Name, out var other))
            {
                throw new NotSupportedException($"{type.FullName} and {other.FullName} would share one TypeScript name.");
            }

            names[type.Name] = type;
            pending.Enqueue(type);
        }
    }

    private void Declare(Type type)
    {
        output.Append('\n');
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type).Cast<object>()
                .Select(value => Quote(JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(value, type, options))!));
            output.Append($"export type {type.Name} = {string.Join(" | ", values)};\n");
            return;
        }

        var info = options.GetTypeInfo(type);
        if (info.Kind != JsonTypeInfoKind.Object)
        {
            throw new NotSupportedException($"{type.FullName} is not a record the generator can declare.");
        }

        if (info.PolymorphismOptions is { } polymorphism)
        {
            if (!type.IsAbstract || polymorphism.TypeDiscriminatorPropertyName != "kind")
            {
                throw new NotSupportedException($"{type.FullName}: a union is an abstract record told apart by 'kind'.");
            }

            var members = new List<string>();
            foreach (var derived in polymorphism.DerivedTypes)
            {
                if (derived.TypeDiscriminator is not string kind)
                {
                    throw new NotSupportedException($"{derived.DerivedType.FullName} needs a string kind.");
                }

                discriminators[derived.DerivedType] = kind;
                members.Add(derived.DerivedType.Name);
                Reach(derived.DerivedType);
            }

            output.Append($"export type {type.Name} = {string.Join(" | ", members)};\n");
            return;
        }

        if (type.IsAbstract)
        {
            throw new NotSupportedException($"{type.FullName} is abstract but declares no union.");
        }

        output.Append($"export interface {type.Name} {{\n");
        if (discriminators.TryGetValue(type, out var discriminator))
        {
            output.Append($"  readonly kind: {Quote(discriminator)};\n");
        }

        foreach (var property in info.Properties)
        {
            if (property.Get is null || property.IsExtensionData)
            {
                throw new NotSupportedException($"{type.FullName}.{property.Name} is not a plain written property.");
            }

            output.Append($"  readonly {property.Name}: {Reference(type, property)};\n");
        }

        output.Append("}\n");
    }

    private string Reference(Type owner, JsonPropertyInfo property)
    {
        var type = property.PropertyType;
        var underlying = Nullable.GetUnderlyingType(type);
        var nullable = property.IsGetNullable || underlying is not null;
        var text = Name(underlying ?? type, $"{owner.Name}.{property.Name}");
        return nullable ? $"{text} | null" : text;
    }

    private string Name(Type type, string where)
    {
        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(bool))
        {
            return "boolean";
        }

        if (type == typeof(int))
        {
            return "number";
        }

        if (type.IsEnum)
        {
            Reach(type);
            return type.Name;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
        {
            var arguments = type.GetGenericArguments();
            if (arguments[0] != typeof(string) || arguments[1] != typeof(string))
            {
                throw new NotSupportedException($"{where}: only a map of strings to strings is allowed.");
            }

            return "Readonly<Record<string, string>>";
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var element = type.GetGenericArguments()[0];
            if (Nullable.GetUnderlyingType(element) is not null)
            {
                throw new NotSupportedException($"{where}: a list holds no nulls.");
            }

            return $"readonly {Name(element, where)}[]";
        }

        if (type.IsClass && type.Namespace is not null && type != typeof(object) && !type.Namespace.StartsWith("System", StringComparison.Ordinal))
        {
            if (type.BaseType is { } baseType && options.GetTypeInfo(baseType).PolymorphismOptions is not null)
            {
                // Written alone, a union's member has no kind, so it is only ever reached through its union.
                throw new NotSupportedException($"{where}: name the union {baseType.Name}, not its member {type.Name}.");
            }

            Reach(type);
            return type.Name;
        }

        throw new NotSupportedException($"{where}: {type.FullName} has no TypeScript form here.");
    }

    private static string Quote(string text) => $"'{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}'";
}
