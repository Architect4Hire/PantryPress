using System.Text.Json;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Api;

// PP6.2: the upload route's contract (api-contract.md), with no database behind it: what the admin document declares - one
// application/octet-stream body, whatever content type is sent, its own 400, 413, and 415, no Idempotency-Key, and no Location until the photo has a read
// route (PP6.6) - and the wire names of what an upload answers, which became a contract when this prompt first returned them.
public sealed class MediaApiContractTests
{
    private const string Route = "/api/v1/sites/{siteSlug}/media";

    [Fact]
    public async Task The_admin_document_declares_every_answer_of_the_upload_route()
    {
        using var document = await AdminDocumentAsync();
        var post = Assert.Single(document.RootElement.GetProperty("paths").GetProperty(Route).EnumerateObject());
        Assert.Equal("post", post.Name);
        var operation = post.Value;

        // A write that is not [Idempotent]: the gateway's antiforgery and same-origin answers, and the Author policy's 404
        // with no 403, since every member is at least an Author. Its 415 is about the bytes, never about JSON.
        Assert.Equal(["201", "400", "401", "403", "404", "413", "415", "429", "500", "502", "503", "504"], Statuses(operation));
        Assert.Contains(MediaErrors.PhotoStorageUnavailable.Code, Description(operation, "503"), StringComparison.Ordinal);
        Assert.Contains("site-not-found", Description(operation, "404"), StringComparison.Ordinal);
        Assert.DoesNotContain("site-role-required", Description(operation, "403"), StringComparison.Ordinal);
        Assert.Contains("validation-failed: fileName", Description(operation, "400"), StringComparison.Ordinal);
        Assert.Contains("antiforgery-failed", Description(operation, "400"), StringComparison.Ordinal);
        Assert.Contains("request-too-large", Description(operation, "413"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.PhotoTooLarge.Code, Description(operation, "413"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.PhotoTypeUnsupported.Code, Description(operation, "415"), StringComparison.Ordinal);
        Assert.DoesNotContain("JSON", Description(operation, "415"), StringComparison.Ordinal);
        Assert.Contains("Not safe to repeat", operation.GetProperty("description").GetString(), StringComparison.Ordinal);

        // The limit is written out by hand, since an attribute cannot build it; this keeps it true.
        var body = operation.GetProperty("requestBody");
        Assert.True(body.GetProperty("required").GetBoolean());
        Assert.Contains(MediaLimits.MaxUploadBytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), body.GetProperty("description").GetString(), StringComparison.Ordinal);
        var content = Assert.Single(body.GetProperty("content").EnumerateObject());
        Assert.Equal("application/octet-stream", content.Name);
        Assert.Equal("string", content.Value.GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("binary", content.Value.GetProperty("schema").GetProperty("format").GetString());

        // The name in the query, nothing else; no key, since an upload is not repeatable.
        var parameters = operation.GetProperty("parameters").EnumerateArray().Select(p => (p.GetProperty("name").GetString(), p.GetProperty("in").GetString())).ToList();
        Assert.Equal([("fileName", "query"), ("siteSlug", "path")], parameters.Order());

        // Required in the document, though bound as nullable so the facade's validator answers one left out in plain words.
        var fileName = operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "fileName");
        Assert.True(fileName.GetProperty("required").GetBoolean());
        Assert.Contains("percent-encoded", body.GetProperty("description").GetString(), StringComparison.Ordinal);

        Assert.False(Response(operation, "201").TryGetProperty("headers", out var headers) && headers.TryGetProperty("Location", out _));
    }

    [Fact]
    public async Task An_upload_answers_with_these_names_and_values()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(
            ["createdAt", "fileName", "id", "sizeBytes", "status", "type"],
            schemas.GetProperty(nameof(MediaUploaded)).GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["jpeg", "png", "webp", "heic"], EnumValues(schemas, nameof(MediaType)));
        Assert.Equal(["staged", "accepted", "ready", "rejected"], EnumValues(schemas, nameof(MediaStatus)));
    }

    private static List<string?> EnumValues(JsonElement schemas, string name) =>
        [.. schemas.GetProperty(name).GetProperty("enum").EnumerateArray().Select(v => v.GetString())];

    private static JsonElement Response(JsonElement operation, string status) =>
        operation.GetProperty("responses").GetProperty(status);

    private static string Description(JsonElement operation, string status) =>
        Response(operation, status).GetProperty("description").GetString()!;

    private static string[] Statuses(JsonElement operation) =>
        [.. operation.GetProperty("responses").EnumerateObject().Select(r => r.Name).Order(StringComparer.Ordinal)];

    private static async Task<JsonDocument> AdminDocumentAsync()
    {
        await using var api = ApiServiceFactory.WithoutDatabase(
            "Development",
            new Dictionary<string, string?> { ["DevelopmentMail:Host"] = "localhost", ["DevelopmentMail:Port"] = "1025" });
        using var response = await api.CreateClient().GetAsync("/openapi/v1.json");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
