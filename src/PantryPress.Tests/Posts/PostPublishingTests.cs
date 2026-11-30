using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.14 (POST-005, PP-D04): where publishing and taking down move a post, and what a published revision freezes - pure.
// A post is never made live here; the first published date is set once; and the published snapshot holds the words exactly
// as a draft's does, then the filing, the pinned recipes, and the photos, in a fixed form whose hash moves only with them.
public sealed class PostPublishingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PostStatus.Draft, PostStatus.Publishing)]
    [InlineData(PostStatus.Scheduled, PostStatus.Publishing)]
    [InlineData(PostStatus.Unpublished, PostStatus.Publishing)]
    [InlineData(PostStatus.Publishing, PostStatus.Publishing)]
    [InlineData(PostStatus.Published, PostStatus.Published)]
    public void A_publish_never_makes_a_post_live_by_itself(PostStatus before, PostStatus after) =>
        Assert.Equal(after, PostPublishing.AfterPublish(before));

    [Fact]
    public void Every_status_has_an_answer() =>
        Assert.All(Enum.GetValues<PostStatus>(), s => PostPublishing.AfterPublish(s));

    [Theory]
    [InlineData(PostStatus.Draft, false)]
    [InlineData(PostStatus.Scheduled, false)]
    [InlineData(PostStatus.Unpublished, false)]
    [InlineData(PostStatus.Publishing, true)]
    [InlineData(PostStatus.Published, true)]
    public void Only_a_post_readers_see_or_are_about_to_can_be_taken_down(PostStatus status, bool can) =>
        Assert.Equal(can, PostPublishing.CanUnpublish(status));

    [Fact]
    public void The_first_published_date_is_set_once_and_a_later_time_is_cleared()
    {
        var post = PostRows.NewDraft();
        post.Status = PostStatus.Scheduled;
        post.ScheduledAt = Now.AddDays(3);

        PostPublishing.Publish(post, Now, material: false);
        PostPublishing.Unpublish(post);
        PostPublishing.Publish(post, Now.AddDays(1), material: false);

        Assert.Equal((PostStatus.Publishing, (DateTimeOffset?)null, (DateTimeOffset?)Now), (post.Status, post.ScheduledAt, post.FirstPublishedAt));
        Assert.Equal(PostRows.Created, post.UpdatedAt);
        Assert.Null(post.UpdatedOn);
    }

    [Fact]
    public void The_snapshot_pins_each_cards_frozen_recipe_in_reading_order_with_the_photos()
    {
        var (first, second, photo) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var words = Words(new RecipeCardBlock(second), new ImageBlock(new BlockImage(photo, "A slice")), new RecipeCardBlock(first));
        var frozen = new[] { Frozen(first), Frozen(second) };

        var snapshot = PostPublishing.Snapshot(words, [], [], frozen)!;

        Assert.Equal(
            [new PublishedRecipe(second, frozen[1].Revision.Id.Value), new PublishedRecipe(first, frozen[0].Revision.Id.Value)],
            snapshot.Recipes);
        Assert.Equal([photo], snapshot.Media);
        Assert.Same(words, snapshot.Words);
    }

    [Fact]
    public void A_card_whose_recipe_was_not_frozen_makes_no_snapshot() =>
        Assert.Null(PostPublishing.Snapshot(Words(new RecipeCardBlock(Guid.NewGuid())), [], [], []));

    [Fact]
    public void A_published_snapshot_reads_back_exactly_and_its_words_read_as_a_drafts()
    {
        var snapshot = Sample();

        var document = PostSnapshotJson.WritePublished(snapshot);
        var back = PostSnapshotJson.ReadPublished(PostSnapshotJson.PublishedVersion, document.Json);

        Assert.Equal(snapshot.Words, back.Words with { Body = snapshot.Words.Body });
        Assert.Equal(BlockDocumentJson.Write(snapshot.Words.Body), BlockDocumentJson.Write(back.Words.Body));
        Assert.Equal(snapshot.Categories, back.Categories);
        Assert.Equal(snapshot.Tags, back.Tags);
        Assert.Equal(snapshot.Recipes, back.Recipes);
        Assert.Equal(snapshot.Media, back.Media);

        // History, comparison, and restore read a published revision's words as they read a draft's.
        var words = PostSnapshotJson.Read(PostSnapshotJson.PublishedVersion, document.Json);
        Assert.Equal(PostSnapshotJson.Write(snapshot.Words).Json, PostSnapshotJson.Write(words).Json);

        // And the words are written first, byte for byte as a draft writes them.
        var draft = PostSnapshotJson.Write(snapshot.Words).Json;
        Assert.StartsWith(draft[..^1], document.Json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_publish_makes_the_same_bytes_and_any_change_moves_the_hash()
    {
        var snapshot = Sample();
        var document = PostSnapshotJson.WritePublished(snapshot);

        Assert.Equal(document.Json, PostSnapshotJson.WritePublished(Sample(snapshot)).Json);
        Assert.Equal(document.Hash, PostSnapshotJson.WritePublished(Sample(snapshot)).Hash);
        Assert.All(
            new[]
            {
                snapshot with { Words = snapshot.Words with { Title = "Plum tart" } },
                snapshot with { Categories = [] },
                snapshot with { Tags = [.. snapshot.Tags, new PostTermRef(Guid.NewGuid(), "Easy", "easy")] },
                snapshot with { Recipes = [new PublishedRecipe(snapshot.Recipes[0].RecipeId, Guid.NewGuid())] },
                snapshot with { Media = [] },
            },
            changed => Assert.NotEqual(document.Hash, PostSnapshotJson.WritePublished(changed).Hash));
    }

    // A draft's format is still read as it always was, and a draft is never read as a publish of nothing.
    [Fact]
    public void A_drafts_format_still_reads_and_is_never_a_published_snapshot()
    {
        var words = PostSnapshotJson.Write(Sample().Words);

        Assert.Equal("Lemon tart", PostSnapshotJson.Read(PostSnapshotJson.CurrentVersion, words.Json).Title);
        Assert.Throws<NotSupportedException>(() => PostSnapshotJson.ReadPublished(PostSnapshotJson.CurrentVersion, words.Json));
        Assert.Throws<NotSupportedException>(() => PostSnapshotJson.Read(3, words.Json));
        Assert.Throws<FormatException>(() => PostSnapshotJson.Read(PostSnapshotJson.PublishedVersion, words.Json));
    }

    [Fact]
    public void A_published_revision_is_written_in_the_published_format()
    {
        var document = PostSnapshotJson.WritePublished(Sample());

        var revision = PostRevisionRules.NewPublishedRevision(new PostRevisionId(Guid.NewGuid()), new PostId(Guid.NewGuid()), 3, document, Now);

        Assert.Equal(
            (PostRevisionKind.Published, PostSnapshotJson.PublishedVersion, document.Json, 3),
            (revision.Kind, revision.SnapshotVersion, revision.Snapshot, revision.Number));
    }

    // The published format, approved by reading (PP5.14): the words exactly as a draft's format writes them, then the
    // filing, the pinned recipes, and the photos, all ASCII. Page data is built from these bytes and a repeat is decided by
    // their hash, so they never move without a new format; edit this by hand, never by re-approving.
    private const string GoldenJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"Lemon tart","slug":"lemon-tart","excerpt":"Sharp and silky.","seoTitle":"Lemon tart with a crisp shell","metaDescription":"How to make a sharp, silky lemon tart.","canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Zest first."}]},{"type":"recipeCard","attrs":{"recipeId":"11111111-1111-4111-8111-111111111111"}}]}},"categories":[{"id":"22222222-2222-4222-8222-222222222222","name":"Pies \u0026 tarts","slug":"pies-and-tarts"}],"tags":[{"id":"33333333-3333-4333-8333-333333333333","name":"Summer","slug":"summer"}],"recipes":[{"recipe":"11111111-1111-4111-8111-111111111111","revision":"44444444-4444-4444-8444-444444444444"}],"media":["55555555-5555-4555-8555-555555555555"]}
        """;

    private const string BarestJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"t","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}},"categories":[],"tags":[],"recipes":[],"media":[]}
        """;

    [Fact]
    public void A_published_snapshot_is_written_as_its_golden()
    {
        var document = PostSnapshotJson.WritePublished(Golden());

        Assert.Equal(GoldenJson, document.Json);
        Assert.Equal("0C01D2DFB87B2092B2F79F93C5487F5559DCB392D21A14E8324004D46EF6BD6E", Convert.ToHexString(document.Hash));
        Assert.Equal(BarestJson, PostSnapshotJson.WritePublished(Barest()).Json);
    }

    [Fact]
    public void A_published_golden_reads_back_to_the_same_bytes()
    {
        foreach (var golden in new[] { GoldenJson, BarestJson })
        {
            var read = PostSnapshotJson.ReadPublished(PostSnapshotJson.PublishedVersion, golden);
            Assert.Equal(golden, PostSnapshotJson.WritePublished(read).Json);
        }
    }

    // Read as strictly as it was written: anything this writer did not make throws rather than be read as a publish.
    [Theory]
    [InlineData("\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "\"media\":\"55555555-5555-4555-8555-555555555555\"")]
    [InlineData(",\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "")]
    [InlineData("\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "\"media\":[],\"extra\":[]")]
    [InlineData(",\"revision\":\"44444444-4444-4444-8444-444444444444\"", "")]
    [InlineData("\"id\":\"33333333-3333-4333-8333-333333333333\"", "\"id\":\"not-an-id\"")]
    [InlineData("\"tags\":[", "\"tags\":{\"x\":")]
    public void A_malformed_published_snapshot_is_refused(string find, string replace)
    {
        var malformed = GoldenJson.Replace(find, replace, StringComparison.Ordinal);

        Assert.NotEqual(GoldenJson, malformed);
        Assert.ThrowsAny<Exception>(() => PostSnapshotJson.ReadPublished(PostSnapshotJson.PublishedVersion, malformed));
    }

    /// <summary>A published snapshot with every list filled and fixed ids, for the golden.</summary>
    internal static PublishedPostSnapshot Golden() => new(
        new PostSnapshot(
            new PostId(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7")),
            "Lemon tart",
            "lemon-tart",
            "Sharp and silky.",
            "Lemon tart with a crisp shell",
            "How to make a sharp, silky lemon tart.",
            null,
            new BlockDocument([new ParagraphBlock([new TextRun("Zest first.", null, false, false)]), new RecipeCardBlock(Guid.Parse("11111111-1111-4111-8111-111111111111"))])),
        [new PostTermRef(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Pies & tarts", "pies-and-tarts")],
        [new PostTermRef(Guid.Parse("33333333-3333-4333-8333-333333333333"), "Summer", "summer")],
        [new PublishedRecipe(Guid.Parse("11111111-1111-4111-8111-111111111111"), Guid.Parse("44444444-4444-4444-8444-444444444444"))],
        [Guid.Parse("55555555-5555-4555-8555-555555555555")]);

    /// <summary>The barest published snapshot: a title, an address, the empty body, and every list empty.</summary>
    internal static PublishedPostSnapshot Barest() => new(
        new PostSnapshot(
            new PostId(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7")),
            "T",
            "t",
            null,
            null,
            null,
            null,
            new BlockDocument([new ParagraphBlock([])])),
        [],
        [],
        [],
        []);

    private static PostSnapshot Words(params Block[] blocks) =>
        new(new PostId(Guid.NewGuid()), "Lemon tart", "lemon-tart", null, null, null, null, new BlockDocument(blocks));

    private static PublishedPostSnapshot Sample(PublishedPostSnapshot? like = null) => like is not null
        ? like with { }
        : new PublishedPostSnapshot(
            Words(new ParagraphBlock([new TextRun("Zest first, café-style.", null, false, false)]), new RecipeCardBlock(Guid.NewGuid())),
            [new PostTermRef(Guid.NewGuid(), "Pies & tarts", "pies-and-tarts")],
            [new PostTermRef(Guid.NewGuid(), "Summer", "summer")],
            [new PublishedRecipe(Guid.NewGuid(), Guid.NewGuid())],
            [Guid.NewGuid(), Guid.NewGuid()]);

    private static RecipePublishedForPost Frozen(Guid recipe) =>
        new(
            new RecipeRevisionCreated(new RecipeRevisionId(Guid.NewGuid()), 1, RecipeRevisionKind.Published, Created: true),
            new RecipeReadiness(new RecipeId(recipe), "Lemon tart", [], 0, Archived: false));
}
