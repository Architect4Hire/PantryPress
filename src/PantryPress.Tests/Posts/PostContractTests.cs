using System.Text.Json;
using System.Text.Json.Serialization;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Tests.Posts;

// PP5.6: every rule a request for a post is held to, by the field it is reported against and the words a blogger reads -
// the messages are the contract the admin app shows, so each is pinned here rather than inferred from a refusal - and the
// wire names of what a post answers with. The routes' own declared answers are PostsApiContractTests'.
public sealed class PostContractTests
{
    // The hosts' options (ApiService, Site, Gateway): camel-cased properties and kebab-case enum names, integers refused.
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
    };

    private static readonly string Version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

    private static readonly Guid Word = Guid.Parse("11111111-2222-4333-8444-555555555555");

    public static TheoryData<object, string, string> Refusals => new()
    {
        // A title: written, short enough, and on one line.
        { New(title: null), "title", PostMessages.TitleRequired },
        { New(title: ""), "title", PostMessages.TitleRequired },
        { New(title: "   "), "title", PostMessages.TitleRequired },
        { New(title: new string('x', PostLimits.MaxTitleLength + 1)), "title", PostMessages.TitleTooLong },
        { New(title: "Two\nlines"), "title", PostMessages.Unreadable },
        { New(title: "Bell\u0007"), "title", PostMessages.Unreadable },
        { New(title: "Half \ud83c a pair"), "title", PostMessages.Unreadable },

        // An address, when the caller chose one. The shape is what checks for ASCII.
        { New(slug: ""), "slug", PostSlugs.InvalidMessage },
        { New(slug: "Lemon-tart"), "slug", PostSlugs.InvalidMessage },
        { New(slug: "lemon tart"), "slug", PostSlugs.InvalidMessage },
        { New(slug: "-lemon"), "slug", PostSlugs.InvalidMessage },
        { New(slug: "lemon--tart"), "slug", PostSlugs.InvalidMessage },
        { New(slug: "crème"), "slug", PostSlugs.InvalidMessage },
        { New(slug: "ｌemon"), "slug", PostSlugs.InvalidMessage },
        { New(slug: new string('a', PostLimits.MaxSlugLength + 1)), "slug", PostSlugs.InvalidMessage },

        // A word the blog's own pages answer on, which says why rather than saying it is taken.
        { New(slug: "category"), "slug", PostSlugs.ReservedMessage },
        { New(slug: "feed"), "slug", PostSlugs.ReservedMessage },
        { New(slug: "sitemap"), "slug", PostSlugs.ReservedMessage },

        // The optional texts.
        { New(excerpt: ""), "excerpt", PostMessages.ExcerptBlank },
        { New(excerpt: "  "), "excerpt", PostMessages.ExcerptBlank },
        { New(excerpt: new string('x', PostLimits.MaxExcerptLength + 1)), "excerpt", PostMessages.ExcerptTooLong },
        { New(excerpt: "Two\nlines"), "excerpt", PostMessages.Unreadable },
        { New(seoTitle: new string('x', PostLimits.MaxSeoTitleLength + 1)), "seoTitle", PostMessages.SeoTitleTooLong },
        { New(seoTitle: "  "), "seoTitle", PostMessages.ExcerptBlank },
        {
            New(metaDescription: new string('x', PostLimits.MaxMetaDescriptionLength + 1)),
            "metaDescription",
            PostMessages.MetaDescriptionTooLong
        },
        { New(metaDescription: "Two\nlines"), "metaDescription", PostMessages.Unreadable },

        // A canonical address: a web page, never an email address, and held to the body's own link rules.
        { New(canonicalUrl: "mailto:cook@example.com"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "example.com/lemon"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "javascript:alert(1)"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "https://"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "https://user@example.com/"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "https://example.com/a b"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },
        { New(canonicalUrl: "https://example.com/<x>"), "canonicalUrl", PostMessages.CanonicalUrlInvalid },

        // The featured and pinnable images (PP6.1b): a photo's id, which nobody's is not, and words held to a body photo's.
        { New(featuredImage: new(null, "A slice")), "featuredImage.mediaId", PostMessages.UnknownPhoto },
        { New(featuredImage: new(Guid.Empty, "A slice")), "featuredImage.mediaId", PostMessages.UnknownPhoto },
        { New(pinnableImage: new(null, null)), "pinnableImage.mediaId", PostMessages.UnknownPhoto },
        {
            New(featuredImage: new(Guid.NewGuid(), new string('x', BlockDocumentLimits.MaxAltLength + 1))),
            "featuredImage.alt",
            BlockDocumentReader.AltTooLong
        },
        { New(featuredImage: new(Guid.NewGuid(), "Two\nlines")), "featuredImage.alt", BlockDocumentReader.AltBroken },
        { New(pinnableImage: new(Guid.NewGuid(), "Half \ud83c")), "pinnableImage.alt", BlockDocumentReader.AltBroken },
        { Save(content: New(pinnableImage: new(Guid.Empty, null))), "content.pinnableImage.mediaId", PostMessages.UnknownPhoto },
        {
            New(canonicalUrl: "https://example.com/" + new string('a', PostLimits.MaxCanonicalUrlLength)),
            "canonicalUrl",
            PostMessages.CanonicalUrlTooLong
        },

        // Nobody's id is nobody, so it never reaches the membership question.
        { New(authorId: Guid.Empty), "authorId", PostMessages.UnknownAuthor },

        // The words a post is filed under.
        { New(categoryIds: [null]), "categoryIds[0]", PostMessages.UnknownCategory },
        { New(categoryIds: [Guid.Empty]), "categoryIds[0]", PostMessages.UnknownCategory },
        { New(categoryIds: [Word, Word]), "categoryIds[1]", PostMessages.CategoryTwice },
        { New(tagIds: [null]), "tagIds[0]", PostMessages.UnknownTag },
        { New(tagIds: [Word, Word]), "tagIds[1]", PostMessages.TagTwice },
        {
            New(categoryIds: [.. Enumerable.Range(0, PostLimits.MaxCategoriesPerPost + 1).Select(_ => (Guid?)Guid.NewGuid())]),
            "categoryIds",
            PostMessages.TooManyCategories
        },
        {
            New(tagIds: [.. Enumerable.Range(0, PostLimits.MaxTagsPerPost + 1).Select(_ => (Guid?)Guid.NewGuid())]),
            "tagIds",
            PostMessages.TooManyTags
        },

        // The body, which is read against the block schema at its own JSON paths (PP5.2).
        { New() with { Body = null }, "body", BlockDocumentReader.NoContent },
        { NewWithBody("""{"version":2,"doc":{"type":"doc","content":[]}}"""), "body.version", BlockDocumentReader.UnknownVersion },
        { NewWithBody("""{"version":1,"doc":{"type":"marquee","content":[]}}"""), "body.doc.type", BlockDocumentReader.NotOurs },

        // A save: the same rules under content., and the version the caller read.
        { new UpdatePostRequest(null, Content()), "version", PostMessages.Reload },
        { Save(version: ""), "version", PostMessages.Reload },
        { Save(version: "AQIDBAUGBwg"), "version", PostMessages.Reload },
        { Save(version: "AQIDBAUGBw=="), "version", PostMessages.Reload },
        { new UpdatePostRequest(Version, null), "content", PostMessages.ContentRequired },
        { Save(content: New(title: null)), "content.title", PostMessages.TitleRequired },
        { Save(content: New(slug: "Lemon")), "content.slug", PostSlugs.InvalidMessage },
        { Save(content: New(slug: "tag")), "content.slug", PostSlugs.ReservedMessage },
        { Save(content: New() with { Body = null }), "content.body", BlockDocumentReader.NoContent },
        { Save(content: New(categoryIds: [null])), "content.categoryIds[0]", PostMessages.UnknownCategory },

        // A page of the list.
        { new ListPostsQuery(0, null, null, null, null, null), "limit", PostMessages.PageSize },
        { new ListPostsQuery(-1, null, null, null, null, null), "limit", PostMessages.PageSize },
        { new ListPostsQuery(PostLimits.MaxPostPageSize + 1, null, null, null, null, null), "limit", PostMessages.PageSize },
        { new ListPostsQuery(null, "not-a-cursor", null, null, null, null), "cursor", PostMessages.StartAgain },
        { new ListPostsQuery(null, "", null, null, null, null), "cursor", PostMessages.StartAgain },
        { new ListPostsQuery(null, null, null, (PostStatus)9, null, null), "status", PostMessages.StatusUnknown },
        { new ListPostsQuery(null, null, null, null, null, null, (PostReviewState)9), "review", PostMessages.ReviewUnknown },
        { new ListPostsQuery(null, null, null, null, null, "Two\nlines"), "search", PostMessages.SearchUnreadable },
        {
            new ListPostsQuery(null, null, null, null, null, new string('x', PostLimits.MaxSearchLength + 1)),
            "search",
            PostMessages.SearchTooLong
        },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Every_rule_answers_at_its_field_with_the_words_a_blogger_reads(object request, string field, string message)
    {
        var error = await CheckAsync(request);

        Assert.NotNull(error);
        Assert.Equal("validation-failed", error.Code);
        Assert.Equal(ErrorKind.Validation, error.Kind);
        Assert.Contains(field, error.Fields.Keys);
        Assert.Contains(message, error.Fields[field]);
    }

    public static TheoryData<object> Accepted => new()
    {
        New(),
        New(slug: null),
        New(excerpt: null),
        New(seoTitle: null),
        New(metaDescription: null),
        New(canonicalUrl: null),
        New(authorId: null),
        New(title: " A title with spaces at both ends "),
        New(title: "Tab\there"),
        New(title: new string('x', PostLimits.MaxTitleLength)),
        New(slug: new string('a', PostLimits.MaxSlugLength)),
        New(slug: "categories-i-love"),
        New(excerpt: new string('x', PostLimits.MaxExcerptLength)),
        New(canonicalUrl: "http://example.com/lemon-tart/"),
        New(canonicalUrl: "https://example.com/?a=1#b"),
        New(featuredImage: new(Guid.NewGuid(), null)),
        New(featuredImage: new(Guid.NewGuid(), string.Empty), pinnableImage: new(Guid.NewGuid(), "  ")),
        New(featuredImage: new(Guid.NewGuid(), new string('x', BlockDocumentLimits.MaxAltLength)), pinnableImage: new(Guid.NewGuid(), "Pin it, café-style 🍋")),
        New(categoryIds: []),
        New(tagIds: []),
        New(categoryIds: [.. Enumerable.Range(0, PostLimits.MaxCategoriesPerPost).Select(_ => (Guid?)Guid.NewGuid())]),
        New(tagIds: [.. Enumerable.Range(0, PostLimits.MaxTagsPerPost).Select(_ => (Guid?)Guid.NewGuid())]),
        Save(),
        Save(content: New(slug: null)),
        new ListPostsQuery(null, null, null, null, null, null),
        new ListPostsQuery(1, null, true, PostStatus.Draft, true, "lemon"),
        new ListPostsQuery(PostLimits.MaxPostPageSize, null, false, PostStatus.Unpublished, false, null),
        new ListPostsQuery(null, null, null, null, null, "   "),
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public async Task What_the_rules_allow_is_accepted(object request) => Assert.Null(await CheckAsync(request));

    // A cursor this list gave is read back; one it did not is refused by the rule, never by a throw.
    [Fact]
    public async Task A_cursor_this_list_gave_is_accepted()
    {
        var filter = PostListFilter.From(new ListPostsQuery(null, null, true, PostStatus.Draft, true, "lemon"));
        var cursor = PostListCursor.After(new PostListPosition(DateTimeOffset.UnixEpoch, new PostId(Guid.NewGuid())), filter);

        Assert.Null(await CheckAsync(new ListPostsQuery(null, cursor, true, PostStatus.Draft, true, "lemon")));
    }

    // The same cursor under a different list is refused at the cursor, not thrown at.
    [Fact]
    public async Task A_cursor_of_another_list_is_refused_at_the_cursor()
    {
        var cursor = PostListCursor.After(
            new PostListPosition(DateTimeOffset.UnixEpoch, new PostId(Guid.NewGuid())),
            PostListFilter.All);

        var error = await CheckAsync(new ListPostsQuery(null, cursor, null, PostStatus.Draft, null, null));

        Assert.NotNull(error);
        Assert.Contains(PostMessages.StartAgain, error.Fields["cursor"]);
    }

    // A search that is itself refused is the only thing the caller hears about: a cursor is only read against a filter the
    // caller would actually get.
    [Fact]
    public async Task A_refused_search_is_not_also_a_refused_cursor()
    {
        var cursor = PostListCursor.After(
            new PostListPosition(DateTimeOffset.UnixEpoch, new PostId(Guid.NewGuid())),
            PostListFilter.All);

        var error = await CheckAsync(new ListPostsQuery(null, cursor, null, null, null, "Two\nlines"));

        Assert.NotNull(error);
        Assert.Equal(["search"], error.Fields.Keys);
    }

    [Fact]
    public async Task An_empty_request_is_refused_at_no_field()
    {
        var error = await new PostContentValidator().CheckAsync(null, CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal([""], error.Fields.Keys);
    }

    // The messages name the limits they hold to, so a limit cannot move without its words moving with it.
    [Fact]
    public void Every_message_names_its_own_limit()
    {
        Assert.Contains("200", PostMessages.TitleTooLong, StringComparison.Ordinal);
        Assert.Contains("500", PostMessages.ExcerptTooLong, StringComparison.Ordinal);
        Assert.Contains("100", PostMessages.SeoTitleTooLong, StringComparison.Ordinal);
        Assert.Contains("320", PostMessages.MetaDescriptionTooLong, StringComparison.Ordinal);
        Assert.Contains("2,048", PostMessages.CanonicalUrlTooLong, StringComparison.Ordinal);
        Assert.Contains("20", PostMessages.TooManyCategories, StringComparison.Ordinal);
        Assert.Contains("50", PostMessages.TooManyTags, StringComparison.Ordinal);
        Assert.Contains("100", PostMessages.PageSize, StringComparison.Ordinal);
        Assert.Contains("100", PostMessages.SearchTooLong, StringComparison.Ordinal);
        Assert.Contains(PostLimits.MaxSlugLength.ToString(), PostSlugs.InvalidMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PostStatus.Draft, "draft")]
    [InlineData(PostStatus.Scheduled, "scheduled")]
    [InlineData(PostStatus.Published, "published")]
    [InlineData(PostStatus.Unpublished, "unpublished")]
    [InlineData(PostStatus.Publishing, "publishing")]
    public void Every_status_has_its_wire_name(PostStatus status, string name) =>
        Assert.Equal($"\"{name}\"", JsonSerializer.Serialize(status, Wire));

    // PP5.17: where a post stands with its reviewers, by name on the wire, never by number.
    [Theory]
    [InlineData(PostReviewState.None, "none")]
    [InlineData(PostReviewState.Submitted, "submitted")]
    [InlineData(PostReviewState.Returned, "returned")]
    public void Every_review_state_has_its_wire_name(PostReviewState state, string name) =>
        Assert.Equal($"\"{name}\"", JsonSerializer.Serialize(state, Wire));

    // The numbers are stored, so they never change; the table's check lists them one by one.
    [Fact]
    public void Review_states_keep_their_numbers() =>
        Assert.Equal(
            [(PostReviewState.None, 0), (PostReviewState.Submitted, 1), (PostReviewState.Returned, 2)],
            Enum.GetValues<PostReviewState>().Select(s => (s, (int)s)));

    // What a post answers with, under the serializer every host uses: the field names the admin app is written against.
    [Fact]
    public void A_post_answers_with_these_field_names()
    {
        var detail = new PostDetail(
            Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"),
            Version,
            "Lemon tart",
            "lemon-tart",
            "Sharp and silky.",
            PostDetails.Body("""{"version":1,"doc":{"type":"doc","content":[]}}"""),
            Word,
            "Robin Baker",
            "Lemon tart",
            "How to make one.",
            "https://example.com/lemon-tart/",
            new PostImage(Word, "A slice of lemon tart"),
            null,
            PostStatus.Draft,
            null,
            null,
            null,
            null,
            PostReviewState.Returned,
            "Shorter intro, please.",
            DateTimeOffset.UnixEpoch,
            [new PostTermRef(Word, "Desserts", "desserts")],
            [],
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            new PostRevisionSaved(Word, 1, DateTimeOffset.UnixEpoch, PostRevisionSaveOutcome.Created));

        using var written = JsonDocument.Parse(JsonSerializer.Serialize(detail, Wire));

        Assert.Equal(
            [
                "authorId", "authorName", "body", "canonicalUrl", "categories", "createdAt", "deletedAt", "excerpt",
                "featuredImage", "firstPublishedAt", "id", "metaDescription", "pinnableImage", "review", "reviewChangedAt",
                "reviewNote", "revision", "scheduledAt", "seoTitle", "slug", "status", "tags", "title", "updatedAt", "updatedOn",
                "version",
            ],
            written.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["alt", "mediaId"],
            written.RootElement.GetProperty("featuredImage").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(JsonValueKind.Null, written.RootElement.GetProperty("pinnableImage").ValueKind);
        Assert.Equal("\"draft\"", written.RootElement.GetProperty("status").GetRawText());
        Assert.Equal("\"returned\"", written.RootElement.GetProperty("review").GetRawText());
        Assert.Equal(
            """{"version":1,"doc":{"type":"doc","content":[]}}""",
            written.RootElement.GetProperty("body").GetRawText());
        Assert.Equal(
            ["id", "name", "slug"],
            written.RootElement.GetProperty("categories")[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_post_in_the_list_answers_with_these_field_names()
    {
        var summary = new PostSummary(
            Word,
            Version,
            "Lemon tart",
            "lemon-tart",
            null,
            null,
            null,
            PostStatus.Published,
            null,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            null,
            PostReviewState.Submitted,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch);

        using var written = JsonDocument.Parse(JsonSerializer.Serialize(summary, Wire));

        Assert.Equal(
            [
                "authorId", "authorName", "createdAt", "deletedAt", "excerpt", "firstPublishedAt", "id", "review",
                "reviewChangedAt", "scheduledAt", "slug", "status", "title", "updatedAt", "updatedOn", "version",
            ],
            written.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    private static PostContent New(
        string? title = "Lemon tart",
        string? slug = "lemon-tart",
        string? excerpt = "Sharp and silky.",
        BlockDocumentInput? body = null,
        Guid? authorId = null,
        string? seoTitle = "Lemon tart",
        string? metaDescription = "How to make one.",
        string? canonicalUrl = "https://example.com/lemon-tart/",
        IReadOnlyList<Guid?>? categoryIds = null,
        IReadOnlyList<Guid?>? tagIds = null,
        PostImageInput? featuredImage = null,
        PostImageInput? pinnableImage = null) =>
        new(
            title,
            slug,
            excerpt,
            body ?? Body(),
            authorId,
            seoTitle,
            metaDescription,
            canonicalUrl,
            featuredImage,
            pinnableImage,
            categoryIds,
            tagIds);

    // The cases that send no body at all write it out, since "none" and "the usual one" cannot be the same argument.
    private static PostContent NewWithBody(string json) =>
        New() with { Body = BlockDocumentReaderTests.Input(json) };

    private static PostContent Content() => New();

    private static UpdatePostRequest Save(string? version = null, PostContent? content = null) =>
        new(version ?? Version, content ?? Content());

    private static BlockDocumentInput Body() =>
        BlockDocumentReaderTests.Input("""{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Zest first."}]}]}}""");

    private static Task<Error?> CheckAsync(object request) => request switch
    {
        PostContent content => new PostContentValidator().CheckAsync(content, CancellationToken.None),
        UpdatePostRequest save => new UpdatePostRequestValidator().CheckAsync(save, CancellationToken.None),
        ListPostsQuery list => new ListPostsQueryValidator().CheckAsync(list, CancellationToken.None),
        _ => throw new ArgumentOutOfRangeException(nameof(request), request, "No validator for that request."),
    };
}
