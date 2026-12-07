using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Api;

// PP6.2: the upload route's contract (api-contract.md), with no database behind it: what the admin document declares - one
// application/octet-stream body, whatever content type is sent, its own 400, 413, and 415, no Idempotency-Key, and a
// Location since the photo has a read route (PP6.6) - and the wire names of what an upload answers, which became a contract
// when this prompt first returned them. PP6.6: the library's routes - list, read, change, delete - and their names. PP6.8:
// the upload's storage-full, and the storage read's route and names. PP6.9a: a photo's preview, a JPEG the browser keeps and
// asks about again, and every 503's Retry-After.
public sealed class MediaApiContractTests
{
    private const string Route = "/api/v1/sites/{siteSlug}/media";

    private const string One = Route + "/{mediaId}";

    private const string Storage = Route + "/storage";

    private const string Preview = One + "/preview";

    [Fact]
    public async Task The_admin_document_declares_every_answer_of_the_upload_route()
    {
        using var document = await AdminDocumentAsync();
        var operation = Operation(document, Route, "post");

        // A write that is not [Idempotent]: the gateway's antiforgery and same-origin answers, and the Author policy's 404
        // with no 403, since every member is at least an Author. Its 415 is about the bytes, never about JSON.
        Assert.Equal(["201", "400", "401", "403", "404", "409", "413", "415", "429", "500", "502", "503", "504"], Statuses(operation));
        Assert.Contains(MediaErrors.StorageFull.Code, Description(operation, "409"), StringComparison.Ordinal);
        Assert.True(Response(operation, "503").GetProperty("headers").TryGetProperty("Retry-After", out _));
        Assert.Contains("GET .../media/storage", Description(operation, "409"), StringComparison.Ordinal);
        Assert.Contains("this server's, whoever sends them", Description(operation, "429"), StringComparison.Ordinal);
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

        Assert.True(Response(operation, "201").GetProperty("headers").TryGetProperty("Location", out _));
    }

    [Fact]
    public async Task The_admin_document_declares_the_librarys_routes()
    {
        using var document = await AdminDocumentAsync();
        Assert.Equal(["get", "post"], document.RootElement.GetProperty("paths").GetProperty(Route).EnumerateObject().Select(o => o.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["delete", "get", "put"], document.RootElement.GetProperty("paths").GetProperty(One).EnumerateObject().Select(o => o.Name).Order(StringComparer.Ordinal));

        // Reads: every member, so the Author policy's 404 and no 403; the list's own 400 names every filter.
        var list = Operation(document, Route, "get");
        Assert.Equal(["200", "400", "401", "404", "413", "429", "500", "502", "504"], Statuses(list));
        Assert.Equal(["cursor", "limit", "mine", "siteSlug", "status"], Parameters(list));
        Assert.Contains("cursor is not one this list wrote", Description(list, "400"), StringComparison.Ordinal);
        var read = Operation(document, One, "get");
        Assert.Equal(["200", "401", "404", "413", "429", "500", "502", "504"], Statuses(read));
        Assert.Contains(MediaErrors.PhotoNotFound.Code, Description(read, "404"), StringComparison.Ordinal);
        Assert.Contains("site-not-found", Description(read, "404"), StringComparison.Ordinal);

        // Writes: [Idempotent], with the author's own 403, the photo's 404, and the conflicts.
        var update = Operation(document, One, "put");
        Assert.Equal(["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"], Statuses(update));
        Assert.Contains("Idempotency-Key", Parameters(update));
        Assert.Contains(MediaErrors.PhotoNotYours.Code, Description(update, "403"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.PhotoChanged.Code, Description(update, "409"), StringComparison.Ordinal);
        Assert.Contains("focalX", Description(update, "400"), StringComparison.Ordinal);

        // The limits are written out by hand, since an attribute cannot build them; this keeps them true.
        Assert.Contains(
            $"altText or caption is longer than {MediaLimits.MaxAltTextLength} characters, or credit longer than {MediaLimits.MaxCreditLength}",
            Description(update, "400"),
            StringComparison.Ordinal);
        Assert.Equal(MediaLimits.MaxAltTextLength, MediaLimits.MaxCaptionLength);
        Assert.Contains($"from 0 to {MediaLimits.FocalScale}", Description(update, "400"), StringComparison.Ordinal);
        Assert.Contains("never a number or a list", Description(list, "400"), StringComparison.Ordinal);
        var delete = Operation(document, One, "delete");
        Assert.Equal(["204", "400", "401", "403", "404", "409", "413", "422", "429", "500", "502", "504"], Statuses(delete));
        Assert.Contains("Idempotency-Key", Parameters(delete));
        Assert.Contains(MediaErrors.PhotoInUseCode, Description(delete, "409"), StringComparison.Ordinal);

        // A refused delete declares where the photo is used beside its code.
        var inUse = Response(delete, "409").GetProperty("content").GetProperty("application/problem+json").GetProperty("schema");
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var problem = schemas.GetProperty(inUse.GetProperty("$ref").GetString()!.Split('/')[^1]);
        Assert.True(problem.GetProperty("properties").TryGetProperty(MediaErrors.UsesExtension, out _));
    }

    // PP6.8: a read every member may make, like the library's own, with no write's answers.
    [Fact]
    public async Task The_admin_document_declares_the_storage_route()
    {
        using var document = await AdminDocumentAsync();
        Assert.Equal(["get"], document.RootElement.GetProperty("paths").GetProperty(Storage).EnumerateObject().Select(o => o.Name));

        var storage = Operation(document, Storage, "get");
        Assert.Equal(["200", "401", "404", "413", "429", "500", "502", "504"], Statuses(storage));
        Assert.Equal(["siteSlug"], Parameters(storage));
        Assert.Contains("site-not-found", Description(storage, "404"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.StorageFull.Code, storage.GetProperty("description").GetString(), StringComparison.Ordinal);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.Equal(["limitBytes", "usedBytes"], Properties(schemas, nameof(MediaStorageUsage)));
    }

    // PP6.9a: a read every member may make, answering a JPEG, with the photo's own 404s and the store's 503.
    [Fact]
    public async Task The_admin_document_declares_the_preview_route()
    {
        using var document = await AdminDocumentAsync();
        Assert.Equal(["get"], document.RootElement.GetProperty("paths").GetProperty(Preview).EnumerateObject().Select(o => o.Name));

        var preview = Operation(document, Preview, "get");
        Assert.Equal(["200", "304", "401", "404", "413", "429", "500", "502", "503", "504"], Statuses(preview));
        Assert.Equal(["mediaId", "siteSlug"], Parameters(preview));
        var picture = Assert.Single(Response(preview, "200").GetProperty("content").EnumerateObject());
        Assert.Equal(MediaPreview.Jpeg, picture.Name);
        Assert.Equal("string", picture.Value.GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("binary", picture.Value.GetProperty("schema").GetProperty("format").GetString());

        // Kept by the browser alone and asked about again each time: never a lifetime of its own (PP6.9a review).
        foreach (var status in new[] { "200", "304" })
        {
            var headers = Response(preview, status).GetProperty("headers");
            Assert.True(headers.TryGetProperty("ETag", out _), status);
            Assert.Contains("private, no-cache", headers.GetProperty("Cache-Control").GetProperty("description").GetString(), StringComparison.Ordinal);
        }

        Assert.Contains("If-None-Match", preview.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("max-age", preview.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.True(Response(preview, "503").GetProperty("headers").TryGetProperty("Retry-After", out _));
        Assert.False(document.RootElement.GetProperty("components").GetProperty("schemas").TryGetProperty("Stream", out _));
        Assert.Contains(MediaErrors.PhotoNotFound.Code, Description(preview, "404"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.PhotoPreviewNotReady.Code, Description(preview, "404"), StringComparison.Ordinal);
        Assert.Contains("site-not-found", Description(preview, "404"), StringComparison.Ordinal);
        Assert.Contains(MediaErrors.PhotoPreviewUnavailable.Code, Description(preview, "503"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_library_answers_with_these_names_and_values()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        // An upload's names, and the rest of what a blogger may know of a photo: never its hash, nor where a file is kept.
        Assert.Equal(
            [
                "altText", "caption", "createdAt", "credit", "fileName", "focalX", "focalY", "height", "id", "problem",
                "sizeBytes", "status", "type", "updatedAt", "uploaderId", "version", "width",
            ],
            Properties(schemas, nameof(MediaPhoto)));
        Assert.Equal(["items", "nextCursor"], Properties(schemas, nameof(MediaPhotoPage)));
        Assert.Equal(["altText", "caption", "credit", "focalX", "focalY", "version"], Properties(schemas, nameof(UpdateMediaPhotoRequest)));
        // Nullable where it is used, so the generated enum carries null as one of its values.
        Assert.Equal(["unsafe", "not-checked", "unreadable", "too-large", "not-prepared", null], EnumValues(schemas, nameof(MediaPhotoProblem)));
        Assert.Equal(["id", "inTrash", "kind", "places", "title"], Properties(schemas, nameof(PhotoUse)));
        Assert.Equal(["post"], EnumValues(schemas, nameof(PhotoUseKind)));
        Assert.Equal(["featured-image", "pinnable-image", "body", "published"], EnumValues(schemas, nameof(PhotoUsePlace)));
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

    // PP6.8: limits live in configuration (billing.md), and a host whose allowance or cap on uploads at once could take nothing
    // refuses to start rather than refuse every upload.
    [Theory]
    [InlineData("Media:Quota:SiteBytes", "0")]
    [InlineData("Media:Quota:SiteBytes", "-1")]
    [InlineData("RateLimits:PhotoUploadsAtOncePerInstance", "0")]
    [InlineData("RateLimits:PhotoUploadsAtOncePerInstance", "-1")]
    [InlineData("RateLimits:PhotoUploadsAtOncePerSite", "0")]
    public void The_api_will_not_start_with_a_storage_or_upload_limit_that_takes_nothing(string key, string value)
    {
        using var api = ApiServiceFactory.WithoutDatabase("Production", new Dictionary<string, string?> { [key] = value });

        var refused = Assert.ThrowsAny<Exception>(() => api.Server);

        Assert.IsType<Microsoft.Extensions.Options.OptionsValidationException>(refused.GetBaseException(), exactMatch: false);
    }

    // The allowance ApiService ships with is in its configuration, and is the smallest plan's two gibibytes.
    [Fact]
    public void The_shipped_allowance_is_in_configuration()
    {
        using var api = ApiServiceFactory.WithoutDatabase("Production", new Dictionary<string, string?>());
        var options = api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PantryPress.Domain.Modules.Media.MediaQuotaOptions>>();

        Assert.Equal(2L * 1024 * 1024 * 1024, options.Value.SiteBytes);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(DomainSource.Project.Parent!.FullName, "PantryPress.ApiService", "appsettings.json")));
        Assert.Equal(options.Value.SiteBytes, settings.RootElement.GetProperty("Media").GetProperty("Quota").GetProperty("SiteBytes").GetInt64());
    }

    private static JsonElement Operation(JsonDocument document, string path, string method) =>
        document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

    private static string[] Parameters(JsonElement operation) =>
        [.. operation.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString()!).Order(StringComparer.Ordinal)];

    private static string[] Properties(JsonElement schemas, string name) =>
        [.. schemas.GetProperty(name).GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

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
