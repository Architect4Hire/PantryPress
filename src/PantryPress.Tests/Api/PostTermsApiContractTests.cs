using System.Globalization;
using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Api;

// PP5.5: the category and tag routes' contract (api-contract.md), with no database behind them: what the admin document
// declares for each route, the names of every field the admin client is written from, and the limits the descriptions
// spell out.
public sealed class PostTermsApiContractTests
{
    private const string Categories = "/api/v1/sites/{siteSlug}/categories";
    private const string OneCategory = Categories + "/{categoryId}";
    private const string Suggestions = Categories + "/suggestions";
    private const string Tags = "/api/v1/sites/{siteSlug}/tags";
    private const string OneTag = Tags + "/{tagId}";

    public static TheoryData<string, string, string[]> Answers => new()
    {
        { Categories, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Categories, "post", ["201", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OneCategory, "get", ["200", "401", "404", "413", "429", "500", "502", "504"] },
        { OneCategory, "put", ["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OneCategory, "delete", ["200", "400", "401", "403", "404", "409", "413", "422", "429", "500", "502", "504"] },
        { Suggestions, "get", ["200", "401", "403", "404", "413", "429", "500", "502", "504"] },
        { Suggestions, "post", ["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { Tags, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Tags, "post", ["201", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OneTag, "get", ["200", "401", "404", "413", "429", "500", "502", "504"] },
        { OneTag, "put", ["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OneTag, "delete", ["200", "400", "401", "403", "404", "409", "413", "422", "429", "500", "502", "504"] },
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_admin_document_declares_every_answer_of_each_route(string path, string method, string[] statuses)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

        Assert.Equal(statuses, Statuses(operation));
        Assert.Contains("site-not-found", Description(operation, "404"), StringComparison.Ordinal);

        // A write says what a retry gets (api-contract.md), and carries the key that makes one safe.
        if (method != "get")
        {
            Assert.Contains(operation.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "Idempotency-Key");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
        }
    }

    // A new word's 201 says where it is read, and the document declares the header, so a client can follow it.
    [Theory]
    [InlineData(Categories)]
    [InlineData(Tags)]
    public async Task A_new_word_declares_where_it_can_be_read(string list)
    {
        using var document = await AdminDocumentAsync();
        var created = document.RootElement.GetProperty("paths").GetProperty(list).GetProperty("post")
            .GetProperty("responses").GetProperty("201");

        Assert.Contains("Location", created.GetProperty("headers").EnumerateObject().Select(h => h.Name));
    }

    [Theory]
    [InlineData(OneCategory, "categoryId", "category-not-found")]
    [InlineData(OneTag, "tagId", "tag-not-found")]
    public async Task A_word_is_named_by_an_id_of_its_own_kind(string path, string parameter, string code)
    {
        using var document = await AdminDocumentAsync();
        var routes = document.RootElement.GetProperty("paths").GetProperty(path);

        foreach (var method in new[] { "get", "put", "delete" })
        {
            var operation = routes.GetProperty(method);
            Assert.Contains(code, Description(operation, "404"), StringComparison.Ordinal);
            Assert.Contains(
                "format",
                operation.GetProperty("parameters").EnumerateArray()
                    .Single(p => p.GetProperty("name").GetString() == parameter).GetProperty("schema").GetRawText(),
                StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Categories, OneCategory, "category")]
    [InlineData(Tags, OneTag, "tag")]
    public async Task A_write_says_what_a_taken_address_and_a_stale_version_mean(string list, string one, string word)
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var post = paths.GetProperty(list).GetProperty("post");
        var put = paths.GetProperty(one).GetProperty("put");

        Assert.Contains($"{word}-slug-taken", Description(post, "409"), StringComparison.Ordinal);
        Assert.Contains($"{word}-slug-taken", Description(put, "409"), StringComparison.Ordinal);
        Assert.Contains($"{word}-changed", Description(put, "409"), StringComparison.Ordinal);
        Assert.Contains($"{word}-changed", Description(paths.GetProperty(one).GetProperty("delete"), "409"), StringComparison.Ordinal);
        Assert.Contains("saves nothing", put.GetProperty("description").GetString(), StringComparison.Ordinal);

        // An address is settled once, which both writes say in words: the new word's answer says the name gives one and a
        // rename never moves it, and the change's says a move is deliberate and redirects nobody yet.
        Assert.Contains("never moves it", post.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("on purpose", put.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    // The limits are written out by hand in the descriptions, since an attribute cannot build them; this keeps them true.
    [Theory]
    [InlineData(Categories)]
    [InlineData(Tags)]
    public async Task A_refusal_spells_out_the_limits_it_holds_to(string list)
    {
        using var document = await AdminDocumentAsync();
        var invalid = Description(document.RootElement.GetProperty("paths").GetProperty(list).GetProperty("post"), "400");

        foreach (var limit in new[]
        {
            $"{PostTermLimits.MaxNameLength} characters",
            $"{PostTermLimits.MaxDescriptionLength} characters",
            $"1 to {PostTermLimits.MaxSlugLength} lowercase letters",
        })
        {
            Assert.Contains(limit, invalid, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Categories)]
    [InlineData(Tags)]
    public async Task A_list_declares_its_page_and_cursor(string list)
    {
        using var document = await AdminDocumentAsync();
        var get = document.RootElement.GetProperty("paths").GetProperty(list).GetProperty("get");

        Assert.Equal(
            ["cursor", "limit", "siteSlug"],
            get.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString())
                .Order(StringComparer.Ordinal));
        Assert.Contains(
            $"1 to {PostTermLimits.MaxPageSize.ToString("N0", CultureInfo.InvariantCulture)}",
            Description(get, "400"),
            StringComparison.Ordinal);
        // The truth about a cursor, which the contract review corrected: it names a position, and a list is this site's own.
        Assert.Contains(
            "A cursor names a position and nothing else",
            get.GetProperty("description").GetString(),
            StringComparison.Ordinal);
        Assert.Contains("cursor is not one this API wrote", Description(get, "400"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_starter_offer_says_what_it_is_and_what_an_add_refuses()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        Assert.Contains(
            "The same words for every site",
            paths.GetProperty(Suggestions).GetProperty("get").GetProperty("description").GetString(),
            StringComparison.Ordinal);
        var add = paths.GetProperty(Suggestions).GetProperty("post");
        Assert.Contains("adds nothing the second time", add.GetProperty("description").GetString(), StringComparison.Ordinal);
        foreach (var said in new[] { "missing or empty", "more than 100", "repeats one", "not in the suggestion list" })
        {
            Assert.Contains(said, Description(add, "400"), StringComparison.Ordinal);
        }
    }

    // Every name the admin app is written from, and every value of every wire enum: these are contracts now (PP5.5).
    [Fact]
    public async Task A_word_names_every_field_the_admin_app_reads_and_sends()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["name", "slug", "description"], Properties(schemas, "CreatePostTermRequest"));
        Assert.Equal(["version", "name", "slug", "description"], Properties(schemas, "UpdatePostTermRequest"));
        Assert.Equal(
            ["id", "version", "kind", "name", "slug", "description", "createdAt", "updatedAt"],
            Properties(schemas, "PostTermDetail"));
        Assert.Equal(["items", "nextCursor"], Properties(schemas, "PostTermPage"));
        Assert.Equal(["postsAffected"], Properties(schemas, "PostTermRemoved"));
        Assert.Equal(["slugs"], Properties(schemas, "AddSuggestedCategoriesRequest"));
        Assert.Equal(["groups"], Properties(schemas, "PostCategorySuggestions"));
        Assert.Equal(["group", "name", "recommended", "items"], Properties(schemas, "PostCategorySuggestionGroup"));
        Assert.Equal(["slug", "name", "held"], Properties(schemas, "PostCategorySuggestion"));
        Assert.Equal(["added", "alreadyHeld"], Properties(schemas, "PostCategoriesAdded"));

        Assert.Equal(["category", "tag"], EnumValues(schemas, "PostTermKind"));
        Assert.Equal(["courses", "cuisines", "diets", "seasons"], EnumValues(schemas, "PostCategoryGroup"));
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
