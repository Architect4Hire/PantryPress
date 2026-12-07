using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Recipes;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP6.1a (POST-002, MED-001; Template D): the photos a post names, through the facades against the migrated database. A save
// and a restore refuse a photo they add that the blog may not use, at the photo's own place and with one sentence whatever is
// wrong with it, and write nothing; a photo the post already names never stops a save; and the readiness check, a publish, an
// approval, a schedule, a submission, and a schedule's time come all refuse a post that names one, the publish asking again
// under the post's lock. The other site is PostPhotosTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostPhotosFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    // 07:00 in Chicago on 1 December 2026 (CST, UTC-6).
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private readonly List<bool> _inTransaction = [];
    private TwoSiteHarness _harness = null!;

    public static TheoryData<string> Unusable => ["unknown", .. Enum.GetNames<MediaStatus>().Where(s => s != nameof(MediaStatus.Ready))];

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, domainServices: Services);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // ---- Saves ----

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_new_post_naming_a_photo_the_blog_may_not_use_is_refused_at_each_place_and_nothing_is_written(string which)
    {
        var world = await SeedAsync("pph-new");
        var good = await PhotoAsync(world.A, MediaStatus.Ready);
        var bad = await UnusableAsync(world.A, which);

        var refused = await CreateAsync(
            world.A,
            Input(BlockDocumentReaderTests.Image(bad), BlockDocumentReaderTests.Image(good), BlockDocumentReaderTests.Gallery(good, bad)));

        AssertRefusedAt(refused.Error, "body.doc.content[0].attrs.mediaId", "body.doc.content[2].attrs.images[1].mediaId");
        Assert.Equal(0, await CountAsync<Post>(world.A));
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    [Fact]
    public async Task A_new_post_naming_the_blogs_own_ready_photos_is_saved()
    {
        var world = await SeedAsync("pph-own");
        var (first, second) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));

        var made = Succeeded(await CreateAsync(
            world.A,
            Input(BlockDocumentReaderTests.Image(first), BlockDocumentReaderTests.Gallery(first, second))));

        Assert.Equal([Guid.Parse(first), Guid.Parse(second)], await NamedAsync(world.A, new PostId(made.Id)));
    }

    // Beside what else is wrong, each told at its own place: a card and a photo are asked of two modules, in one answer.
    [Fact]
    public async Task A_photo_and_a_recipe_card_are_refused_together()
    {
        var world = await SeedAsync("pph-both");
        var bad = Guid.NewGuid().ToString("D");
        var card = BlockDocumentReaderTests.Card(Guid.NewGuid().ToString("D"));

        var created = await CreateAsync(world.A, Input(BlockDocumentReaderTests.Image(bad), card));
        var post = await PostAsync(world.A);
        var planted = await PlantAsync(world.A, post, new BlockDocument([Image(bad), new RecipeCardBlock(Guid.NewGuid())]));
        var restored = await RestoreAsync(world.A, post.Id, planted);

        foreach (var error in new[] { created.Error, restored.Error })
        {
            Assert.Equal(
                ["body.doc.content[0].attrs.mediaId", "body.doc.content[1].attrs.recipeId"],
                error!.Fields.Keys.Order(StringComparer.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_save_that_adds_a_photo_the_blog_may_not_use_is_refused_and_leaves_the_post_as_it_was(string which)
    {
        var world = await SeedAsync("pph-add");
        var good = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(good));
        var bad = await UnusableAsync(world.A, which);

        var refused = await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(good), BlockDocumentReaderTests.Image(bad)));

        AssertRefusedAt(refused.Error, "content.body.doc.content[1].attrs.mediaId");
        Assert.Equal(post.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // A photo refused after the post named it - or an id saved before anything checked - never stops a save of the rest: it
    // may be kept, moved, put in a gallery, and taken out. Once out it is one this blog may not use, and stays out.
    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_photo_the_post_already_names_never_stops_a_save(string which)
    {
        var world = await SeedAsync("pph-kept");
        var bad = await UnusableAsync(world.A, which);
        var good = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(bad));

        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para, BlockDocumentReaderTests.Image(bad))));
        post = await RowAsync(world.A, post.Id);
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Gallery(good, bad))));
        post = await RowAsync(world.A, post.Id);
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(good))));
        post = await RowAsync(world.A, post.Id);

        AssertRefusedAt(
            (await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(bad)))).Error,
            "content.body.doc.content[0].attrs.mediaId");
        Assert.Equal(post.Version, (await RowAsync(world.A, post.Id)).Version);
    }

    // What one post names says nothing about another: it is the post being saved that already names it, or not.
    [Fact]
    public async Task A_photo_another_post_names_is_still_refused_here()
    {
        var world = await SeedAsync("pph-others");
        var bad = await UnusableAsync(world.A, nameof(MediaStatus.Rejected));
        await PostAsync(world.A, Image(bad), slug: "theirs");
        var ours = await PostAsync(world.A, Image(await PhotoAsync(world.A, MediaStatus.Ready)), slug: "ours");

        AssertRefusedAt(
            (await UpdateAsync(world.A, ours, Input(BlockDocumentReaderTests.Image(bad)))).Error,
            "content.body.doc.content[0].attrs.mediaId");
    }

    // A body with no photo asks Media nothing, saved or published, and neither does a save that adds none.
    [Fact]
    public async Task Media_is_asked_only_about_a_body_that_names_photos()
    {
        var asked = new AskedMedia();
        await using var counting = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            Services(services);
            services.AddSingleton<IMediaReferences>(asked);
        });
        var world = await SeedAsync("pph-asked");
        var plain = await PostAsync(world.A, slug: "plain");
        var bad = Guid.NewGuid().ToString("D");
        var kept = await PostAsync(world.A, Image(bad), slug: "kept");

        await using (var scope = counting.In(world.A.Id))
        {
            var posts = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
            Succeeded(await posts.CreateAsync(world.A.Owner, world.A.Slug, PostRows.Content(slug: "made"), default));
            Succeeded(await posts.UpdateAsync(world.A.Owner, world.A.Slug, kept.Id, Request(kept, Input(BlockDocumentReaderTests.Para, BlockDocumentReaderTests.Image(bad))), default));
            Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>().PublishAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(plain.Id, PostVersion.Write(plain.Version)),
                default));
        }

        Assert.Empty(asked.Calls);

        // And one that adds a photo beside one it keeps asks about the one it adds, once.
        var added = Guid.NewGuid().ToString("D");
        var now = await RowAsync(world.A, kept.Id);
        await using (var scope = counting.In(world.A.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IPostsFacade>().UpdateAsync(
                world.A.Owner,
                world.A.Slug,
                kept.Id,
                Request(now, Input(BlockDocumentReaderTests.Image(bad), BlockDocumentReaderTests.Image(added))),
                default);
        }

        Assert.Equal([new MediaAssetId(Guid.Parse(added))], Assert.Single(asked.Calls));
    }

    // ---- Restores ----

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_version_showing_a_photo_the_blog_may_not_use_is_not_restored(string which)
    {
        var world = await SeedAsync("pph-restore");
        var bad = await UnusableAsync(world.A, which);
        var post = await PostAsync(world.A);
        var planted = await PlantAsync(world.A, post, new BlockDocument([Paragraph(), Image(bad)]));

        var refused = await RestoreAsync(world.A, post.Id, planted);

        AssertRefusedAt(refused.Error, "body.doc.content[1].attrs.mediaId");
        Assert.Equal(post.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
    }

    [Fact]
    public async Task A_version_showing_the_blogs_own_photo_or_one_the_post_already_names_is_restored()
    {
        var world = await SeedAsync("pph-restored");
        var good = await PhotoAsync(world.A, MediaStatus.Ready);
        var bad = await UnusableAsync(world.A, nameof(MediaStatus.Rejected));
        var post = await PostAsync(world.A, Image(bad));
        var planted = await PlantAsync(world.A, post, new BlockDocument([Image(good), Image(bad)]));

        Assert.True(Succeeded(await RestoreAsync(world.A, post.Id, planted)).Changed);
        Assert.Equal([Guid.Parse(good), Guid.Parse(bad)], await NamedAsync(world.A, post.Id));
    }

    // Beside one it keeps, only the photo a save or a restore adds is refused.
    [Fact]
    public async Task Only_the_photo_that_is_added_is_refused_beside_one_that_is_kept()
    {
        var world = await SeedAsync("pph-mixed");
        var (kept, added) = (await UnusableAsync(world.A, nameof(MediaStatus.Rejected)), await UnusableAsync(world.A, "unknown"));
        var post = await PostAsync(world.A, Image(kept));
        var planted = await PlantAsync(world.A, post, new BlockDocument([Image(kept), Image(added)]));

        AssertRefusedAt(
            (await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(kept), BlockDocumentReaderTests.Image(added)))).Error,
            "content.body.doc.content[1].attrs.mediaId");
        AssertRefusedAt((await RestoreAsync(world.A, post.Id, planted)).Error, "body.doc.content[1].attrs.mediaId");
    }

    // A published version from before anything checked holds whatever it was published with (PP-D04), and is checked as a
    // draft one is.
    [Fact]
    public async Task A_published_version_showing_a_photo_the_blog_may_not_use_is_not_restored()
    {
        var world = await SeedAsync("pph-old");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        var published = new PostRevisionId(Succeeded(await PublishAsync(_harness, world.A, post)).Revision);
        Succeeded(await UpdateAsync(world.A, await RowAsync(world.A, post.Id), Input(BlockDocumentReaderTests.Para)));
        await RejectAsync(world.A, photo);

        AssertRefusedAt((await RestoreAsync(world.A, post.Id, published)).Error, "body.doc.content[0].attrs.mediaId");
    }

    // A restore that takes a refused photo out is not undone from history: the version it kept shows that photo.
    [Fact]
    public async Task A_restore_that_took_a_refused_photo_out_is_not_undone()
    {
        var world = await SeedAsync("pph-undo");
        var bad = await UnusableAsync(world.A, nameof(MediaStatus.Rejected));
        var post = await PostAsync(world.A, Image(bad));
        var planted = await PlantAsync(world.A, post, new BlockDocument([Paragraph()]));
        var restored = Succeeded(await RestoreAsync(world.A, post.Id, planted));

        AssertRefusedAt(
            (await RestoreAsync(world.A, post.Id, new PostRevisionId(restored.Kept!.Value))).Error,
            "body.doc.content[0].attrs.mediaId");
    }

    // A tab whose copy still names a photo another tab took out hears that the post changed, which it can do something
    // about, never that its photo is wrong; and so does a restore from a stale read.
    [Fact]
    public async Task A_stale_save_or_restore_naming_a_photo_taken_out_since_is_post_changed()
    {
        var world = await SeedAsync("pph-stale");
        var bad = await UnusableAsync(world.A, nameof(MediaStatus.Rejected));
        var post = await PostAsync(world.A, Image(bad));
        var planted = await PlantAsync(world.A, post, new BlockDocument([Paragraph(), Image(bad)]));
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para)));

        Assert.Equal(
            PostErrors.PostChanged,
            (await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para, BlockDocumentReaderTests.Image(bad)))).Error);
        Assert.Equal(PostErrors.PostChanged, (await RestoreAsync(world.A, post.Id, planted, post.Version)).Error);
    }

    // A retry of a save that holds exactly what the post holds still saves nothing and answers 200, photo and all.
    [Fact]
    public async Task A_save_of_exactly_what_the_post_holds_is_safe_to_repeat()
    {
        var world = await SeedAsync("pph-repeat");
        var bad = await UnusableAsync(world.A, nameof(MediaStatus.Rejected));
        var post = await PostAsync(world.A, Image(bad));
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para, BlockDocumentReaderTests.Image(bad))));
        var after = await RowAsync(world.A, post.Id);

        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para, BlockDocumentReaderTests.Image(bad))));

        Assert.Equal(after.Version, (await RowAsync(world.A, post.Id)).Version);
    }

    // Nothing but showing it is refused: a post naming a photo refused since is put in the trash and back.
    [Fact]
    public async Task A_post_naming_a_refused_photo_is_deleted_and_put_back()
    {
        var world = await SeedAsync("pph-trash");
        var post = await PostAsync(world.A, Image(await UnusableAsync(world.A, nameof(MediaStatus.Rejected))));

        await using var scope = _harness.In(world.A.Id);
        var posts = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
        Assert.True((await posts.DeleteAsync(world.A.Owner, world.A.Slug, post.Id, default)).IsSuccess);
        Succeeded(await posts.RestoreAsync(world.A.Owner, world.A.Slug, post.Id, request: null, default));
    }

    // ---- Readiness, publishing, scheduling, reviewing ----

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_post_naming_a_photo_the_blog_may_not_use_is_not_published_scheduled_or_submitted(string which)
    {
        var world = await SeedAsync("pph-ready");
        var bad = await UnusableAsync(world.A, which);
        var recipe = await RecipeAsync(world.A);
        var post = await PostAsync(world.A, new RecipeCardBlock(recipe.Value), Image(bad));

        var readiness = Succeeded(await ReadinessAsync(world.A, post.Id));

        Assert.False(readiness.Ready);
        Assert.Equal(
            (PostReadinessCode.PhotoUnavailable, PostReadinessSeverity.Blocking, PostMessages.UnknownPhoto, "body.doc.content[1].attrs.mediaId"),
            readiness.Items.Where(i => i.Severity == PostReadinessSeverity.Blocking).Select(i => (i.Code, i.Severity, i.Message, i.Path!)).Single());
        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(_harness, world.A, post)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await ScheduleAsync(world.A, post)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await SubmitAsync(world.A, post)).Error);

        // Refused before anything is frozen or moved.
        Assert.Equal(post.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
        Assert.Equal(0, await CountAsync<RecipeRevision>(world.A));
        Assert.Empty(await MessagesAsync(world.A));
    }

    [Fact]
    public async Task A_post_naming_the_blogs_own_ready_photo_is_published_with_it()
    {
        var world = await SeedAsync("pph-published");
        var good = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(good));

        Assert.True(Succeeded(await ReadinessAsync(world.A, post.Id)).Ready);
        Succeeded(await PublishAsync(_harness, world.A, post));

        Assert.Equal([Guid.Parse(good)], (await PublishedAsync(world.A, post.Id)).Media);
    }

    // A photo refused while the post waits for its reviewer: the approval is a publish, and is refused as one.
    [Fact]
    public async Task An_approval_is_refused_once_a_photo_is_refused()
    {
        var world = await SeedAsync("pph-approve");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await SubmitAsync(world.A, post));
        post = await RowAsync(world.A, post.Id);
        await RejectAsync(world.A, photo);

        Assert.Equal(PostErrors.PostNotReady, (await ApproveAsync(_harness, world.A, post.Id)).Error);

        var after = await RowAsync(world.A, post.Id);
        Assert.Equal((PostReviewState.Submitted, PostStatus.Draft), (after.ReviewState, after.Status));
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // A live post keeps showing the revision it was published with; publishing it again, or after it was taken down, is
    // refused until the photo is out.
    [Fact]
    public async Task A_post_taken_down_is_not_published_again_once_its_photo_is_refused()
    {
        var world = await SeedAsync("pph-again");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await PublishAsync(_harness, world.A, post));
        await RejectAsync(world.A, photo);
        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(_harness, world.A, await RowAsync(world.A, post.Id))).Error);
        Assert.Equal(PostStatus.Publishing, (await RowAsync(world.A, post.Id)).Status);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
        Assert.Single(await MessagesAsync(world.A));

        await UnpublishAsync(world.A, post.Id);

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(_harness, world.A, await RowAsync(world.A, post.Id))).Error);
        Assert.Equal(PostStatus.Unpublished, (await RowAsync(world.A, post.Id)).Status);
    }

    // Asked again under the post's lock: a photo refused between the first look and there is never published.
    [Fact]
    public async Task A_photo_refused_between_the_first_look_and_the_lock_is_never_published()
    {
        var world = await SeedAsync("pph-late");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        await using var hooked = await HookedAsync(second: () => RejectAsync(world.A, photo));

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(hooked, world.A, post)).Error);

        // The second look is inside the publish's own transaction, where the post's lock is held; the first is not.
        Assert.Equal([false, true], _inTransaction);
        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(post.Version, after.Version);
        Assert.Equal(PostStatus.Draft, after.Status);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
        Assert.Empty(await MessagesAsync(world.A));
    }

    // Under the lock too for a post taken down and published again unchanged, which writes no revision of its own...
    [Fact]
    public async Task A_post_taken_down_whose_photo_is_refused_before_the_lock_is_not_published_again()
    {
        var world = await SeedAsync("pph-late-again");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await PublishAsync(_harness, world.A, post));
        await UnpublishAsync(world.A, post.Id);
        await using var hooked = await HookedAsync(second: () => RejectAsync(world.A, photo));

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(hooked, world.A, await RowAsync(world.A, post.Id))).Error);

        Assert.Equal(PostStatus.Unpublished, (await RowAsync(world.A, post.Id)).Status);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
        Assert.Equal(2, (await MessagesAsync(world.A)).Count);
    }

    // ...and for an approval.
    [Fact]
    public async Task An_approval_whose_photo_is_refused_before_the_lock_is_refused()
    {
        var world = await SeedAsync("pph-late-approve");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await SubmitAsync(world.A, post));
        await using var hooked = await HookedAsync(second: () => RejectAsync(world.A, photo));

        Assert.Equal(PostErrors.PostNotReady, (await ApproveAsync(hooked, world.A, post.Id)).Error);

        Assert.Equal(PostReviewState.Submitted, (await RowAsync(world.A, post.Id)).ReviewState);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // A schedule sends no version, so a save may land between the first look and the lock: what is judged, and published, is
    // the body as it then stands.
    [Theory]
    [InlineData(MediaStatus.Ready, ScheduledPublishOutcome.Published)]
    [InlineData(MediaStatus.Rejected, ScheduledPublishOutcome.MissedNotReady)]
    public async Task A_schedules_time_come_judges_the_photos_of_a_body_saved_meanwhile(MediaStatus status, ScheduledPublishOutcome outcome)
    {
        var world = await SeedAsync("pph-meanwhile");
        var post = await PostAsync(world.A, Image(await PhotoAsync(world.A, MediaStatus.Ready)));
        Succeeded(await ScheduleAsync(world.A, post));
        var meanwhile = await PhotoAsync(world.A, status);
        await using var hooked = await HookedAsync(
            second: () => Task.CompletedTask,
            afterFirst: () => _harness.ChangeAsync(
                world.A.Id,
                db => db.Set<Post>().Single(p => p.Id == post.Id).SetBody(new BlockDocument([Image(meanwhile)]))));

        await using (var scope = hooked.In(world.A.Id))
        {
            Assert.Equal(
                outcome,
                await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                    .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), default));
        }

        if (outcome == ScheduledPublishOutcome.Published)
        {
            Assert.Equal([Guid.Parse(meanwhile)], (await PublishedAsync(world.A, post.Id)).Media);
        }
    }

    // PP5.16: a photo refused while the post waits for its time is missed, and the post stays set for its passed time.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_schedule_is_missed_once_a_photo_is_refused(bool underTheLock)
    {
        var world = await SeedAsync("pph-due");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await ScheduleAsync(world.A, post));
        post = await RowAsync(world.A, post.Id);
        if (!underTheLock)
        {
            await RejectAsync(world.A, photo);
        }

        await using var hooked = await HookedAsync(second: () => underTheLock ? RejectAsync(world.A, photo) : Task.CompletedTask);
        await using (var scope = hooked.In(world.A.Id))
        {
            Assert.Equal(
                ScheduledPublishOutcome.MissedNotReady,
                await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                    .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), default));
        }

        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(post.Version, after.Version);
        Assert.Equal(PostStatus.Scheduled, after.Status);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    [Fact]
    public async Task A_schedules_time_come_publishes_a_post_with_the_blogs_own_photo()
    {
        var world = await SeedAsync("pph-due-good");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, Image(photo));
        Succeeded(await ScheduleAsync(world.A, post));

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(
            ScheduledPublishOutcome.Published,
            await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), default));
    }

    private static BlockDocumentInput Input(params string[] blocks) => BlockDocumentReaderTests.Input(BlockDocumentReaderTests.Doc(blocks));

    private static ImageBlock Image(string id) => new(new BlockImage(Guid.Parse(id), "A lemon tart"));

    private static ParagraphBlock Paragraph() => new([new TextRun("Zest first.", null, false, false)]);

    private static UpdatePostRequest Request(Post post, BlockDocumentInput body) =>
        new(PostVersion.Write(post.Version), PostRows.Content(slug: post.Slug, body: body, authorId: post.AuthorAccountId!.Value.Value));

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {string.Join(", ", result.Error.Fields?.Keys ?? [])}");
        return result.Value;
    }

    private static void AssertRefusedAt(Error? error, params string[] paths)
    {
        Assert.Equal("validation-failed", error?.Code);
        Assert.Equal(paths, error!.Fields.Keys.Order(StringComparer.Ordinal));
        Assert.All(error.Fields.Values, messages => Assert.Equal([PostMessages.UnknownPhoto], messages));
    }

    private void Services(IServiceCollection services)
    {
        services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
        services.AddSingleton<IClock>(new FixedClock(Start));
        services.AddPostsWorker();
    }

    // Media with something done just before its second answer, the one a publish asks for under the post's lock, or just
    // after its first, before that lock is taken. What transaction each is asked in is kept.
    private async Task<TwoSiteHarness> HookedAsync(Func<Task> second, Func<Task>? afterFirst = null)
    {
        var calls = 0;
        _inTransaction.Clear();
        return await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            Services(services);
            services.AddScoped<IMediaReferences>(provider => new HookedMedia(
                ActivatorUtilities.CreateInstance<MediaReferencesFacade>(provider),
                () =>
                {
                    _inTransaction.Add(provider.GetRequiredService<PantryPressDbContext>().Database.CurrentTransaction is not null);
                    return ++calls == 2 ? second() : Task.CompletedTask;
                },
                () => calls == 1 && afterFirst is not null ? afterFirst() : Task.CompletedTask));
        });
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        return world;
    }

    private async Task<string> PhotoAsync(SeededSite site, MediaStatus status)
    {
        var photo = MediaAssetRows.NewIn(site.Id, status);
        await _harness.ChangeAsync(site.Id, db => db.Add(photo));
        return photo.Id.ToString();
    }

    private async Task<string> UnusableAsync(SeededSite site, string which) =>
        which == "unknown" ? Guid.NewGuid().ToString("D") : await PhotoAsync(site, Enum.Parse<MediaStatus>(which));

    private async Task RejectAsync(SeededSite site, string photo) => await _harness.ChangeAsync(
        site.Id,
        db => db.Set<MediaAsset>().Single(m => m.Id == new MediaAssetId(Guid.Parse(photo))).Reject(MediaProblem.Unreadable));

    private async Task<RecipeId> RecipeAsync(SeededSite site)
    {
        RecipeRowSet rows = null!;
        await _harness.ChangeAsync(site.Id, db => rows = RecipeRows.Add(db));
        return rows.Recipe.Id;
    }

    private Task<Post> PostAsync(SeededSite site, params Block[] blocks) => PostAsync(site, blocks, "lemon-tart");

    private Task<Post> PostAsync(SeededSite site, Block block, string slug) => PostAsync(site, [block], slug);

    private Task<Post> PostAsync(SeededSite site, string slug) => PostAsync(site, [], slug);

    // A draft holding these blocks, planted: no save checked it, as none checked one before PP6.1a.
    private async Task<Post> PostAsync(SeededSite site, Block[] blocks, string slug)
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        if (blocks.Length > 0)
        {
            post.SetBody(new BlockDocument(blocks));
        }

        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    private async Task<PostRevisionId> PlantAsync(SeededSite site, Post post, BlockDocument body)
    {
        var revision = PostRevisionRules.NewRevision(
            new PostRevisionId(Guid.NewGuid()),
            post.Id,
            1,
            PostRevisionKind.Draft,
            PostSnapshotJson.Write(PostSnapshot.Of(post) with { Body = body }),
            Start);
        await _harness.ChangeAsync(site.Id, db => db.Add(revision));
        return revision.Id;
    }

    private async Task<Result<PostDetail>> CreateAsync(SeededSite site, BlockDocumentInput body)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
            .CreateAsync(site.Owner, site.Slug, PostRows.Content(body: body), default);
    }

    private async Task<Result<PostDetail>> UpdateAsync(SeededSite site, Post post, BlockDocumentInput body)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>()
            .UpdateAsync(site.Owner, site.Slug, post.Id, Request(post, body), default);
    }

    private async Task<Result<PostRevisionRestored>> RestoreAsync(SeededSite site, PostId post, PostRevisionId revision, byte[]? read = null)
    {
        var version = PostVersion.Write(read ?? (await RowAsync(site, post)).Version);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .RestoreAsync(site.Owner, site.Slug, new RestorePostRevisionRequest(post, revision, version), default);
    }

    private async Task<Result<PostReadiness>> ReadinessAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReadinessFacade>().CheckAsync(site.Owner, site.Slug, post, default);
    }

    private static async Task<Result<PostPublished>> PublishAsync(TwoSiteHarness harness, SeededSite site, Post post)
    {
        await using var scope = harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post.Id, PostVersion.Write(post.Version)), default);
    }

    private async Task<Result<PostScheduled>> ScheduleAsync(SeededSite site, Post post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduleFacade>().ScheduleAsync(
            site.Owner,
            site.Slug,
            new SchedulePostRequest(post.Id, PostVersion.Write(post.Version), "2026-12-01", "07:00"),
            default);
    }

    private async Task<Result<PostReviewed>> SubmitAsync(SeededSite site, Post post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .SubmitAsync(site.Owner, site.Slug, new PostPublishingRequest(post.Id, PostVersion.Write(post.Version)), default);
    }

    private async Task<Result<PostPublished>> ApproveAsync(TwoSiteHarness harness, SeededSite site, PostId post)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
        await using var scope = harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .ApproveAsync(site.Owner, site.Slug, new PostPublishingRequest(post, version), default);
    }

    private async Task UnpublishAsync(SeededSite site, PostId post)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
        await using var scope = _harness.In(site.Id);
        Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .UnpublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, version), default));
    }

    private async Task<IReadOnlyList<Guid>> NamedAsync(SeededSite site, PostId post) =>
        BlockReferences.Media(BlockDocumentJson.Read((await RowAsync(site, post)).Body));

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<PublishedPostSnapshot> PublishedAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        var revision = await Db(scope).Set<PostRevision>().AsNoTracking()
            .SingleAsync(r => r.PostId == post && r.Kind == PostRevisionKind.Published);
        return PostSnapshotJson.ReadPublished(revision.SnapshotVersion, revision.Snapshot);
    }

    private async Task<int> CountAsync<T>(SeededSite site)
        where T : class, ISiteOwned
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<T>().CountAsync();
    }

    // What the site's posts have staged: no page build and no schedule.
    private async Task<List<OutboxMessage>> MessagesAsync(SeededSite site)
    {
        await using var scope = _harness.Scope();
        var id = site.Id.Value;
        return await Db(scope).Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.Type.StartsWith("posts.") && m.SiteId == id)
            .ToListAsync();
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class AskedMedia : IMediaReferences
    {
        public List<IReadOnlyCollection<MediaAssetId>> Calls { get; } = [];

        public Task<IReadOnlySet<MediaAssetId>> FindUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken)
        {
            Calls.Add(photos);
            return Task.FromResult<IReadOnlySet<MediaAssetId>>(new HashSet<MediaAssetId>());
        }

        public Task<IReadOnlySet<MediaAssetId>> LockUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken) =>
            FindUsableAsync(photos, cancellationToken);
    }

    private sealed class HookedMedia(IMediaReferences inner, Func<Task> before, Func<Task> after) : IMediaReferences
    {
        public async Task<IReadOnlySet<MediaAssetId>> FindUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken)
        {
            await before();
            var usable = await inner.FindUsableAsync(photos, cancellationToken);
            await after();
            return usable;
        }

        public async Task<IReadOnlySet<MediaAssetId>> LockUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken)
        {
            await before();
            var usable = await inner.LockUsableAsync(photos, cancellationToken);
            await after();
            return usable;
        }
    }
}
