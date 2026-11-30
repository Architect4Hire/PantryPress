using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Tests.Posts;

// PP5.4 (api-contract.md): what a post's history promises a caller, before any route carries it (PP5.6, PP5.12). The
// validators answer at the facade edge in plain language, keyed by the field a caller sent; the enums' kebab-case names are
// wire contracts, so they are pinned here against the serializer every host uses.
public sealed class PostRevisionContractTests
{
    // The hosts' options (ApiService, Site, Gateway): camel-cased properties and kebab-case enum names, integers refused.
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
    };

    private static readonly PostId Post = new(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly PostRevisionId Revision = new(Guid.Parse("11111111-2222-4333-8444-555555555555"));
    private static readonly byte[] Version = [1, 2, 3, 4, 5, 6, 7, 8];

    // The same eight bytes as a post answers with them (PostVersion), which is what a restore's route reads.
    private const string TextVersion = "AQIDBAUGBwg=";

    [Theory]
    [InlineData(PostRevisionSaveOutcome.Created, "created")]
    [InlineData(PostRevisionSaveOutcome.Coalesced, "coalesced")]
    [InlineData(PostRevisionSaveOutcome.Unchanged, "unchanged")]
    [InlineData(PostRevisionKind.Draft, "draft")]
    [InlineData(PostRevisionKind.Published, "published")]
    [InlineData(PostBlockChangeKind.Unchanged, "unchanged")]
    [InlineData(PostBlockChangeKind.Added, "added")]
    [InlineData(PostBlockChangeKind.Removed, "removed")]
    [InlineData(PostField.Title, "title")]
    [InlineData(PostField.Slug, "slug")]
    [InlineData(PostField.Excerpt, "excerpt")]
    [InlineData(PostField.SeoTitle, "seo-title")]
    [InlineData(PostField.MetaDescription, "meta-description")]
    [InlineData(PostField.CanonicalUrl, "canonical-url")]
    public void Every_wire_name_is_pinned(object value, string name)
    {
        Assert.Equal($"\"{name}\"", JsonSerializer.Serialize(value, value.GetType(), Wire));
    }

    // Every value of every one of them is named, so a value added later fails here until its name is pinned too.
    [Fact]
    public void Every_value_of_every_wire_enum_is_pinned()
    {
        var pinned = typeof(PostRevisionContractTests)
            .GetMethod(nameof(Every_wire_name_is_pinned))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false)
            .Cast<InlineDataAttribute>()
            .Select(data => data.GetData(null!).Single()[0]!)
            .ToList();

        foreach (var type in new[]
        {
            typeof(PostRevisionSaveOutcome), typeof(PostRevisionKind), typeof(PostBlockChangeKind), typeof(PostField),
        })
        {
            Assert.Equal(
                Enum.GetValues(type).Cast<object>().Select(v => v.ToString()),
                pinned.Where(v => v.GetType() == type).Select(v => v.ToString()));
        }
    }

    // A block in a comparison is the editor's own node, so it has a wire shape of its own; the typed records have none,
    // which is why the comparison does not carry them.
    [Fact]
    public void A_compared_block_is_the_editors_node_on_the_wire()
    {
        var diff = PostRevisionDiff.Compare(
            Snapshot(new ParagraphBlock([new TextRun("Zest first.", null, false, false)])),
            Snapshot(new DividerBlock()));

        var written = JsonSerializer.Serialize(diff.Blocks[0], Wire);

        Assert.Contains("\"kind\":\"removed\"", written, StringComparison.Ordinal);
        Assert.Contains("\"block\":{\"type\":\"paragraph\"", written, StringComparison.Ordinal);
        Assert.Contains("\"text\":\"Zest first.\"", written, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_request_that_breaks_a_rule_is_refused_by_field_and_message(object request, string field, string message)
    {
        var error = await CheckAsync(request);

        Assert.NotNull(error);
        Assert.Equal([field], error.Fields.Keys);
        Assert.Equal([message], error.Fields[field]);
    }

    public static TheoryData<object, string, string> Refusals => new()
    {
        // Every call needs a post.
        { new SaveDraftRevisionRequest(default, Version), "postId", PostRevisionMessages.ChooseAPost },
        { new ListPostRevisionsRequest(default), "postId", PostRevisionMessages.ChooseAPost },
        { new ComparePostRevisionsRequest(default, null, null), "postId", PostRevisionMessages.ChooseAPost },
        { new RestorePostRevisionRequest(default, Revision, TextVersion), "postId", PostRevisionMessages.ChooseAPost },

        // A save and a restore need the version the caller read.
        { new SaveDraftRevisionRequest(Post, null), "expectedVersion", PostRevisionMessages.Reload },
        { new SaveDraftRevisionRequest(Post, [1, 2, 3]), "expectedVersion", PostRevisionMessages.Reload },
        { new RestorePostRevisionRequest(Post, Revision, null), "version", PostRevisionMessages.Reload },
        { new RestorePostRevisionRequest(Post, Revision, ""), "version", PostRevisionMessages.Reload },
        { new RestorePostRevisionRequest(Post, Revision, "AQIDBAUGBwgJ"), "version", PostRevisionMessages.Reload },
        { new RestorePostRevisionRequest(Post, Revision, "AQIDBAUGBwh="), "version", PostRevisionMessages.Reload },
        { new RestorePostRevisionRequest(Post, Revision, "AQIDBAUGBwg"), "version", PostRevisionMessages.Reload },

        // A restore needs a version of the post, and a comparison's sides are a version or the working copy.
        { new RestorePostRevisionRequest(Post, default, TextVersion), "revisionId", PostRevisionMessages.ChooseAVersion },
        { new ComparePostRevisionsRequest(Post, new PostRevisionId(Guid.Empty), null), "from", PostRevisionMessages.ChooseAVersion },
        { new ComparePostRevisionsRequest(Post, null, new PostRevisionId(Guid.Empty)), "to", PostRevisionMessages.ChooseAVersion },

        // A page is 1 to a hundred, and continues only from a cursor this server made.
        { new ListPostRevisionsRequest(Post, 0), "limit", "Ask for 1 to 100 versions at a time." },
        { new ListPostRevisionsRequest(Post, PostLimits.MaxRevisionPageSize + 1), "limit", "Ask for 1 to 100 versions at a time." },
        { new ListPostRevisionsRequest(Post, null, "not-a-cursor"), "cursor", "Start the list again." },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public async Task A_request_that_breaks_no_rule_is_accepted(object request)
    {
        Assert.Null(await CheckAsync(request));
    }

    public static TheoryData<object> Accepted => new()
    {
        new SaveDraftRevisionRequest(Post, Version),
        new ListPostRevisionsRequest(Post),
        new ListPostRevisionsRequest(Post, 1),
        new ListPostRevisionsRequest(Post, PostLimits.MaxRevisionPageSize),
        new ListPostRevisionsRequest(Post, PostLimits.DefaultRevisionPageSize, PostRevisionCursor.After(7)),
        new ComparePostRevisionsRequest(Post, null, null),
        new ComparePostRevisionsRequest(Post, Revision, Revision),
        new RestorePostRevisionRequest(Post, Revision, TextVersion),
    };

    // PP5.12: every id these answers carry is a plain GUID string, as every other admin answer's is - never the typed id's
    // {"value": ...} shape PP5.7 recorded - and each record answers with exactly these names.
    [Fact]
    public void Every_answer_carries_its_ids_as_plain_strings_under_these_names()
    {
        var id = Revision.Value;
        var saved = Written(new PostRevisionSaved(id, 3, DateTimeOffset.UnixEpoch, PostRevisionSaveOutcome.Created));
        Assert.Equal(["at", "id", "number", "outcome"], Names(saved));
        Assert.Equal($"\"{id:D}\"", saved.GetProperty("id").GetRawText());

        var listed = Written(new PostRevisionSummary(id, 3, PostRevisionKind.Draft, DateTimeOffset.UnixEpoch));
        Assert.Equal(["at", "id", "kind", "number"], Names(listed));
        Assert.Equal($"\"{id:D}\"", listed.GetProperty("id").GetRawText());

        var side = Written(new PostRevisionSide(id, 3, DateTimeOffset.UnixEpoch));
        Assert.Equal(["at", "number", "revision"], Names(side));
        Assert.Equal($"\"{id:D}\"", side.GetProperty("revision").GetRawText());
        Assert.Equal("null", Written(new PostRevisionSide(null, null, DateTimeOffset.UnixEpoch)).GetProperty("revision").GetRawText());

        var restored = Written(new PostRevisionRestored(PostDetails.From(PostRows.NewPost(), null, [], [], null), true, id, 4, DateTimeOffset.UnixEpoch, id));
        Assert.Equal(["at", "changed", "current", "kept", "number", "revision"], Names(restored));
        Assert.Equal($"\"{id:D}\"", restored.GetProperty("revision").GetRawText());
        Assert.Equal($"\"{id:D}\"", restored.GetProperty("kept").GetRawText());
        Assert.Equal(JsonValueKind.Object, restored.GetProperty("current").ValueKind);
    }

    [Fact]
    public void A_restores_body_carries_the_version_alone()
    {
        Assert.Equal(["version"], Names(Written(new RestorePostRevisionBody(TextVersion))));
        Assert.Equal(TextVersion, JsonSerializer.Deserialize<RestorePostRevisionBody>("""{"version":"AQIDBAUGBwg="}""", Wire)!.Version);
    }

    private static JsonElement Written<T>(T value) =>
        JsonDocument.Parse(JsonSerializer.Serialize(value, Wire)).RootElement.Clone();

    private static IEnumerable<string> Names(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);

    [Fact]
    public async Task An_empty_request_is_refused_without_a_field()
    {
        var error = await new SaveDraftRevisionRequestValidator().CheckAsync(null, CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal([""], error.Fields.Keys);
    }

    private static Task<Error?> CheckAsync(object request) => request switch
    {
        SaveDraftRevisionRequest save => new SaveDraftRevisionRequestValidator().CheckAsync(save, CancellationToken.None),
        ListPostRevisionsRequest list => new ListPostRevisionsRequestValidator().CheckAsync(list, CancellationToken.None),
        ComparePostRevisionsRequest compare => new ComparePostRevisionsRequestValidator().CheckAsync(compare, CancellationToken.None),
        RestorePostRevisionRequest restore => new RestorePostRevisionRequestValidator().CheckAsync(restore, CancellationToken.None),
        _ => throw new InvalidOperationException("Not one of the four requests."),
    };

    private static PostSnapshot Snapshot(Block block) =>
        new(Post, "T", "s", null, null, null, null, new BlockDocument([block]));
}
