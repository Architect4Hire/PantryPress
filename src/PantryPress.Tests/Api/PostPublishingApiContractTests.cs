using System.Text.Json;

namespace PantryPress.Tests.Api;

// PP5.14: the publish and take-down routes' contract (api-contract.md), with no database behind them: every answer the
// admin document declares, the key that makes a retry safe and what a retry without one gets, the names of every field, and
// the new status, a wire value from this first wire that carries it.
public sealed class PostPublishingApiContractTests
{
    private const string Post = "/api/v1/sites/{siteSlug}/posts/{postId}";

    public static TheoryData<string> Routes => [Post + "/publish", Post + "/unpublish"];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task The_admin_document_declares_every_answer_of_each_route(string path)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty("post");

        Assert.Equal(["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"], Statuses(operation));
        Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));

        var missing = Description(operation, "404");
        Assert.Contains("site-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("post-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("someone else's", missing, StringComparison.Ordinal);
        Assert.Contains("one answer", missing, StringComparison.Ordinal);

        var conflict = Description(operation, "409");
        Assert.Contains("post-changed", conflict, StringComparison.Ordinal);
        Assert.Contains("post-deleted", conflict, StringComparison.Ordinal);
        Assert.Contains(path.EndsWith("/publish", StringComparison.Ordinal) ? "post-not-ready" : "post-not-published", conflict, StringComparison.Ordinal);

        // Both are writes a lost answer can be asked again for, and both say what a retry gets.
        Assert.Contains(
            operation.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.Contains("changed false", operation.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // ACCT-001: the publish names the unconfirmed address; taking a post down never needs one.
    [Fact]
    public async Task Only_a_publish_asks_for_a_confirmed_address()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        Assert.Contains("email-not-verified", Description(paths.GetProperty(Post + "/publish").GetProperty("post"), "403"), StringComparison.Ordinal);
        Assert.DoesNotContain("email-not-verified", Description(paths.GetProperty(Post + "/unpublish").GetProperty("post"), "403"), StringComparison.Ordinal);
        Assert.Contains(
            "Nothing is live yet",
            paths.GetProperty(Post + "/publish").GetProperty("post").GetProperty("description").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_answers_name_every_field_and_the_new_status()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["current", "changed", "revision", "number", "at"], Properties(schemas, "PostPublished"));
        Assert.Equal(["current", "changed"], Properties(schemas, "PostUnpublished"));
        Assert.Equal(["version"], Properties(schemas, "PostPublishingBody"));
        Assert.Contains("uuid", schemas.GetProperty("PostPublished").GetProperty("properties").GetProperty("revision").GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["draft", "scheduled", "published", "unpublished", "publishing"], EnumValues(schemas, "PostStatus"));
        Assert.Contains("recipe-archived", EnumValues(schemas, "PostReadinessCode"));

        var published = schemas.GetProperty("PostPublished").GetProperty("properties");
        Assert.Equal("#/components/schemas/PostDetail", published.GetProperty("current").GetProperty("$ref").GetString());
        Assert.Equal("date-time", published.GetProperty("at").GetProperty("format").GetString());
        Assert.Contains("integer", published.GetProperty("number").GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/publish", "PostPublished")]
    [InlineData("/unpublish", "PostUnpublished")]
    public async Task Each_route_answers_its_own_record_and_its_key_is_optional(string route, string schema)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(Post + route).GetProperty("post");

        Assert.Equal(
            "#/components/schemas/" + schema,
            operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());
        var key = operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.False(key.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.True(operation.GetProperty("responses").GetProperty("429").GetProperty("headers").TryGetProperty("Retry-After", out _));
    }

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
