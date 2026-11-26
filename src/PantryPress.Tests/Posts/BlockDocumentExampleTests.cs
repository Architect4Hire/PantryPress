using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.2: the admin app's types (block-document.ts) mirror the .NET contracts, and nothing generates one from the other. So
// this reads the app's files as text and fails when they drift: the node and mark lists, the limits, and the example
// document that TypeScript holds to its types and the editor (PP5.7) must give back unchanged.
public sealed partial class BlockDocumentExampleTests
{
    private static readonly string PostsDirectory = Path.GetFullPath(Path.Combine(
        DomainSource.Project.FullName, "..", "web", "projects", "pantrypress-admin", "src", "app", "core", "posts"));

    private static readonly string TypesFile = Path.Combine(PostsDirectory, "block-document.ts");

    private static readonly string ExamplesFile = Path.Combine(PostsDirectory, "block-document.examples.ts");

    // The same JSON, not the same bytes: the app writes its text as UTF-8, the server escapes what is outside ASCII. So the
    // comparison is against the example re-encoded by the same default encoder, and against its meaning.
    [Fact]
    public void The_example_is_read_without_a_failure_and_written_back_as_the_same_json()
    {
        var json = Example();
        var failures = new List<(string, string)>();

        var document = BlockDocumentReader.Read(BlockDocumentReaderTests.Input(json), string.Empty, (path, message) => failures.Add((path, message)));

        Assert.Empty(failures);
        Assert.NotNull(document);
        var written = BlockDocumentJson.Write(document);
        Assert.Equal(JsonNode.Parse(json)!.ToJsonString(), written);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)));
        Assert.Contains("crème", json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_apps_callout_kinds_and_video_hosts_are_the_servers()
    {
        var source = File.ReadAllText(TypesFile);

        Assert.Equal(WireNames<CalloutKind>(), AppList(source, "CALLOUT_KINDS"));
        Assert.Equal(WireNames<VideoProvider>(), AppList(source, "VIDEO_PROVIDERS"));
    }

    // An enum's wire names, as the writer spells them: each value round-trips through a document.
    private static string[] WireNames<T>()
        where T : struct, Enum =>
        [.. Enum.GetValues<T>().Select(value => value switch
        {
            CalloutKind kind => JsonNode.Parse(BlockDocumentJson.Write(new BlockDocument([new CalloutBlock(kind, [new ParagraphBlock([])])])))!["doc"]!["content"]![0]!["attrs"]!["kind"]!.GetValue<string>(),
            VideoProvider provider => JsonNode.Parse(BlockDocumentJson.Write(new BlockDocument([new VideoBlock(provider, provider == VideoProvider.Youtube ? "dQw4w9WgXcQ" : "42")])))!["doc"]!["content"]![0]!["attrs"]!["provider"]!.GetValue<string>(),
            _ => throw new InvalidOperationException(typeof(T).Name),
        })];

    [Fact]
    public void The_example_holds_every_node_and_every_mark()
    {
        var nodes = new SortedSet<string>(StringComparer.Ordinal);
        var marks = new SortedSet<string>(StringComparer.Ordinal);
        Walk(JsonNode.Parse(Example())!["doc"]!, nodes, marks);

        Assert.Equal(BlockDocumentSchema.NodeTypes.Order(StringComparer.Ordinal), nodes);
        Assert.Equal(BlockDocumentSchema.MarkTypes.Order(StringComparer.Ordinal), marks);
    }

    [Fact]
    public void The_apps_node_and_mark_lists_are_the_servers_in_the_same_order()
    {
        var source = File.ReadAllText(TypesFile);

        Assert.Equal(BlockDocumentSchema.NodeTypes, AppList(source, "BLOCK_TYPES"));
        Assert.Equal(BlockDocumentSchema.MarkTypes, AppList(source, "MARK_TYPES"));
    }

    [Fact]
    public void The_apps_version_and_limits_are_the_servers()
    {
        var source = File.ReadAllText(TypesFile);
        var version = Regex.Match(source, @"export const BLOCK_DOCUMENT_VERSION = (?<n>\d+);", RegexOptions.CultureInvariant);
        Assert.True(version.Success, "BLOCK_DOCUMENT_VERSION is not a plain number.");
        Assert.Equal(BlockDocument.CurrentVersion, int.Parse(version.Groups["n"].Value, CultureInfo.InvariantCulture));

        var limits = Regex.Match(source, @"export const BLOCK_DOCUMENT_LIMITS = \{(?<body>[^}]*)\} as const;", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(limits.Success, "BLOCK_DOCUMENT_LIMITS is not a plain object literal.");
        var app = LimitEntry().Matches(limits.Groups["body"].Value)
            .ToDictionary(m => m.Groups["name"].Value, m => int.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);

        var server = typeof(BlockDocumentLimits).GetFields()
            .Where(f => f.IsLiteral && f.Name != nameof(BlockDocumentLimits.MaxReportedFailures))
            .ToDictionary(f => char.ToLowerInvariant(f.Name[0]) + f.Name[1..], f => (int)f.GetRawConstantValue()!, StringComparer.Ordinal);
        Assert.Equal(server.OrderBy(p => p.Key, StringComparer.Ordinal), app.OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    /// <summary>The JSON between the example's markers. The file must hold it as strict JSON (its own comment says so).</summary>
    internal static string Example()
    {
        var source = File.ReadAllText(ExamplesFile);
        var match = Regex.Match(source, @"// json-begin\r?\n(?<json>.*)\r?\n// json-end", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(match.Success, $"No JSON between the markers in {ExamplesFile}.");
        return match.Groups["json"].Value;
    }

    private static void Walk(JsonNode node, ISet<string> nodes, ISet<string> marks)
    {
        nodes.Add(node["type"]!.GetValue<string>());
        foreach (var mark in node["marks"]?.AsArray() ?? [])
        {
            marks.Add(mark!["type"]!.GetValue<string>());
        }

        foreach (var child in node["content"]?.AsArray() ?? [])
        {
            Walk(child!, nodes, marks);
        }
    }

    // The app's list, read as text: one array literal of single-quoted names and nothing computed.
    private static string[] AppList(string source, string name)
    {
        var literal = Regex.Match(source, $@"export const {name} = \[(?<items>[^\]]*)\] as const;", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(literal.Success, $"{name} is not a plain array literal in {TypesFile}.");

        var items = literal.Groups["items"].Value;
        Assert.Equal(string.Empty, QuotedName().Replace(items, string.Empty).Replace(",", string.Empty, StringComparison.Ordinal).Trim());
        return [.. QuotedName().Matches(items).Select(m => m.Groups["name"].Value)];
    }

    [GeneratedRegex(@"'(?<name>[^']*)'", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedName();

    [GeneratedRegex(@"(?<name>[a-zA-Z]+): (?<value>\d+),", RegexOptions.CultureInvariant)]
    private static partial Regex LimitEntry();
}
