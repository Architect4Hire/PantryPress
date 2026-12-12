using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PantryPress.ContractTypes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Tests.Rendering;

// PP7.2b (ARCH-004, ARCH-005): the page-data contracts. Every example round-trips to the same bytes; reading refuses
// anything the contract does not allow; every union member is registered and exercised; nothing private can be named; and
// the site's generated TypeScript is exactly what the generator writes now - the check that stands in for CI until PP19.
public sealed class PageDataContractTests
{
    private static readonly Assembly Domain = typeof(PageDataDocument).Assembly;

    private static readonly string Namespace = typeof(PageDataDocument).Namespace!;

    private static readonly DirectoryInfo Repository = DomainSource.Project.Parent!.Parent!;

    public static TheoryData<string> Examples() => [.. PageDataExamples.All.Select(e => e.Name)];

    [Theory]
    [MemberData(nameof(Examples))]
    public void Every_example_round_trips_to_the_same_bytes(string name)
    {
        var document = Example(name);

        var written = PageDataJson.Write(document);
        var read = PageDataJson.Read(written);

        Assert.Equal(written, PageDataJson.Write(read));
        Assert.Equal(written, PageDataJson.Write(PageDataJson.Read(JsonSerializer.Serialize(document, PageDataJson.Indented))));
        Assert.Equal(document.Page.GetType(), read.Page.GetType());
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Every_example_is_written_to_todays_schema_with_its_kind_first(string name)
    {
        var document = Example(name);
        var json = PageDataJson.Write(document);
        var kind = typeof(PageData).GetCustomAttributes<JsonDerivedTypeAttribute>()
            .Single(a => a.DerivedType == document.Page.GetType()).TypeDiscriminator;

        Assert.Equal(PageDataSchema.Version, document.SchemaVersion);
        Assert.StartsWith("{\"schemaVersion\":", json, StringComparison.Ordinal);
        Assert.Contains($"\"page\":{{\"kind\":\"{kind}\",", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Writing_keeps_the_bloggers_characters_and_writes_every_property()
    {
        var json = PageDataJson.Write(Example("post"));

        // Sanitized HTML and words are kept as they are, not escaped, and a value that is missing is written as null.
        Assert.Contains("<strong>contrast</strong>", json, StringComparison.Ordinal);
        Assert.Contains("\"text\":\"½×\"", json, StringComparison.Ordinal);
        Assert.Contains("\"jsonLd\":null", json, StringComparison.Ordinal);
        Assert.Contains("\"units\":\"as-written\"", json, StringComparison.Ordinal);
        Assert.Contains("\"unscaled\":\"unparsed\"", json, StringComparison.Ordinal);
    }

    // Reading is strict, so a document that drifted from the contract fails where it is read, never on a reader's page.
    [Theory]
    [InlineData("\"excerpt\":\"A sharp, silky tart with a crisp shell.\",", "", "a property left out")]
    [InlineData("\"excerpt\":", "\"subtitle\":\"x\",\"excerpt\":", "an unknown property")]
    [InlineData("\"title\":\"Lemon tart\",\"excerpt\"", "\"title\":null,\"excerpt\"", "null where none is allowed")]
    [InlineData("\"page\":{\"kind\":\"post\"", "\"page\":{\"kind\":\"recipe\"", "an unknown kind")]
    [InlineData("\"excerpt\":", "\"title\":\"Again\",\"excerpt\":", "a repeated property")]
    [InlineData("\"robots\":\"index\"", "\"robots\":0", "an enum as a number")]
    [InlineData("\"robots\":\"index\"", "\"robots\":\"Index\"", "an enum not in kebab-case")]
    [InlineData("\"title\":\"Lemon tart\",\"excerpt\"", "\"Title\":\"Lemon tart\",\"excerpt\"", "a property in another case")]
    [InlineData("\"equipment\":[", "\"equipment\":[null,", "a null in a list")]
    [InlineData("\"--L-bg\":\"#fffdf8\"", "\"--L-bg\":null", "a null in a map")]
    [InlineData("\"--L-bg\":\"#fffdf8\"", "\"--L-bg\":\"#fffdf8\",\"--L-bg\":\"#000000\"", "a key named twice in a map")]
    [InlineData("\"data-mode\":\"auto\"", "\"onclick\":\"auto\"", "an attribute that is not data-")]
    [InlineData("\"--L-bg\":\"#fffdf8\"", "\"--L-bg\":\"red}</style><script>\"", "a token that leaves its style block")]
    [InlineData("\"--L-bg\":\"#fffdf8\"", "\"--L-bg;color\":\"red\"", "a token name that is not one")]
    [InlineData("\"defaultVariant\":1", "\"defaultVariant\":99", "a default variant the card has not")]
    [InlineData("\"id\":\"aBcDeFgHiJk\"", "\"id\":\"x\\\"onload=\"", "a video id its host could not have")]
    [InlineData("\"offersServings\":true", "\"offersServings\":1", "a number for a boolean")]
    public void Reading_refuses_what_the_contract_does_not_allow(string find, string replace, string why)
    {
        var json = PageDataJson.Write(Example("post"));
        Assert.Contains(find, json, StringComparison.Ordinal);

        var broken = ReplaceFirst(json, find, replace);

        Assert.True(Throws(() => PageDataJson.Read(broken)), $"{why} was read.");
    }

    [Fact]
    public void Writing_refuses_a_document_that_breaks_the_contract()
    {
        var post = Example("post");
        var theme = post.SiteData.Theme;
        var styleEscape = post with
        {
            SiteData = post.SiteData with
            {
                Theme = theme with { Tokens = theme.Tokens with { Dark = new Dictionary<string, string> { ["--D-bg"] = "</style>" } } },
            },
        };
        Assert.Throws<InvalidOperationException>(() => PageDataJson.Write(styleEscape));

        var noTitle = post with { Page = ((PostPage)post.Page) with { Title = null! } };
        Assert.ThrowsAny<JsonException>(() => PageDataJson.Write(noTitle));

        var nullInList = post with { Page = ((PostPage)post.Page) with { Tags = [null!] } };
        Assert.ThrowsAny<JsonException>(() => PageDataJson.Write(nullInList));
    }

    // ARCH-005: the same snapshot writes the same bytes, whatever order the build filled its maps in.
    [Fact]
    public void Maps_are_written_in_ordinal_order_whatever_order_they_were_filled_in()
    {
        var post = Example("post");
        var theme = post.SiteData.Theme;
        static Dictionary<string, string> Reversed(IReadOnlyDictionary<string, string> map) =>
            map.Reverse().ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var reversed = post with
        {
            SiteData = post.SiteData with
            {
                Theme = theme with
                {
                    Attributes = Reversed(theme.Attributes),
                    Tokens = new ThemeTokens(Reversed(theme.Tokens.Light), Reversed(theme.Tokens.Dark), Reversed(theme.Tokens.Shared)),
                },
            },
        };

        var json = PageDataJson.Write(post);
        Assert.Equal(json, PageDataJson.Write(reversed));
        Assert.True(
            json.IndexOf("\"--L-accent\"", StringComparison.Ordinal) < json.IndexOf("\"--L-bg\"", StringComparison.Ordinal),
            "The light tokens are not in ordinal order.");
    }

    // Nothing private by value either: no example holds anything shaped like an internal id.
    [Theory]
    [MemberData(nameof(Examples))]
    public void No_example_holds_an_id_shaped_value(string name)
    {
        var json = PageDataJson.Write(Example(name));

        Assert.DoesNotMatch(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", json);
        Assert.DoesNotMatch(@"\b[0-9a-fA-F]{32}\b", json);
    }

    [Fact]
    public void Every_member_of_every_union_is_registered_and_every_union_is_told_apart_by_kind()
    {
        foreach (var union in ContractTypes().Where(t => t.IsAbstract))
        {
            var attribute = union.GetCustomAttribute<JsonPolymorphicAttribute>();
            Assert.True(attribute is not null, $"{union.Name} is abstract but no union.");
            Assert.Equal("kind", attribute.TypeDiscriminatorPropertyName);
            Assert.Equal(JsonUnknownDerivedTypeHandling.FailSerialization, attribute.UnknownDerivedTypeHandling);

            var registered = union.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => a.DerivedType).ToHashSet();
            var members = Domain.GetTypes().Where(t => t.BaseType == union).ToHashSet();
            Assert.True(members.SetEquals(registered), $"{union.Name}'s members and its registrations differ.");
            Assert.All(
                union.GetCustomAttributes<JsonDerivedTypeAttribute>(),
                a => Assert.Matches("^[a-z]+(-[a-z]+)*$", Assert.IsType<string>(a.TypeDiscriminator)));
        }
    }

    [Fact]
    public void The_examples_hold_every_contract_type()
    {
        var reached = new HashSet<Type>();
        foreach (var (_, document) in PageDataExamples.All)
        {
            Walk(document, reached);
        }

        var missing = ContractTypes().Where(t => !t.IsAbstract && !t.IsEnum && !reached.Contains(t)).Select(t => t.Name);
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_contract_type_is_reached_from_the_document()
    {
        var reached = Reachable(typeof(PageDataDocument));

        Assert.Empty(ContractTypes().Where(t => !t.IsAbstract || t.GetCustomAttribute<JsonPolymorphicAttribute>() is not null)
            .Where(t => !reached.Contains(t))
            .Select(t => t.Name));
    }

    // Presentation-ready and private-free (the restriction): no property is named for an id, an address, an account, or a
    // secret, and the contracts name no other module's type but the two recipe enums whose names are already wire contracts.
    [Fact]
    public void No_contract_carries_an_id_a_person_or_a_secret()
    {
        string[] banned = ["email", "account", "member", "password", "token", "secret", "stripe", "provider"];
        foreach (var type in Reachable(typeof(PageDataDocument)).Where(t => !t.IsEnum && !t.IsAbstract && t.Namespace == Namespace))
        {
            foreach (var property in PageDataJson.Options.GetTypeInfo(type).Properties)
            {
                var name = property.Name;
                var where = $"{type.Name}.{name}";
                if (where != "CardVideo.id")
                {
                    Assert.False(name == "id" || name.EndsWith("Id", StringComparison.Ordinal), $"{where} names an id.");
                }

                // A theme's tokens are its custom properties (customization spec 4), not a credential.
                if (where != "ThemeData.tokens")
                {
                    Assert.False(banned.Any(b => name.Contains(b, StringComparison.OrdinalIgnoreCase)), $"{where} names a person or a secret.");
                }
            }
        }

        Assert.Empty(Reachable(typeof(PageDataDocument))
            .Where(t => t.Namespace != Namespace && t != typeof(Nutrient) && t != typeof(UnscaledReason))
            .Select(t => t.FullName));
    }

    // Page data spells a value as the admin API does (ApiHttp's JsonStringEnumConverter, kebab-case), and a card's unit
    // systems are the recipe preview's, word for word.
    [Fact]
    public void Enums_are_spelled_as_the_admin_api_spells_them()
    {
        var api = new JsonSerializerOptions();
        api.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));

        foreach (var type in Reachable(typeof(PageDataDocument)).Where(t => t.IsEnum))
        {
            foreach (var value in Enum.GetValues(type))
            {
                Assert.Equal(JsonSerializer.Serialize(value, type, api), JsonSerializer.Serialize(value, type, PageDataJson.Options));
            }
        }

        Assert.Equal(
            Enum.GetValues<RecipePreviewUnits>().Select(v => JsonSerializer.Serialize(v, api)),
            WireNames<CardUnits>());
    }

    [Fact]
    public void The_sites_generated_typescript_is_current()
    {
        var folder = Path.Combine(Repository.FullName, PageDataTypeScript.Folder);

        foreach (var (name, text) in PageDataTypeScript.Files())
        {
            var path = Path.Combine(folder, name);
            Assert.True(File.Exists(path), $"{name} is missing: run {PageDataTypeScript.Command}.");
            // Compared as text with its lines ended alike, so a checkout's line endings never fail it (src/web/.gitattributes
            // keeps them LF regardless).
            Assert.True(
                string.Equals(text, File.ReadAllText(path).ReplaceLineEndings("\n"), StringComparison.Ordinal),
                $"{name} differs from what the contracts generate: run {PageDataTypeScript.Command}, and commit the result.");
        }

        Assert.Equal(
            PageDataTypeScript.Files().Select(f => f.Name).Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Generating_twice_writes_the_same_text()
    {
        Assert.Equal(PageDataTypeScript.Files(), PageDataTypeScript.Files());
    }

    [Fact]
    public void The_types_say_what_the_json_is()
    {
        var types = PageDataTypeScript.Files().Single(f => f.Name == "page-data.ts").Text;

        Assert.Contains("export type PageData = PostPage | PrintPage | HomePage | CategoryPage | TagPage | ArchivePage | SitePage | SearchPage | ErrorPage;", types, StringComparison.Ordinal);
        Assert.Contains("export interface PostPage {\n  readonly kind: 'post';\n  readonly head: Head;\n", types, StringComparison.Ordinal);
        Assert.Contains("  readonly excerpt: string | null;\n", types, StringComparison.Ordinal);
        Assert.Contains("  readonly attributes: Readonly<Record<string, string>>;\n", types, StringComparison.Ordinal);
        Assert.Contains("  readonly variants: readonly CardVariant[];\n", types, StringComparison.Ordinal);
        Assert.Contains("export type CardUnits = 'as-written' | 'us' | 'metric';\n", types, StringComparison.Ordinal);
        Assert.Contains($"export const PAGE_DATA_SCHEMA_VERSION = {PageDataSchema.Version};\n", types, StringComparison.Ordinal);
        Assert.DoesNotContain("enum ", types, StringComparison.Ordinal);
        Assert.DoesNotContain("?:", types, StringComparison.Ordinal);
    }

    // The generator refuses what it cannot say exactly, rather than guess.
    [Theory]
    [InlineData(typeof(WithAnInstant), "DateTimeOffset")]
    [InlineData(typeof(WithAMember), "name the union")]
    [InlineData(typeof(WithAnObject), "Object")]
    [InlineData(typeof(WithANumberMap), "map of strings")]
    public void The_generator_refuses_a_type_it_cannot_write(Type root, string because)
    {
        var failure = Assert.Throws<NotSupportedException>(() => TypeScriptContracts.Write(root, PageDataJson.Options, string.Empty));
        Assert.Contains(because, failure.Message, StringComparison.Ordinal);
    }

    private sealed record WithAnInstant(DateTimeOffset At);

    private sealed record WithAMember(HtmlSegment Segment);

    private sealed record WithAnObject(object Anything);

    private sealed record WithANumberMap(IReadOnlyDictionary<string, int> Counts);

    private static PageDataDocument Example(string name) => PageDataExamples.All.Single(e => e.Name == name).Document;

    private static IEnumerable<Type> ContractTypes() =>
        // The records and enums, not the static classes that write them and number them.
        Domain.GetTypes().Where(t => t.Namespace == Namespace && t.IsPublic && !(t.IsAbstract && t.IsSealed));

    private static HashSet<Type> Reachable(Type root)
    {
        var reached = new HashSet<Type>();
        var pending = new Stack<Type>([root]);
        while (pending.TryPop(out var type))
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsGenericType)
            {
                foreach (var argument in type.GetGenericArguments())
                {
                    pending.Push(argument);
                }

                continue;
            }

            if (type.IsPrimitive || type == typeof(string) || !reached.Add(type) || type.IsEnum)
            {
                continue;
            }

            var info = PageDataJson.Options.GetTypeInfo(type);
            foreach (var derived in info.PolymorphismOptions?.DerivedTypes ?? [])
            {
                pending.Push(derived.DerivedType);
            }

            if (!type.IsAbstract)
            {
                foreach (var property in info.Properties)
                {
                    pending.Push(property.PropertyType);
                }
            }
        }

        return reached;
    }

    private static void Walk(object? value, HashSet<Type> reached)
    {
        if (value is null or string || value.GetType().IsPrimitive || value.GetType().IsEnum)
        {
            return;
        }

        if (value is IDictionary)
        {
            return;
        }

        if (value is IEnumerable items)
        {
            foreach (var item in items)
            {
                Walk(item, reached);
            }

            return;
        }

        // Every instance is visited, since one record type can hold different kinds below it.
        reached.Add(value.GetType());

        foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0 && property.Name != "EqualityContract")
            {
                Walk(property.GetValue(value), reached);
            }
        }
    }

    private static string[] WireNames<T>()
        where T : struct, Enum =>
        [.. Enum.GetValues<T>().Select(v => JsonSerializer.Serialize(v, PageDataJson.Options))];

    private static string ReplaceFirst(string text, string find, string replace)
    {
        var at = text.IndexOf(find, StringComparison.Ordinal);
        return string.Concat(text.AsSpan(0, at), replace, text.AsSpan(at + find.Length));
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }
}
