using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Api;

// PP5.16: the schedule and cancel routes' contract (api-contract.md), with no database behind them: every answer the admin
// document declares, the key that makes a retry safe and what a retry without one gets, the zone the time is read in, the
// daylight saving rule, the new code, and the names of every field.
public sealed class PostScheduleApiContractTests
{
    private const string Post = "/api/v1/sites/{siteSlug}/posts/{postId}";

    public static TheoryData<string> Routes => [Post + "/schedule", Post + "/unschedule"];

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
        Assert.Contains("post-already-live", conflict, StringComparison.Ordinal);
        Assert.Contains("post-changed", conflict, StringComparison.Ordinal);
        Assert.Contains("post-deleted", conflict, StringComparison.Ordinal);

        Assert.Contains(
            operation.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.Contains("changed false", operation.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // The schedule says which zone, the daylight saving rule, the refusals of a time, and ACCT-001; a cancel needs none.
    [Fact]
    public async Task The_schedule_says_whose_zone_and_how_daylight_saving_resolves()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var schedule = paths.GetProperty(Post + "/schedule").GetProperty("post");
        var description = schedule.GetProperty("description").GetString()!;

        Assert.Contains("site's own time zone, never the browser's", description, StringComparison.Ordinal);
        Assert.Contains("02:30 becomes 03:30", description, StringComparison.Ordinal);
        Assert.Contains("first occurrence", description, StringComparison.Ordinal);
        Assert.Contains("post-not-ready", Description(schedule, "409"), StringComparison.Ordinal);
        Assert.Contains("email-not-verified", Description(schedule, "403"), StringComparison.Ordinal);
        var invalid = Description(schedule, "400");
        Assert.Contains("yyyy-MM-dd", invalid, StringComparison.Ordinal);
        Assert.Contains("HH:mm", invalid, StringComparison.Ordinal);
        Assert.Contains("two years", invalid, StringComparison.Ordinal);

        Assert.DoesNotContain(
            "email-not-verified",
            Description(paths.GetProperty(Post + "/unschedule").GetProperty("post"), "403"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_answers_name_every_field()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["version", "date", "time"], Properties(schemas, "SchedulePostBody"));
        Assert.Equal(["current", "changed", "scheduledAt", "timeZone", "localDate", "localTime"], Properties(schemas, "PostScheduled"));
        Assert.Equal(["current", "changed"], Properties(schemas, "PostUnscheduled"));

        var scheduled = schemas.GetProperty("PostScheduled").GetProperty("properties");
        Assert.Equal("#/components/schemas/PostDetail", scheduled.GetProperty("current").GetProperty("$ref").GetString());
        Assert.Equal("date-time", scheduled.GetProperty("scheduledAt").GetProperty("format").GetString());
        Assert.Equal(
            "#/components/schemas/PostDetail",
            schemas.GetProperty("PostUnscheduled").GetProperty("properties").GetProperty("current").GetProperty("$ref").GetString());
    }

    [Theory]
    [InlineData("/schedule", "PostScheduled", "SchedulePostBody")]
    [InlineData("/unschedule", "PostUnscheduled", "PostPublishingBody")]
    public async Task Each_route_reads_and_answers_its_own_records_and_its_key_is_optional(string route, string answer, string body)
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
        var key = operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.False(key.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.True(operation.GetProperty("responses").GetProperty("429").GetProperty("headers").TryGetProperty("Retry-After", out _));
    }

    // A schedule's own publish is the Worker's alone: the API cannot resolve it, so its internal answer never reaches HTTP.
    [Fact]
    public async Task The_api_has_no_way_to_publish_a_schedule_itself()
    {
        await using var api = ApiServiceFactory.WithoutDatabase(
            "Development",
            new Dictionary<string, string?> { ["DevelopmentMail:Host"] = "localhost", ["DevelopmentMail:Port"] = "1025" });
        var registered = api.Services.GetRequiredService<IServiceProviderIsService>();

        Assert.False(registered.IsService(typeof(IPostScheduledPublishing)));
        Assert.True(registered.IsService(typeof(IPostScheduleFacade)));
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
