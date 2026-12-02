using System.Text.Json;

namespace PantryPress.Tests.Api;

// PP5.13: the readiness route's contract (api-contract.md), with no database behind it: every answer the admin document
// declares, the names of every field a client is written from, and the kebab-case codes, which are wire contracts from
// this first wire that carries them.
public sealed class PostReadinessApiContractTests
{
    private const string Readiness = "/api/v1/sites/{siteSlug}/posts/{postId}/readiness";

    [Fact]
    public async Task The_admin_document_declares_every_answer()
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(Readiness).GetProperty("get");

        Assert.Equal(["200", "401", "404", "409", "413", "429", "500", "502", "504"], Statuses(operation));
        var described = operation.GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains("photo-unavailable", described, StringComparison.Ordinal);
        Assert.Contains("recipes, photos, and caller", described, StringComparison.Ordinal);

        // PP6.1b: the images' own places, and the warning a post with no featured image hears.
        foreach (var said in new[] { "featuredImage.mediaId", "pinnableImage.mediaId", "featured-image-missing", "featuredImage.alt", "pinnableImage.alt" })
        {
            Assert.Contains(said, described, StringComparison.Ordinal);
        }

        // SITE-010: an unknown post, another site's, and - for an author - someone else's are one answer.
        var missing = Description(operation, "404");
        Assert.Contains("site-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("post-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("someone else's", missing, StringComparison.Ordinal);
        Assert.Contains("one answer", missing, StringComparison.Ordinal);
        Assert.Contains("post-deleted", Description(operation, "409"), StringComparison.Ordinal);

        // A read: no key, nothing to retry.
        Assert.DoesNotContain(
            operation.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "Idempotency-Key");
    }

    [Fact]
    public async Task The_answer_names_every_field_and_code()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["postId", "version", "ready", "items"], Properties(schemas, "PostReadiness"));
        Assert.Equal(
            ["code", "severity", "message", "path", "recipeId", "recipeIssue"],
            Properties(schemas, "PostReadinessItem"));
        Assert.Equal(["blocking", "warning"], EnumValues(schemas, "PostReadinessSeverity"));
        Assert.Equal(
            [
                "email-not-verified", "slug-reserved", "placeholder-left", "meta-description-missing", "author-missing",
                "image-alt-missing", "recipe-group-empty", "recipe-search-gap", "recipe-archived",
                "photo-unavailable", "featured-image-missing",
            ],
            EnumValues(schemas, "PostReadinessCode"));
        Assert.Contains("yield-missing-for-nutrition", EnumValues(schemas, "RecipeJsonLdIssue"));

        // Every field is always written; the three that do not always apply are null then, and the rest never are.
        var item = schemas.GetProperty("PostReadinessItem");
        Assert.Equal(
            ["code", "severity", "message", "path", "recipeId", "recipeIssue"],
            item.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        foreach (var nullable in new[] { "path", "recipeId", "recipeIssue" })
        {
            Assert.Contains("\"null\"", item.GetProperty("properties").GetProperty(nullable).GetRawText(), StringComparison.Ordinal);
        }

        foreach (var (schema, property) in new[]
        {
            ("PostReadinessItem", "code"), ("PostReadinessItem", "severity"), ("PostReadinessItem", "message"),
            ("PostReadiness", "postId"), ("PostReadiness", "version"), ("PostReadiness", "ready"), ("PostReadiness", "items"),
        })
        {
            Assert.DoesNotContain(
                "\"null\"",
                schemas.GetProperty(schema).GetProperty("properties").GetProperty(property).GetRawText(),
                StringComparison.Ordinal);
        }

        Assert.Contains(
            "#/components/schemas/RecipeJsonLdIssue",
            item.GetProperty("properties").GetProperty("recipeIssue").GetRawText(),
            StringComparison.Ordinal);
        Assert.Equal(
            "#/components/schemas/PostReadinessCode",
            item.GetProperty("properties").GetProperty("code").GetProperty("$ref").GetString());
    }

    [Fact]
    public async Task The_route_answers_a_readiness_and_says_when_to_try_again()
    {
        using var document = await AdminDocumentAsync();
        var responses = document.RootElement.GetProperty("paths").GetProperty(Readiness).GetProperty("get").GetProperty("responses");

        Assert.Equal(
            "#/components/schemas/PostReadiness",
            responses.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema")
                .GetProperty("$ref").GetString());
        Assert.True(responses.GetProperty("429").GetProperty("headers").TryGetProperty("Retry-After", out _));
    }

    // A path names a place in the post as the post's own fields are named, so the editor can take a blogger there.
    [Fact]
    public async Task Every_field_a_path_names_is_a_field_of_the_post()
    {
        using var document = await AdminDocumentAsync();
        var content = Properties(document.RootElement.GetProperty("components").GetProperty("schemas"), "PostContent");

        Assert.All(
            new[] { "title", "slug", "excerpt", "body", "authorId", "seoTitle", "metaDescription", "featuredImage", "pinnableImage" },
            field => Assert.Contains(field, content));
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
