using System.Globalization;
using System.Text.Json;
using PantryPress.Domain.Modules.Accounts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Api;

// PP5.19a and PP5.19: what the admin document declares for an account's own name and for the people a post may be by, with
// no database behind them, and the names of every field the admin client is written from (api-contract.md).
public sealed class PostAuthorsApiContractTests
{
    private const string Authors = "/api/v1/sites/{siteSlug}/post-authors";
    private const string Profile = "/api/v1/account/profile";

    public static TheoryData<string, string, string[]> Answers => new()
    {
        { Authors, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Profile, "get", ["200", "401", "404", "413", "429", "500", "502", "504"] },
        { Profile, "put", ["200", "400", "401", "403", "404", "409", "413", "415", "429", "500", "502", "504"] },
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_admin_document_declares_every_answer_of_each_route(string path, string method, string[] statuses)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

        Assert.Equal(
            statuses,
            operation.GetProperty("responses").EnumerateObject().Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.Contains(
            path == Authors ? "site-not-found" : "account-not-found",
            Description(operation, "404"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_takes_a_page_and_nothing_that_could_widen_it()
    {
        using var document = await AdminDocumentAsync();
        var get = document.RootElement.GetProperty("paths").GetProperty(Authors).GetProperty("get");

        Assert.Equal(
            ["cursor", "limit", "siteSlug"],
            get.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString()).Order(StringComparer.Ordinal));
        Assert.Contains(
            $"1 to {PostLimits.MaxAuthorPageSize.ToString("N0", CultureInfo.InvariantCulture)}",
            Description(get, "400"),
            StringComparison.Ordinal);

        var limit = get.GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "limit");
        Assert.Contains(
            $"Missing means {PostLimits.DefaultAuthorPageSize}",
            limit.GetProperty("description").GetString(),
            StringComparison.Ordinal);

        // api-contract.md's ceiling, and the number the admin client sends as a literal of its own: PP5.20's byline
        // picker asks for 100 a page. The parameter carries no range of its own - the rule is the validator's, said in
        // the 400 above - so this is what stands between lowering the ceiling and refusing every one of those loads.
        Assert.Equal(100, PostLimits.MaxAuthorPageSize);

        var description = get.GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains("the owner's alone", description, StringComparison.Ordinal);
        Assert.Contains("Suspended members are not offered", description, StringComparison.Ordinal);
        Assert.Contains("not who may read it", description, StringComparison.Ordinal);
    }

    // An id and a name, and nothing else: no address, role, standing, or date, on the list or on a post.
    [Fact]
    public async Task Someone_a_post_may_be_by_is_an_id_and_a_name()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["id", "name"], Properties(schemas, "PostAuthor"));
        Assert.Equal(["items", "nextCursor"], Properties(schemas, "PostAuthorPage"));
        Assert.Contains("uuid", Property(schemas, "PostAuthor", "id"), StringComparison.Ordinal);
        Assert.Contains("\"null\"", Property(schemas, "PostAuthor", "name"), StringComparison.Ordinal);

        // The page's own shape, which a client reads a page by: an array of these, and a cursor that is null on the
        // last page - how it tells "nothing more" from an answer it cannot read.
        Assert.Contains("PostAuthor", Property(schemas, "PostAuthorPage", "items"), StringComparison.Ordinal);
        Assert.Contains("\"array\"", Property(schemas, "PostAuthorPage", "items"), StringComparison.Ordinal);
        Assert.Contains("\"null\"", Property(schemas, "PostAuthorPage", "nextCursor"), StringComparison.Ordinal);

        foreach (var schema in new[] { "PostDetail", "PostSummary" })
        {
            Assert.Contains("\"null\"", Property(schemas, schema, "authorName"), StringComparison.Ordinal);
        }

        // A name is the account's to set, so nothing that writes a post carries one.
        Assert.DoesNotContain("authorName", Properties(schemas, "PostContent"));
    }

    [Fact]
    public async Task A_profile_is_a_name_and_says_what_a_retry_gets()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var put = document.RootElement.GetProperty("paths").GetProperty(Profile).GetProperty("put");

        Assert.Equal(["displayName"], Properties(schemas, "AccountProfile"));
        Assert.Equal(["displayName"], Properties(schemas, "SetAccountProfileRequest"));
        Assert.Contains("\"null\"", Property(schemas, "AccountProfile", "displayName"), StringComparison.Ordinal);
        Assert.Contains("Safe to retry", put.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains(
            $"longer than {DisplayNameRules.MaxLength.ToString(CultureInfo.InvariantCulture)} characters",
            Description(put, "400"),
            StringComparison.Ordinal);
        Assert.Contains("changed-elsewhere", Description(put, "409"), StringComparison.Ordinal);
    }

    private static string Property(JsonElement schemas, string schema, string property) =>
        schemas.GetProperty(schema).GetProperty("properties").GetProperty(property).GetRawText();

    private static IEnumerable<string> Properties(JsonElement schemas, string schema) =>
        schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(p => p.Name);

    private static string Description(JsonElement operation, string status) =>
        operation.GetProperty("responses").GetProperty(status).GetProperty("description").GetString() ?? string.Empty;

    private static async Task<JsonDocument> AdminDocumentAsync()
    {
        await using var api = ApiServiceFactory.WithoutDatabase(
            "Development",
            new Dictionary<string, string?> { ["DevelopmentMail:Host"] = "localhost", ["DevelopmentMail:Port"] = "1025" });
        using var response = await api.CreateClient().GetAsync("/openapi/v1.json");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
