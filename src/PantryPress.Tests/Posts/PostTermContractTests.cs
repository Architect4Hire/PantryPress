using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Tests.Posts;

// PP5.5: every rule a request for a category or a tag is held to, by the field it is reported against and the words a
// blogger reads - the messages are the contract the admin app shows, so each is pinned here rather than inferred from a
// refusal. The routes' own declared answers are PostTermsApiContractTests'.
public sealed class PostTermContractTests
{
    private static readonly string Version = PostVersion.Write([1, 2, 3, 4, 5, 6, 7, 8]);

    public static TheoryData<object, string, string> Refusals => new()
    {
        // A name: written, short enough, and on one line.
        { New(name: null), "name", PostTermMessages.NameRequired },
        { New(name: ""), "name", PostTermMessages.NameRequired },
        { New(name: "   "), "name", PostTermMessages.NameRequired },
        { New(name: new string('x', PostTermLimits.MaxNameLength + 1)), "name", PostTermMessages.NameTooLong },
        { New(name: "Two\nlines"), "name", PostTermMessages.Unreadable },
        { New(name: "Bell\u0007"), "name", PostTermMessages.Unreadable },
        { New(name: "Half \ud83c a pair"), "name", PostTermMessages.Unreadable },

        // An address, when the caller chose one.
        { New(slug: ""), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: "Desserts"), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: "des serts"), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: "-desserts"), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: "des--serts"), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: "crème"), "slug", PostTermSlugs.InvalidMessage },
        { New(slug: new string('a', PostTermLimits.MaxSlugLength + 1)), "slug", PostTermSlugs.InvalidMessage },

        // An archive's opening text, when there is one.
        { New(description: ""), "description", PostTermMessages.DescriptionBlank },
        { New(description: "  "), "description", PostTermMessages.DescriptionBlank },
        { New(description: new string('x', PostTermLimits.MaxDescriptionLength + 1)), "description", PostTermMessages.DescriptionTooLong },
        { New(description: "Two\nlines"), "description", PostTermMessages.Unreadable },

        // A change: the same rules, and the version the caller read.
        { new UpdatePostTermRequest(null, "Desserts", "desserts", null), "version", PostTermMessages.Reload },
        { Change(version: ""), "version", PostTermMessages.Reload },
        { Change(version: "AQIDBAUGBwg"), "version", PostTermMessages.Reload },
        { Change(version: "AQIDBAUGBw=="), "version", PostTermMessages.Reload },
        { Change(name: null), "name", PostTermMessages.NameRequired },
        { Change(name: new string('x', PostTermLimits.MaxNameLength + 1)), "name", PostTermMessages.NameTooLong },
        { Change(slug: "Desserts"), "slug", PostTermSlugs.InvalidMessage },
        { Change(description: "\t\u0000"), "description", PostTermMessages.Unreadable },

        // A page of either list.
        { new ListPostTermsRequest(0, null), "limit", PostTermMessages.PageSize },
        { new ListPostTermsRequest(-1, null), "limit", PostTermMessages.PageSize },
        { new ListPostTermsRequest(PostTermLimits.MaxPageSize + 1, null), "limit", PostTermMessages.PageSize },
        { new ListPostTermsRequest(null, ""), "cursor", PostTermMessages.StartAgain },
        { new ListPostTermsRequest(null, "not-a-cursor"), "cursor", PostTermMessages.StartAgain },

        // An add from the starter offer.
        { new AddSuggestedCategoriesRequest(null), "slugs", PostTermMessages.ChooseACategory },
        { new AddSuggestedCategoriesRequest([]), "slugs", PostTermMessages.ChooseACategory },
        { new AddSuggestedCategoriesRequest([null]), "slugs", PostTermMessages.ChooseFromTheList },
        { new AddSuggestedCategoriesRequest(["Dessert"]), "slugs", PostTermMessages.ChooseFromTheList },
        { new AddSuggestedCategoriesRequest(["not an address"]), "slugs", PostTermMessages.ChooseFromTheList },
        { new AddSuggestedCategoriesRequest(["spring", "spring"]), "slugs", PostTermMessages.ChooseEachOnce },
        {
            new AddSuggestedCategoriesRequest([.. Enumerable.Range(0, PostTermLimits.MaxSuggestionsAtOnce + 1).Select(i => $"shelf-{i}")]),
            "slugs",
            PostTermMessages.TooManyCategories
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
        New(description: null),
        New(name: " A name with spaces at both ends "),
        New(name: "Tab\there"),
        New(name: new string('x', PostTermLimits.MaxNameLength)),
        New(slug: new string('a', PostTermLimits.MaxSlugLength)),
        New(description: new string('x', PostTermLimits.MaxDescriptionLength)),
        Change(),
        Change(slug: null),
        Change(description: null),
        new ListPostTermsRequest(null, null),
        new ListPostTermsRequest(1, null),
        new ListPostTermsRequest(PostTermLimits.MaxPageSize, null),
        new AddSuggestedCategoriesRequest(["spring"]),
        new AddSuggestedCategoriesRequest(["spring", "summer"]),
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public async Task What_the_rules_allow_is_accepted(object request) => Assert.Null(await CheckAsync(request));

    // A cursor this list gave is read back; one it did not is refused by the rule, never by a throw.
    [Fact]
    public async Task A_cursor_this_list_gave_is_accepted()
    {
        var cursor = PostTermCursor.After(new PostTermPosition("Desserts", new PostTermId(Guid.NewGuid())));

        Assert.Null(await CheckAsync(new ListPostTermsRequest(null, cursor)));
    }

    [Fact]
    public async Task An_empty_request_is_refused_at_no_field()
    {
        var error = await new CreatePostTermRequestValidator().CheckAsync(null, CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal([""], error.Fields.Keys);
    }

    // The messages name the limits they hold to, so a limit cannot move without its words moving with it.
    [Fact]
    public void Every_message_names_its_own_limit()
    {
        Assert.Contains(PostTermLimits.MaxNameLength.ToString(), PostTermMessages.NameTooLong, StringComparison.Ordinal);
        Assert.Contains("500", PostTermMessages.DescriptionTooLong, StringComparison.Ordinal);
        Assert.Contains(PostTermLimits.MaxPageSize.ToString(), PostTermMessages.PageSize, StringComparison.Ordinal);
        Assert.Contains(PostTermLimits.MaxSlugLength.ToString(), PostTermSlugs.InvalidMessage, StringComparison.Ordinal);
        Assert.Contains(
            PostTermLimits.MaxSuggestionsAtOnce.ToString(),
            PostTermMessages.TooManyCategories,
            StringComparison.Ordinal);
    }

    private static CreatePostTermRequest New(
        string? name = "Desserts",
        string? slug = "desserts",
        string? description = "Sweet things.") =>
        new(name, slug, description);

    // A change with a readable version unless the case gives its own; the missing-version cases are written out in full,
    // since "none" and "not given here" cannot be the same argument.
    private static UpdatePostTermRequest Change(
        string? version = null,
        string? name = "Desserts",
        string? slug = "desserts",
        string? description = "Sweet things.") =>
        new(version ?? Version, name, slug, description);

    private static Task<Error?> CheckAsync(object request) => request switch
    {
        CreatePostTermRequest create => new CreatePostTermRequestValidator().CheckAsync(create, CancellationToken.None),
        UpdatePostTermRequest change => new UpdatePostTermRequestValidator().CheckAsync(change, CancellationToken.None),
        ListPostTermsRequest list => new ListPostTermsRequestValidator().CheckAsync(list, CancellationToken.None),
        AddSuggestedCategoriesRequest add => new AddSuggestedCategoriesRequestValidator().CheckAsync(add, CancellationToken.None),
        _ => throw new ArgumentOutOfRangeException(nameof(request), request, "No validator for that request."),
    };
}
