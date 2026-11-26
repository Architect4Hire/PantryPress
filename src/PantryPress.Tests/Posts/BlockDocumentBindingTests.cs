using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Business;
using static PantryPress.Domain.Modules.Posts.Business.BlockDocumentReader;
using static PantryPress.Tests.Posts.BlockDocumentReaderTests;

namespace PantryPress.Tests.Posts;

// PP5.2: what the API's model binder settles before the reader runs, read with ApiService's own JSON options. A value of the
// wrong JSON kind is the binder's 400; a key's case, order, white space, and a key given twice are the binder's too, and
// harmless, because what is stored is always the writer's canonical form of what the reader checked. A broken character
// inside an attribute reaches the reader as raw JSON, and is refused at its path - never a server error.
public sealed class BlockDocumentBindingTests
{
    /// <summary>Puts half of a surrogate pair, as a JSON escape built at run time, where the case says LONE.</summary>
    private static string Lone(string json) => json.Replace("LONE", Escape(0xD83C), StringComparison.Ordinal);

    public static TheoryData<string, string, string> BrokenAttributes => new()
    {
        { Doc($$$"""{"type":"image","attrs":{"mediaId":"{{{Id1}}}","alt":"Pie LONE"}}"""), "doc.content[0].attrs.alt", AltBroken },
        { Doc(P("""{"type":"text","marks":[{"type":"link","attrs":{"href":"https://example.com/LONE"}}],"text":"x"}""")), "doc.content[0].content[0].marks[0].attrs.href", Broken },
        { Doc($$$"""{"type":"callout","attrs":{"kind":"tipLONE"},"content":[{{{Para}}}]}"""), "doc.content[0].attrs.kind", NotOurs },
        { Doc("""{"type":"video","attrs":{"provider":"LONE","videoId":"dQw4w9WgXcQ"}}"""), "doc.content[0].attrs.provider", BadVideo },
        { Doc("""{"type":"video","attrs":{"provider":"youtube","videoId":"LONE"}}"""), "doc.content[0].attrs.videoId", BadVideo },
        { Doc("""{"type":"image","attrs":{"mediaId":"LONE","alt":""}}"""), "doc.content[0].attrs.mediaId", NotOurs },
        { Doc("""{"type":"recipeCard","attrs":{"recipeId":"LONE"}}"""), "doc.content[0].attrs.recipeId", NotOurs },
        { Doc($$$"""{"type":"gallery","attrs":{"images":[{"mediaId":"{{{Id1}}}","alt":"LONE"},{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0].alt", AltBroken },
        { Doc($$$"""{"type":"gallery","attrs":{"images":[{"LONE":"x","mediaId":"{{{Id1}}}","alt":""},{"mediaId":"{{{Id2}}}","alt":""}]}}"""), "doc.content[0].attrs.images[0]", Broken },
    };

    [Theory]
    [MemberData(nameof(BrokenAttributes))]
    public void Half_a_surrogate_pair_in_an_attribute_is_refused_at_its_path_never_a_server_error(string json, string path, string message)
    {
        var (document, failures) = Read(Lone(json));

        Assert.Null(document);
        Assert.Equal([(path, message)], failures);
    }

    // The 20 lists nest the JSON 80 levels deep, past the reader's 64.
    public static TheoryData<string> BinderRefusals => new()
    {
        Doc("""{"type":5}"""),
        Doc("""{"type":"paragraph","content":{}}"""),
        Doc(P("""{"type":"text","marks":"bold","text":"x"}""")),
        Doc("""{"type":"heading","attrs":[2]}"""),
        Doc(P("""{"type":"text","text":5}""")),
        Doc("""{"type":"paragraph","content":["x"]}"""),
        """{"version":true,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""",
        """{"version":"1","doc":{"type":"doc","content":[{"type":"paragraph"}]}}""",
        """{"version":1.5,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""",
        """{"version":1,"doc":"<p>Hi</p>"}""",
        Doc(Empty) + " and more",
        Lone(Doc(P("""{"type":"text","text":"Pie LONE"}"""))),
        Lone(Doc("""{"type":"heading","attrs":{"LONE":2}}""")),
        Lone(Doc("""{"type":"paragraph","LONE":1}""")),
        Lone("""{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]},"LONE":1}"""),
        Doc(Enumerable.Range(0, 20).Aggregate(Bullet(), (inner, _) => Bullet(inner))),
    };

    [Theory]
    [MemberData(nameof(BinderRefusals))]
    public void A_value_of_the_wrong_kind_never_reaches_the_reader(string json) =>
        Assert.ThrowsAny<JsonException>(() => Input(json));

    [Fact]
    public void A_keys_case_order_and_white_space_are_the_binders_and_the_stored_form_is_canonical()
    {
        const string lenient = """ { "Doc" : { "Content" : [ { "TEXT" : null, "Type" : "paragraph" } ], "TYPE" : "doc" }, "VERSION" : 1 } """;

        var (document, failures) = Read(lenient);

        Assert.Empty(failures);
        Assert.Equal(Doc(Empty), BlockDocumentJson.Write(document!));
    }

    [Fact]
    public void A_key_given_twice_keeps_the_last_and_the_last_is_what_is_checked_and_stored()
    {
        const string attrs = """{"type":"text","marks":[{"type":"link","attrs":{"href":"FIRST","href":"LAST"}}],"text":"x"}""";
        string Twice(string first, string last) =>
            Doc(P(attrs.Replace("FIRST", first, StringComparison.Ordinal).Replace("LAST", last, StringComparison.Ordinal)));

        Assert.Equal(
            [("doc.content[0].content[0].marks[0].attrs.href", BadLink)],
            Read(Twice("https://ok.example/", "javascript:alert(1)")).Failures);

        var (document, failures) = Read(Twice("javascript:alert(1)", "https://ok.example/"));
        Assert.Empty(failures);
        Assert.Equal(Doc(P(Run("x", Link("https://ok.example/")))), BlockDocumentJson.Write(document!));

        var (paragraph, none) = Read(Doc("""{"type":"iframe","type":"paragraph"}"""));
        Assert.Empty(none);
        Assert.Equal(Doc(Empty), BlockDocumentJson.Write(paragraph!));
    }
}
