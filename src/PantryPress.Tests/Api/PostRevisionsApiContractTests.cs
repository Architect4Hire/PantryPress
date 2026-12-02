using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Api;

// PP5.12: the history routes' contract (api-contract.md), with no database behind them: what the admin document declares
// for each route, the names of every field the admin client is written from, ids as plain GUID strings, the restore's
// retry answer, and the comparison's own allowance.
public sealed class PostRevisionsApiContractTests
{
    private const string History = "/api/v1/sites/{siteSlug}/posts/{postId}/revisions";
    private const string Compare = History + "/compare";
    private const string Restore = History + "/{revisionId}/restore";

    public static TheoryData<string, string, string[]> Answers => new()
    {
        { History, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Compare, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Restore, "post", ["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_admin_document_declares_every_answer_of_each_route(string path, string method, string[] statuses)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

        Assert.Equal(statuses, Statuses(operation));
        Assert.Contains("site-not-found", Description(operation, "404"), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));

        // SITE-010: an unknown post, another site's, and - for an author - someone else's are one answer.
        var missing = Description(operation, "404");
        Assert.Contains("post-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("someone else's", missing, StringComparison.Ordinal);
        Assert.Contains("one answer", missing, StringComparison.Ordinal);
        Assert.Contains("format", Parameter(operation, "postId").GetProperty("schema").GetRawText(), StringComparison.Ordinal);

        // Only the restore writes, and only it carries the key that makes a retry safe.
        var keyed = operation.GetProperty("parameters").EnumerateArray()
            .Any(p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.Equal(method == "post", keyed);
    }

    [Fact]
    public async Task A_version_that_is_not_this_posts_is_named_on_compare_and_restore()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        Assert.Contains("post-revision-not-found", Description(paths.GetProperty(Compare).GetProperty("get"), "404"), StringComparison.Ordinal);
        Assert.Contains("post-revision-not-found", Description(paths.GetProperty(Restore).GetProperty("post"), "404"), StringComparison.Ordinal);
        Assert.Contains(
            "format",
            Parameter(paths.GetProperty(Restore).GetProperty("post"), "revisionId").GetProperty("schema").GetRawText(),
            StringComparison.Ordinal);
    }

    // A comparison's sides are optional, and a missing one is the post as it stands.
    [Fact]
    public async Task A_comparison_says_a_missing_side_is_the_post_as_it_stands()
    {
        using var document = await AdminDocumentAsync();
        var compare = document.RootElement.GetProperty("paths").GetProperty(Compare).GetProperty("get");

        foreach (var side in new[] { "from", "to" })
        {
            var parameter = Parameter(compare, side);
            Assert.False(parameter.TryGetProperty("required", out var required) && required.GetBoolean());
            Assert.Contains("as it stands now", parameter.GetProperty("description").GetString(), StringComparison.Ordinal);
            Assert.Contains("uuid", parameter.GetProperty("schema").GetRawText(), StringComparison.Ordinal);
        }

        Assert.Contains("small allowance of its own", compare.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // A restore is not safe to repeat by itself, so it says what a retry gets with its key and without it (PP5.4).
    [Fact]
    public async Task A_restore_says_what_a_retry_gets_and_what_it_never_moves()
    {
        using var document = await AdminDocumentAsync();
        var restore = document.RootElement.GetProperty("paths").GetProperty(Restore).GetProperty("post");
        var described = restore.GetProperty("description").GetString() ?? string.Empty;

        Assert.Contains("same Idempotency-Key gets it again", described, StringComparison.Ordinal);
        Assert.Contains("answered post-changed, with the version already back", described, StringComparison.Ordinal);
        Assert.Contains("the web address, the byline, the categories and tags", described, StringComparison.Ordinal);
        Assert.Contains("kept names the version", described, StringComparison.Ordinal);
        Assert.Contains("post-changed", Description(restore, "409"), StringComparison.Ordinal);
        Assert.Contains("post-deleted", Description(restore, "409"), StringComparison.Ordinal);
        Assert.Contains("recipe card", Description(restore, "400"), StringComparison.Ordinal);
        Assert.Contains("unless it shows a photo this blog can no longer use", described, StringComparison.Ordinal);
        foreach (var said in new[] { "a photo the post does not name now", "attrs.mediaId", "attrs.images[1].mediaId" })
        {
            Assert.Contains(said, Description(restore, "400"), StringComparison.Ordinal);
        }
    }

    // Every name the admin app is written from, and every id a plain GUID string rather than the typed id's object.
    [Fact]
    public async Task History_names_every_field_the_admin_app_reads_and_sends()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["items", "nextCursor"], Properties(schemas, "PostRevisionPage"));
        Assert.Equal(["id", "number", "kind", "at"], Properties(schemas, "PostRevisionSummary"));
        Assert.Equal(["id", "number", "at", "outcome"], Properties(schemas, "PostRevisionSaved"));
        Assert.Equal(["from", "to", "fields", "blocks"], Properties(schemas, "PostRevisionComparison"));
        Assert.Equal(["revision", "number", "at"], Properties(schemas, "PostRevisionSide"));
        Assert.Equal(["field", "from", "to", "changed"], Properties(schemas, "PostFieldComparison"));
        Assert.Equal(["kind", "block", "fromIndex", "toIndex"], Properties(schemas, "PostBlockChange"));
        Assert.Equal(["current", "changed", "revision", "number", "at", "kept"], Properties(schemas, "PostRevisionRestored"));
        Assert.Equal(["version"], Properties(schemas, "RestorePostRevisionBody"));

        foreach (var (schema, property) in new[]
        {
            ("PostRevisionSummary", "id"), ("PostRevisionSaved", "id"), ("PostRevisionSide", "revision"),
            ("PostRevisionRestored", "revision"), ("PostRevisionRestored", "kept"),
        })
        {
            var written = schemas.GetProperty(schema).GetProperty("properties").GetProperty(property).GetRawText();
            Assert.Contains("uuid", written, StringComparison.Ordinal);
            Assert.DoesNotContain("PostRevisionId", written, StringComparison.Ordinal);
        }

        Assert.False(schemas.TryGetProperty("PostRevisionId", out _));
        Assert.Contains(
            "JsonElement",
            schemas.GetProperty("PostBlockChange").GetProperty("properties").GetProperty("block").GetRawText(),
            StringComparison.Ordinal);
        Assert.Equal(["draft", "published"], EnumValues(schemas, "PostRevisionKind"));
        Assert.Equal(["unchanged", "added", "removed"], EnumValues(schemas, "PostBlockChangeKind"));
        Assert.Equal(
            ["title", "slug", "excerpt", "seo-title", "meta-description", "canonical-url"],
            EnumValues(schemas, "PostField"));
    }

    [Fact]
    public async Task The_history_declares_the_page_it_gives_by_default()
    {
        using var document = await AdminDocumentAsync();
        var limit = Parameter(document.RootElement.GetProperty("paths").GetProperty(History).GetProperty("get"), "limit");

        Assert.Contains(
            $"Missing means {PostLimits.DefaultRevisionPageSize}",
            limit.GetProperty("description").GetString() ?? string.Empty,
            StringComparison.Ordinal);
        Assert.Contains(
            $"1 to {PostLimits.MaxRevisionPageSize}",
            limit.GetProperty("description").GetString() ?? string.Empty,
            StringComparison.Ordinal);
    }

    private static JsonElement Parameter(JsonElement operation, string name) =>
        operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private static List<string?> EnumValues(JsonElement schemas, string name) =>
        [.. schemas.GetProperty(name).GetProperty("enum").EnumerateArray()
            .Where(v => v.ValueKind != JsonValueKind.Null)
            .Select(v => v.GetString())];

    private static async Task<JsonDocument> AdminDocumentAsync()
    {
        await using var api = ApiServiceFactory.WithoutDatabase(
            "Development",
            new Dictionary<string, string?> { ["DevelopmentMail:Host"] = "localhost", ["DevelopmentMail:Port"] = "1025" });
        using var response = await api.CreateClient().GetAsync("/openapi/v1.json");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static List<string> Properties(JsonElement schemas, string name) =>
        [.. schemas.GetProperty(name).GetProperty("properties").EnumerateObject().Select(p => p.Name)];

    private static string Description(JsonElement operation, string status) =>
        operation.GetProperty("responses").GetProperty(status).GetProperty("description").GetString() ?? string.Empty;

    private static string[] Statuses(JsonElement operation) =>
        [.. operation.GetProperty("responses").EnumerateObject().Select(r => r.Name).Order(StringComparer.Ordinal)];
}
