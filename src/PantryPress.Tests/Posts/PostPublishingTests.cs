using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.14 (POST-005, PP-D04): where publishing and taking down move a post, and what a published revision freezes - pure.
// A post is never made live here; the first published date is set once; and the published snapshot holds the words exactly
// as a draft's does, then the filing, the pinned recipes, the photos, and (PP6.1b, format 3) the featured and pinnable
// images, in a fixed form whose hash moves only with them. Format 2 is still read, and its bytes never move.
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

        var images = new PostImages(new PostImage(Guid.NewGuid(), "A slice"), new PostImage(photo, "Pin it"));

        var snapshot = PostPublishing.Snapshot(words, images, [], [], frozen)!;

        Assert.Equal(
            [new PublishedRecipe(second, frozen[1].Revision.Id.Value), new PublishedRecipe(first, frozen[0].Revision.Id.Value)],
            snapshot.Recipes);

        // The body's photos stay the body's: an image of the post's own is frozen beside them, never among them.
        Assert.Equal([photo], snapshot.Media);
        Assert.Same(images, snapshot.Images);
        Assert.Same(words, snapshot.Words);
    }

    [Fact]
    public void A_card_whose_recipe_was_not_frozen_makes_no_snapshot() =>
        Assert.Null(PostPublishing.Snapshot(Words(new RecipeCardBlock(Guid.NewGuid())), PostImages.None, [], [], []));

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
        Assert.Equal(snapshot.Images, back.Images);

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
                snapshot with { Images = PostImages.None },
                snapshot with { Images = snapshot.Images with { Featured = snapshot.Images.Featured! with { Alt = string.Empty } } },
                snapshot with { Images = snapshot.Images with { Featured = null, Pinnable = snapshot.Images.Featured } },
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
        Assert.Throws<NotSupportedException>(() => PostSnapshotJson.Read(4, words.Json));
        Assert.Throws<FormatException>(() => PostSnapshotJson.Read(PostSnapshotJson.FirstPublishedVersion, words.Json));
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

    // The first published format, 2, approved by reading (PP5.14): the words exactly as a draft's format writes them, then
    // the filing, the pinned recipes, and the photos, all ASCII. No longer written (PP6.1b), but every revision published
    // before format 3 holds these bytes, so they are read for ever and never move; edit this by hand, never by re-approving.
    private const string FormatTwoJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"Lemon tart","slug":"lemon-tart","excerpt":"Sharp and silky.","seoTitle":"Lemon tart with a crisp shell","metaDescription":"How to make a sharp, silky lemon tart.","canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Zest first."}]},{"type":"recipeCard","attrs":{"recipeId":"11111111-1111-4111-8111-111111111111"}}]}},"categories":[{"id":"22222222-2222-4222-8222-222222222222","name":"Pies \u0026 tarts","slug":"pies-and-tarts"}],"tags":[{"id":"33333333-3333-4333-8333-333333333333","name":"Summer","slug":"summer"}],"recipes":[{"recipe":"11111111-1111-4111-8111-111111111111","revision":"44444444-4444-4444-8444-444444444444"}],"media":["55555555-5555-4555-8555-555555555555"]}
        """;

    private const string FormatTwoBarestJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"t","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}},"categories":[],"tags":[],"recipes":[],"media":[]}
        """;

    // The published format, 3, approved by reading (PP6.1b): format 2's bytes exactly, then the featured and pinnable images,
    // each its id and the post's words for it, or null. Edit this by hand, never by re-approving.
    private const string GoldenJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"Lemon tart","slug":"lemon-tart","excerpt":"Sharp and silky.","seoTitle":"Lemon tart with a crisp shell","metaDescription":"How to make a sharp, silky lemon tart.","canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Zest first."}]},{"type":"recipeCard","attrs":{"recipeId":"11111111-1111-4111-8111-111111111111"}}]}},"categories":[{"id":"22222222-2222-4222-8222-222222222222","name":"Pies \u0026 tarts","slug":"pies-and-tarts"}],"tags":[{"id":"33333333-3333-4333-8333-333333333333","name":"Summer","slug":"summer"}],"recipes":[{"recipe":"11111111-1111-4111-8111-111111111111","revision":"44444444-4444-4444-8444-444444444444"}],"media":["55555555-5555-4555-8555-555555555555"],"featuredImage":{"mediaId":"66666666-6666-4666-8666-666666666666","alt":"A slice of lemon tart"},"pinnableImage":{"mediaId":"77777777-7777-4777-8777-777777777777","alt":"Lemon tart, caf\u00E9-style \u0026 sharp"}}
        """;

    private const string BarestJson =
        """
        {"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","title":"T","slug":"t","excerpt":null,"seoTitle":null,"metaDescription":null,"canonicalUrl":null,"body":{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}},"categories":[],"tags":[],"recipes":[],"media":[],"featuredImage":null,"pinnableImage":null}
        """;

    private const string NoImages = ",\"featuredImage\":null,\"pinnableImage\":null}";

    [Fact]
    public void A_published_snapshot_is_written_as_its_golden()
    {
        var document = PostSnapshotJson.WritePublished(Golden());

        Assert.Equal(GoldenJson, document.Json);
        Assert.Equal(GoldenHash, Convert.ToHexString(document.Hash));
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

    // Format 2 never moves: its golden's hash is the one PP5.14 approved, and it is still read - as a publish with neither
    // image, which today's format writes as format 2's bytes up to the images.
    [Fact]
    public void Format_two_still_reads_as_a_publish_with_no_images()
    {
        Assert.Equal(
            "0C01D2DFB87B2092B2F79F93C5487F5559DCB392D21A14E8324004D46EF6BD6E",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(FormatTwoJson))));

        foreach (var golden in new[] { FormatTwoJson, FormatTwoBarestJson })
        {
            var read = PostSnapshotJson.ReadPublished(PostSnapshotJson.FirstPublishedVersion, golden);

            Assert.Equal(PostImages.None, read.Images);
            Assert.Equal(golden[..^1] + NoImages, PostSnapshotJson.WritePublished(read).Json);
            Assert.Equal(
                PostSnapshotJson.Write(PostSnapshotJson.Read(PostSnapshotJson.FirstPublishedVersion, golden)).Json,
                PostSnapshotJson.Write(read.Words).Json);
        }

        Assert.Equal(FormatTwoJson, GoldenJson[..GoldenJson.IndexOf(",\"featuredImage\"", StringComparison.Ordinal)] + "}");
        Assert.ThrowsAny<Exception>(() => PostSnapshotJson.ReadPublished(PostSnapshotJson.FirstPublishedVersion, GoldenJson));
        Assert.ThrowsAny<Exception>(() => PostSnapshotJson.ReadPublished(PostSnapshotJson.PublishedVersion, FormatTwoJson));
    }

    // A post published before format 3 and published again unchanged is a repeat, though the bytes differ; a change is not.
    [Fact]
    public void A_revision_in_format_two_is_a_repeat_of_the_same_post_published_again()
    {
        var before = PostSnapshotJson.ReadPublished(PostSnapshotJson.FirstPublishedVersion, FormatTwoJson);
        var same = Golden() with { Images = PostImages.None };

        Assert.True(PostPublishing.IsRepeat(before, PostSnapshotJson.WritePublished(same)));
        Assert.False(PostPublishing.IsRepeat(before, PostSnapshotJson.WritePublished(Golden())));
        Assert.False(PostPublishing.IsRepeat(before, PostSnapshotJson.WritePublished(same with { Tags = [] })));
    }

    // Read as strictly as it was written: anything this writer did not make throws rather than be read as a publish.
    [Theory]
    [InlineData("\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "\"media\":\"55555555-5555-4555-8555-555555555555\"")]
    [InlineData(",\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "")]
    [InlineData("\"media\":[\"55555555-5555-4555-8555-555555555555\"]", "\"media\":[],\"extra\":[]")]
    [InlineData(",\"revision\":\"44444444-4444-4444-8444-444444444444\"", "")]
    [InlineData("\"id\":\"33333333-3333-4333-8333-333333333333\"", "\"id\":\"not-an-id\"")]
    [InlineData("\"tags\":[", "\"tags\":{\"x\":")]
    [InlineData(",\"alt\":\"A slice of lemon tart\"", "")]
    [InlineData("\"alt\":\"A slice of lemon tart\"", "\"alt\":null")]
    [InlineData("\"alt\":\"A slice of lemon tart\"", "\"alt\":\"A slice of lemon tart\",\"credit\":\"Me\"")]
    [InlineData("\"mediaId\":\"66666666-6666-4666-8666-666666666666\"", "\"mediaId\":\"not-an-id\"")]
    [InlineData("{\"mediaId\":\"77777777-7777-4777-8777-777777777777\"", "{\"alt\":\"x\",\"mediaId\":\"77777777-7777-4777-8777-777777777777\"")]
    [InlineData(",\"pinnableImage\":{", ",\"pinnableImage\":[{")]
    public void A_malformed_published_snapshot_is_refused(string find, string replace)
    {
        var malformed = GoldenJson.Replace(find, replace, StringComparison.Ordinal);

        Assert.NotEqual(GoldenJson, malformed);
        Assert.ThrowsAny<Exception>(() => PostSnapshotJson.ReadPublished(PostSnapshotJson.PublishedVersion, malformed));
    }

    // Reading the format-3 golden's SHA-256 is part of approving it: the hash a repeat is decided by.
    private const string GoldenHash = "B95752335C39B3AB10F780B985040EE473D38474D62EFA790CFEF4D74B817642";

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
        [Guid.Parse("55555555-5555-4555-8555-555555555555")],
        new PostImages(
            new PostImage(Guid.Parse("66666666-6666-4666-8666-666666666666"), "A slice of lemon tart"),
            new PostImage(Guid.Parse("77777777-7777-4777-8777-777777777777"), "Lemon tart, café-style & sharp")));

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
        [],
        PostImages.None);

    private static PostSnapshot Words(params Block[] blocks) =>
        new(new PostId(Guid.NewGuid()), "Lemon tart", "lemon-tart", null, null, null, null, new BlockDocument(blocks));

    private static PublishedPostSnapshot Sample(PublishedPostSnapshot? like = null) => like is not null
        ? like with { }
        : new PublishedPostSnapshot(
            Words(new ParagraphBlock([new TextRun("Zest first, café-style.", null, false, false)]), new RecipeCardBlock(Guid.NewGuid())),
            [new PostTermRef(Guid.NewGuid(), "Pies & tarts", "pies-and-tarts")],
            [new PostTermRef(Guid.NewGuid(), "Summer", "summer")],
            [new PublishedRecipe(Guid.NewGuid(), Guid.NewGuid())],
            [Guid.NewGuid(), Guid.NewGuid()],
            new PostImages(new PostImage(Guid.NewGuid(), "A slice, café-style"), new PostImage(Guid.NewGuid(), string.Empty)));

    private static RecipePublishedForPost Frozen(Guid recipe) =>
        new(
            new RecipeRevisionCreated(new RecipeRevisionId(Guid.NewGuid()), 1, RecipeRevisionKind.Published, Created: true),
            new RecipeReadiness(new RecipeId(recipe), "Lemon tart", [], 0, Archived: false));
}
