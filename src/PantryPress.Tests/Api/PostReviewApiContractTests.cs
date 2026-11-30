using System.Text.Json;

namespace PantryPress.Tests.Api;

// PP5.17: the review routes' and the review policy's contract (api-contract.md), with no database behind them: every answer
// the admin document declares, the key that makes a retry safe and what a retry without one gets, the new codes, and the
// names of every field.
public sealed class PostReviewApiContractTests
{
    private const string Post = "/api/v1/sites/{siteSlug}/posts/{postId}";

    private const string Policy = "/api/v1/sites/{siteSlug}/review-policy";

    public static TheoryData<string> Routes => [Post + "/submit", Post + "/approve", Post + "/return"];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task The_admin_document_declares_every_answer_of_each_route(string path)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty("post");

        Assert.Equal(["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"], Statuses(operation));

        var missing = Description(operation, "404");
        Assert.Contains("site-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("post-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("one answer", missing, StringComparison.Ordinal);

        var conflict = Description(operation, "409");
        Assert.Contains("post-changed", conflict, StringComparison.Ordinal);
        Assert.Contains("post-deleted", conflict, StringComparison.Ordinal);

        var key = operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.False(key.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.True(operation.GetProperty("responses").GetProperty("429").GetProperty("headers").TryGetProperty("Retry-After", out _));
        Assert.Contains("publish allowance", operation.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // Each route's own refusals, and what a retry without its key gets.
    [Fact]
    public async Task Each_route_names_its_own_refusals_and_its_keyless_retry()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var submit = paths.GetProperty(Post + "/submit").GetProperty("post");
        var approve = paths.GetProperty(Post + "/approve").GetProperty("post");
        var giveBack = paths.GetProperty(Post + "/return").GetProperty("post");

        Assert.Contains("post-scheduled", Description(submit, "409"), StringComparison.Ordinal);
        Assert.Contains("post-not-ready", Description(submit, "409"), StringComparison.Ordinal);
        Assert.Contains("email-not-verified", Description(submit, "403"), StringComparison.Ordinal);
        Assert.Contains("changed false", submit.GetProperty("description").GetString(), StringComparison.Ordinal);

        Assert.Contains("post-not-submitted", Description(approve, "409"), StringComparison.Ordinal);
        Assert.Contains("post-not-ready", Description(approve, "409"), StringComparison.Ordinal);
        Assert.Contains("site-role-required", Description(approve, "403"), StringComparison.Ordinal);
        Assert.Contains("email-not-verified", Description(approve, "403"), StringComparison.Ordinal);
        Assert.Contains("one without a key is answered post-not-submitted", approve.GetProperty("description").GetString(), StringComparison.Ordinal);

        Assert.Contains("post-not-submitted", Description(giveBack, "409"), StringComparison.Ordinal);
        Assert.Contains("site-role-required", Description(giveBack, "403"), StringComparison.Ordinal);
        Assert.DoesNotContain("email-not-verified", Description(giveBack, "403"), StringComparison.Ordinal);
        Assert.Contains("1,000 characters", Description(giveBack, "400"), StringComparison.Ordinal);
    }

    // Publish and schedule now say what an Author on a blog that asks for review is answered.
    [Theory]
    [InlineData("/publish")]
    [InlineData("/schedule")]
    public async Task Publish_and_schedule_declare_the_review_refusal(string route)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(Post + route).GetProperty("post");

        Assert.Contains("review-required", Description(operation, "403"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_review_policy_route_declares_every_answer()
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(Policy).GetProperty("put");

        Assert.Equal(["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"], Statuses(operation));
        Assert.Contains("site-changed", Description(operation, "409"), StringComparison.Ordinal);
        Assert.Contains("site-role-required", Description(operation, "403"), StringComparison.Ordinal);
        Assert.Contains("site-not-found", Description(operation, "404"), StringComparison.Ordinal);
        Assert.Contains("changed false", operation.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains(
            operation.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "Idempotency-Key");
    }

    [Fact]
    public async Task The_records_name_every_field()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["version", "note"], Properties(schemas, "ReturnPostBody"));
        Assert.Equal(["current", "changed"], Properties(schemas, "PostReviewed"));
        Assert.Equal(["reviewRequired"], Properties(schemas, "SetReviewPolicyRequest"));
        Assert.Equal(["reviewRequired", "changed"], Properties(schemas, "SiteReviewPolicy"));
        Assert.Contains("reviewRequired", Properties(schemas, "SiteDetail"));

        var detail = Properties(schemas, "PostDetail");
        Assert.Equal(["review", "reviewNote", "reviewChangedAt"], detail.Where(p => p.StartsWith("review", StringComparison.Ordinal)));
        Assert.Equal(["review", "reviewChangedAt"], Properties(schemas, "PostSummary").Where(p => p.StartsWith("review", StringComparison.Ordinal)));
        Assert.Equal(
            ["none", "submitted", "returned"],
            schemas.GetProperty("PostReviewState").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
    }

    [Theory]
    [InlineData("/submit", "PostReviewed", "PostPublishingBody")]
    [InlineData("/approve", "PostPublished", "PostPublishingBody")]
    [InlineData("/return", "PostReviewed", "ReturnPostBody")]
    public async Task Each_route_reads_and_answers_its_own_records(string route, string answer, string body)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(Post + route).GetProperty("post");

        Assert.Equal(
            "#/components/schemas/" + answer,
            operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal(
            "#/components/schemas/" + body,
            operation.GetProperty("requestBody").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());
    }

    // The list's review filter is declared with its three values.
    [Fact]
    public async Task The_post_list_takes_a_review_filter()
    {
        using var document = await AdminDocumentAsync();
        var list = document.RootElement.GetProperty("paths").GetProperty("/api/v1/sites/{siteSlug}/posts").GetProperty("get");

        var review = list.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "review");
        Assert.Equal("query", review.GetProperty("in").GetString());
        Assert.Contains("review is not none, submitted, or returned", Description(list, "400"), StringComparison.Ordinal);
    }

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
