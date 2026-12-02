using System.Globalization;
using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Api;

// PP5.6: the post routes' contract (api-contract.md), with no database behind them: what the admin document declares for
// each route, the names of every field the admin client is written from, the block tree described rather than left as the
// binder's own loose shape, and the limits the descriptions spell out.
public sealed class PostsApiContractTests
{
    private const string Posts = "/api/v1/sites/{siteSlug}/posts";
    private const string OnePost = Posts + "/{postId}";
    private const string Restore = OnePost + "/restore";

    public static TheoryData<string, string, string[]> Answers => new()
    {
        { Posts, "get", ["200", "400", "401", "404", "413", "429", "500", "502", "504"] },
        { Posts, "post", ["201", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OnePost, "get", ["200", "401", "404", "413", "429", "500", "502", "504"] },
        { OnePost, "put", ["200", "400", "401", "403", "404", "409", "413", "415", "422", "429", "500", "502", "504"] },
        { OnePost, "delete", ["204", "400", "401", "403", "404", "409", "413", "422", "429", "500", "502", "504"] },
        // 415 since PP5.21: the put-back takes a body now, optional though it is.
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

        // A write says what a retry gets (api-contract.md), and carries the key that makes one safe.
        if (method != "get")
        {
            Assert.Contains(operation.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "Idempotency-Key");
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
        }
    }

    // A new post's 201 says where it is read, and the document declares the header, so a client can follow it.
    [Fact]
    public async Task A_new_post_declares_where_it_can_be_read()
    {
        using var document = await AdminDocumentAsync();
        var created = document.RootElement.GetProperty("paths").GetProperty(Posts).GetProperty("post")
            .GetProperty("responses").GetProperty("201");

        Assert.Contains("Location", created.GetProperty("headers").EnumerateObject().Select(h => h.Name));
    }

    // Every route that names a post says that an unknown id, another site's, and - for an author - someone else's are one
    // answer, so no refusal tells an author a post is there (SITE-010).
    [Theory]
    [InlineData(OnePost, "get")]
    [InlineData(OnePost, "put")]
    [InlineData(OnePost, "delete")]
    [InlineData(Restore, "post")]
    public async Task A_post_is_named_by_an_id_within_its_site_alone(string path, string method)
    {
        using var document = await AdminDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method);

        var missing = Description(operation, "404");
        Assert.Contains("post-not-found", missing, StringComparison.Ordinal);
        Assert.Contains("someone else's", missing, StringComparison.Ordinal);
        Assert.Contains("one answer", missing, StringComparison.Ordinal);
        Assert.Contains(
            "format",
            operation.GetProperty("parameters").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "postId").GetProperty("schema").GetRawText(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_write_says_what_a_taken_address_and_a_stale_version_mean()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var post = paths.GetProperty(Posts).GetProperty("post");
        var put = paths.GetProperty(OnePost).GetProperty("put");

        Assert.Contains("post-slug-taken", Description(post, "409"), StringComparison.Ordinal);
        Assert.Contains("post-slug-taken", Description(put, "409"), StringComparison.Ordinal);
        Assert.Contains("post-changed", Description(put, "409"), StringComparison.Ordinal);
        Assert.Contains("post-deleted", Description(put, "409"), StringComparison.Ordinal);
        Assert.Contains("saves nothing", put.GetProperty("description").GetString(), StringComparison.Ordinal);

        // An address a blogger chose is never quietly moved, and a derived one is made from the title: both writes say so.
        Assert.Contains("made from the title", post.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("is never moved", post.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("never quietly changed", Description(post, "409"), StringComparison.Ordinal);

        // Both writes say what the byline does when none is sent, which is not the same thing on a create and a save, and
        // not the same thing for an author - a client written from this document would otherwise erase a byline.
        Assert.Contains("the post is the caller's own", post.GetProperty("description").GetString(), StringComparison.Ordinal);
        var saving = put.GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains("clears the byline", saving, StringComparison.Ordinal);
        Assert.Contains("an author's save leaves the byline as it stands", saving, StringComparison.Ordinal);
    }

    // Deleting a post is the trash, not a removal, and only a draft goes in it: the routes say both in plain words.
    [Fact]
    public async Task Deleting_and_putting_back_say_what_they_do()
    {
        using var document = await AdminDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var delete = paths.GetProperty(OnePost).GetProperty("delete");
        var restore = paths.GetProperty(Restore).GetProperty("post");

        Assert.Contains("goes to the trash", delete.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("nothing of it is lost", delete.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("post-not-draft", Description(delete, "409"), StringComparison.Ordinal);
        Assert.Contains("changes nothing and answers 204", delete.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("post-slug-taken", Description(restore, "409"), StringComparison.Ordinal);
        Assert.Contains("changes nothing, whatever the body asks for", restore.GetProperty("description").GetString(), StringComparison.Ordinal);

        // PP5.21: the way out of a taken address is now the put-back's own - another address, sent or settled here - and
        // moving the post that holds it is the other way, since nothing in the trash is edited.
        var takenBack = Description(restore, "409");
        Assert.Contains("put it back at another address", takenBack, StringComparison.Ordinal);
        Assert.Contains("move that other post", takenBack, StringComparison.Ordinal);
        Assert.Contains("Nothing in the trash is edited", takenBack, StringComparison.Ordinal);
    }

    // PP5.21: a put-back settles one address, and the document says which three ways it can be settled, what each refuses,
    // and that the body is optional - a client written from this document must be able to send nothing at all.
    [Fact]
    public async Task Putting_back_says_how_its_address_is_settled()
    {
        using var document = await AdminDocumentAsync();
        var restore = document.RootElement.GetProperty("paths").GetProperty(Restore).GetProperty("post");
        var description = restore.GetProperty("description").GetString() ?? string.Empty;

        Assert.Contains("send nothing to have it back at its own", description, StringComparison.Ordinal);
        Assert.Contains("never moved for you", description, StringComparison.Ordinal);
        Assert.Contains("first free address counting up from its own", description, StringComparison.Ordinal);
        Assert.Contains("not both", description, StringComparison.Ordinal);

        Assert.Contains("deriveSlug false says nothing", description, StringComparison.Ordinal);

        // The redirect a moved post owes is the publish's, not the put-back's (POST-007; PP5.15).
        Assert.Contains("when it is next published, not here", description, StringComparison.Ordinal);

        // A put-back that moved the post changed one of its words, so it answers about history as a save does.
        Assert.Contains("revision says what it kept", description, StringComparison.Ordinal);

        // And it takes a body, so the binder's own refusal is described here as the create's and the save's are.
        Assert.Contains("wrong JSON kind", description, StringComparison.Ordinal);

        // What the 400 refuses, each in the caller's own words.
        var invalid = Description(restore, "400");
        Assert.Contains("one the blog keeps for its own pages", invalid, StringComparison.Ordinal);
        Assert.Contains("both a slug and deriveSlug", invalid, StringComparison.Ordinal);
        Assert.Contains("every address along the post's own already taken", invalid, StringComparison.Ordinal);

        // A refusal is an answer a key replays, so a corrected put-back needs a key of its own (PP1.9), as the save says.
        Assert.Contains("a new Idempotency-Key", invalid, StringComparison.Ordinal);
        Assert.Contains("a new Idempotency-Key", Description(restore, "409"), StringComparison.Ordinal);

        // The body is the one the client is written from, and sending none is the put-back that asks for nothing.
        Assert.Equal(
            ["slug", "deriveSlug"],
            Properties(document.RootElement.GetProperty("components").GetProperty("schemas"), "RestorePostRequest"));
        Assert.False(restore.GetProperty("requestBody").TryGetProperty("required", out var required) && required.GetBoolean());

        // And the answer is the post itself, so a caller learns the address its put-back settled on without reading again.
        Assert.Contains(
            "PostDetail",
            restore.GetProperty("responses").GetProperty("200").GetRawText(),
            StringComparison.Ordinal);
    }

    // The limits are written out by hand in the descriptions, since an attribute cannot build them; this keeps them true.
    [Fact]
    public async Task A_refusal_spells_out_the_limits_it_holds_to()
    {
        using var document = await AdminDocumentAsync();
        var invalid = Description(document.RootElement.GetProperty("paths").GetProperty(Posts).GetProperty("post"), "400");

        foreach (var limit in new[]
        {
            $"1 to {PostLimits.MaxSlugLength} lower-case letters",
            $"more than {PostLimits.MaxCategoriesPerPost} categories",
            $"{PostLimits.MaxTagsPerPost} tags",
        })
        {
            Assert.Contains(limit, invalid, StringComparison.Ordinal);
        }

        // And it names the things only the block schema can refuse, and the binder's own 400 (PP5.2's hand-off).
        Assert.Contains("the block schema refuses", invalid, StringComparison.Ordinal);

        // A category or tag can also go away under a running save, which is a field error rather than a changed post.
        Assert.Contains("taken off the blog while the save is running", invalid, StringComparison.Ordinal);

        // And a recipe card naming another blog's recipe, which the block schema cannot see and the save checks (RCP-009).
        Assert.Contains("not this blog's own", invalid, StringComparison.Ordinal);

        // And a photo the blog may not use, which the save checks too, on a new post and a save alike (PP6.1a).
        var saved = Description(document.RootElement.GetProperty("paths").GetProperty(OnePost).GetProperty("put"), "400");
        foreach (var said in new[]
        {
            "a photo the post does not name already", "attrs.mediaId", "attrs.images[1].mediaId", "new Idempotency-Key",
            "featuredImage.mediaId", "pinnableImage.mediaId", "all-zero",
        })
        {
            Assert.Contains(said, invalid, StringComparison.Ordinal);
            Assert.Contains(said, saved, StringComparison.Ordinal);
        }

        Assert.Contains(
            "wrong JSON kind",
            document.RootElement.GetProperty("paths").GetProperty(Posts).GetProperty("post")
                .GetProperty("description").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_declares_its_page_its_cursor_and_its_filters()
    {
        using var document = await AdminDocumentAsync();
        var get = document.RootElement.GetProperty("paths").GetProperty(Posts).GetProperty("get");

        Assert.Equal(
            ["cursor", "deleted", "limit", "mine", "review", "search", "siteSlug", "status"],
            get.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString())
                .Order(StringComparer.Ordinal));
        Assert.Contains(
            $"1 to {PostLimits.MaxPostPageSize.ToString("N0", CultureInfo.InvariantCulture)}",
            Description(get, "400"),
            StringComparison.Ordinal);

        // The truth about a cursor: it names a position in the list it came from, and never who may read it.
        var description = get.GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains("names a position in the list it came from", description, StringComparison.Ordinal);
        Assert.Contains("not who may read it", description, StringComparison.Ordinal);
        Assert.Contains("names a different list", Description(get, "400"), StringComparison.Ordinal);
    }

    // Every name the admin app is written from: these are contracts now.
    [Fact]
    public async Task A_post_names_every_field_the_admin_app_reads_and_sends()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(
            [
                "title", "slug", "excerpt", "body", "authorId", "seoTitle", "metaDescription", "canonicalUrl",
                "featuredImage", "pinnableImage", "categoryIds", "tagIds",
            ],
            Properties(schemas, "PostContent"));
        Assert.Equal(["mediaId", "alt"], Properties(schemas, "PostImageInput"));
        Assert.Equal(["mediaId", "alt"], Properties(schemas, "PostImage"));
        Assert.Equal(["version", "content"], Properties(schemas, "UpdatePostRequest"));
        Assert.Equal(
            [
                "id", "version", "title", "slug", "excerpt", "body", "authorId", "authorName", "seoTitle",
                "metaDescription", "canonicalUrl", "featuredImage", "pinnableImage", "status", "scheduledAt", "firstPublishedAt", "updatedOn", "deletedAt", "review", "reviewNote",
                "reviewChangedAt", "categories", "tags", "createdAt", "updatedAt", "revision",
            ],
            Properties(schemas, "PostDetail"));

        // What a save kept is the history's own record, so a change to its shape (PP5.12 made its id a plain GUID) fails
        // here as well as in the history's own tests.
        Assert.Contains(
            "PostRevisionSaved",
            schemas.GetProperty("PostDetail").GetProperty("properties").GetProperty("revision").GetRawText(),
            StringComparison.Ordinal);
        Assert.Contains(
            "uuid",
            schemas.GetProperty("PostRevisionSaved").GetProperty("properties").GetProperty("id").GetRawText(),
            StringComparison.Ordinal);
        Assert.Equal(
            [
                "id", "version", "title", "slug", "excerpt", "authorId", "authorName", "status", "scheduledAt",
                "firstPublishedAt", "updatedOn", "deletedAt", "review", "reviewChangedAt", "createdAt", "updatedAt",
            ],
            Properties(schemas, "PostSummary"));

        // PP6.1b: each image is always written, an object or null, so a reader that finds none knows the post has none.
        foreach (var image in new[] { "featuredImage", "pinnableImage" })
        {
            var written = schemas.GetProperty("PostDetail").GetProperty("properties").GetProperty(image).GetRawText();
            Assert.Contains("\"null\"", written, StringComparison.Ordinal);
            Assert.Contains("PostImage", written, StringComparison.Ordinal);
            Assert.Contains(image, schemas.GetProperty("PostDetail").GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        }

        // PP5.15: "Updated on" is a UTC instant that is null until a material republish, in the detail and the list alike.
        foreach (var schema in new[] { "PostDetail", "PostSummary" })
        {
            var updatedOn = schemas.GetProperty(schema).GetProperty("properties").GetProperty("updatedOn").GetRawText();
            Assert.Contains("\"null\"", updatedOn, StringComparison.Ordinal);
            Assert.Contains("\"date-time\"", updatedOn, StringComparison.Ordinal);
        }

        Assert.Equal(["items", "nextCursor"], Properties(schemas, "PostSummaryPage"));
        Assert.Equal(["id", "name", "slug"], Properties(schemas, "PostTermRef"));
        Assert.Equal(["draft", "scheduled", "published", "unpublished", "publishing"], EnumValues(schemas, "PostStatus"));
    }

    // The block tree is described rather than left as the binder's loose shape (PP5.2's hand-off), and the bucket the
    // binder keeps unknown keys in is not a field a caller sends.
    [Fact]
    public async Task The_block_document_is_described_and_carries_no_unknown_bucket()
    {
        using var document = await AdminDocumentAsync();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["version", "doc"], Properties(schemas, "BlockDocumentInput"));
        Assert.Equal(["type", "attrs", "content", "marks", "text"], Properties(schemas, "BlockNodeInput"));
        Assert.Equal(["type", "attrs"], Properties(schemas, "BlockMarkInput"));

        foreach (var name in new[] { "BlockDocumentInput", "BlockNodeInput", "BlockMarkInput" })
        {
            var described = schemas.GetProperty(name).GetProperty("description").GetString() ?? string.Empty;
            Assert.Contains("block document", described, StringComparison.Ordinal);
            Assert.Contains("recipeCard", described, StringComparison.Ordinal);
            Assert.DoesNotContain("unknown", Properties(schemas, name));
        }

        // A node holds its children, so the schema is recursive rather than a dictionary of anything.
        Assert.Contains(
            "BlockNodeInput",
            schemas.GetProperty("BlockNodeInput").GetProperty("properties").GetProperty("content").GetRawText(),
            StringComparison.Ordinal);

        // The body a post answers with refers to the one schema every answer carrying stored block JSON refers to, and
        // that schema is described as stored JSON - a whole document or one node of one - rather than as a request's tree.
        var body = schemas.GetProperty("PostDetail").GetProperty("properties").GetProperty("body");
        Assert.Contains("JsonElement", body.GetRawText(), StringComparison.Ordinal);
        var stored = schemas.GetProperty("JsonElement").GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains("Stored block JSON", stored, StringComparison.Ordinal);
        Assert.Contains("single node", stored, StringComparison.Ordinal);

        // The attributes a node carries are not described as a document: an attribute's value is a word, a number, or an
        // id, and the schema says only that it is an object's worth of them.
        Assert.DoesNotContain(
            "block document",
            schemas.GetProperty("BlockNodeInput").GetProperty("properties").GetProperty("attrs").GetRawText(),
            StringComparison.Ordinal);
    }

    // The page the list gives when none is asked for is part of the contract the admin client is written from.
    [Fact]
    public async Task The_list_declares_the_page_it_gives_by_default()
    {
        using var document = await AdminDocumentAsync();
        var limit = document.RootElement.GetProperty("paths").GetProperty(Posts).GetProperty("get")
            .GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "limit");

        Assert.Equal(50, PostLimits.DefaultPostPageSize);
        Assert.Contains(
            $"Missing means {PostLimits.DefaultPostPageSize}",
            limit.GetProperty("description").GetString() ?? string.Empty,
            StringComparison.Ordinal);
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
