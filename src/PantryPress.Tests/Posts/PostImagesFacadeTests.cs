using System.Security.Cryptography;
using System.Text;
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
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP6.1b (POST-004, POST-006, MED-003; Template D): a post's featured and pinnable images, through the facades against the
// migrated database. A save keeps them with the post's words for each, refuses one it adds that the blog may not use at the
// image's own place, and never one the post already names, anywhere; changing only an image moves the version and keeps no
// revision, since a draft revision's words never hold them; a restore leaves them as they stand; and a publish freezes them in
// format 3, judges them under the post's lock, and is no "Updated on" change for them. A post published in format 2 and
// published again unchanged is a repeat. The other site is PostPhotosTwoSiteTests' (its PP6.1b section).
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostImagesFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    // 07:00 in Chicago on 1 December 2026 (CST, UTC-6).
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    public static TheoryData<string> Unusable => ["unknown", .. Enum.GetNames<MediaStatus>().Where(s => s != nameof(MediaStatus.Ready))];

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, domainServices: Services);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // ---- Saves ----

    [Fact]
    public async Task A_new_post_keeps_its_images_and_the_words_for_each_exactly()
    {
        var world = await SeedAsync("pim-new");
        var (featured, pinnable) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));

        var made = Succeeded(await CreateAsync(
            world.A,
            PostRows.Content() with { FeaturedImage = new(featured, " A slice, café-style "), PinnableImage = new(pinnable, null) }));

        Assert.Equal(new PostImage(featured, " A slice, café-style "), made.FeaturedImage);
        Assert.Equal(new PostImage(pinnable, string.Empty), made.PinnableImage);
        var row = await RowAsync(world.A, new PostId(made.Id));
        Assert.Equal(
            (new MediaAssetId(featured), " A slice, café-style ", new MediaAssetId(pinnable), string.Empty),
            (row.FeaturedImageId!.Value, row.FeaturedImageAlt, row.PinnableImageId!.Value, row.PinnableImageAlt));
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_new_post_whose_image_the_blog_may_not_use_is_refused_at_its_place_and_nothing_is_written(string which)
    {
        var world = await SeedAsync("pim-new-bad");
        var bad = await UnusableAsync(world.A, which);
        var good = await PhotoAsync(world.A, MediaStatus.Ready);

        var featured = await CreateAsync(world.A, PostRows.Content() with { FeaturedImage = new(bad, "A slice") });
        var both = await CreateAsync(
            world.A,
            PostRows.Content(body: Input(BlockDocumentReaderTests.Image(bad.ToString("D")))) with
            {
                FeaturedImage = new(good, "A slice"),
                PinnableImage = new(bad, "Pin it"),
            });

        AssertRefusedAt(featured.Error, "featuredImage.mediaId");
        AssertRefusedAt(both.Error, "body.doc.content[0].attrs.mediaId", "pinnableImage.mediaId");
        Assert.Equal(0, await CountAsync<Post>(world.A));
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // Neither image is a draft revision's words, so a save of an image alone moves the post's version - its one token guards
    // the images too - and keeps no revision. The same save again is nothing at all, and clearing one is a change.
    [Fact]
    public async Task A_save_that_changes_only_an_image_moves_the_version_and_keeps_no_revision()
    {
        var world = await SeedAsync("pim-only");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var made = Succeeded(await CreateAsync(world.A, PostRows.Content()));
        var post = await RowAsync(world.A, new PostId(made.Id));

        var set = Succeeded(await UpdateAsync(world.A, post, Content(post) with { FeaturedImage = new(photo, "A slice") }));
        Assert.NotEqual(made.Version, set.Version);
        Assert.Equal(PostRevisionSaveOutcome.Unchanged, set.Revision!.Outcome);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));

        post = await RowAsync(world.A, post.Id);
        var again = Succeeded(await UpdateAsync(world.A, post, Content(post) with { FeaturedImage = new(photo, "A slice") }));
        Assert.Equal(set.Version, again.Version);
        Assert.Null(again.Revision);

        var reworded = Succeeded(await UpdateAsync(world.A, post, Content(post) with { FeaturedImage = new(photo, "A whole tart") }));
        Assert.NotEqual(set.Version, reworded.Version);
        Assert.Equal(new PostImage(photo, "A whole tart"), reworded.FeaturedImage);

        post = await RowAsync(world.A, post.Id);
        var cleared = Succeeded(await UpdateAsync(world.A, post, Content(post)));
        Assert.NotEqual(reworded.Version, cleared.Version);
        Assert.Null(cleared.FeaturedImage);
        Assert.Null((await RowAsync(world.A, post.Id)).FeaturedImageAlt);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
    }

    // A photo refused after the post named it never stops a save, wherever the post named it and wherever the save moves it:
    // kept as an image, moved from the body into an image, or from an image into the body. A new one is still refused.
    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task A_photo_the_post_already_names_never_stops_a_save(string which)
    {
        var world = await SeedAsync("pim-kept");
        var (inImage, inBody) = (await UnusableAsync(world.A, which), await UnusableAsync(world.A, which));
        var post = await PostAsync(world.A, new PostImages(new PostImage(inImage, "Kept"), null), Image(inBody));

        post = await SavedAsync(world.A, post, Content(post, Input(BlockDocumentReaderTests.Image(inBody.ToString("D")))) with
        {
            FeaturedImage = new(inImage, "Kept"),
        });
        post = await SavedAsync(world.A, post, Content(post, Input(BlockDocumentReaderTests.Image(inImage.ToString("D")))) with
        {
            FeaturedImage = new(inBody, "Moved up"),
            PinnableImage = new(inImage, "And pinned"),
        });
        Assert.Equal(
            (inBody, inImage),
            (post.FeaturedImageId!.Value.Value, post.PinnableImageId!.Value.Value));

        var fresh = await UnusableAsync(world.A, which);
        var refused = await UpdateAsync(world.A, post, Content(post, Input(BlockDocumentReaderTests.Image(inImage.ToString("D")))) with
        {
            FeaturedImage = new(inBody, "Moved up"),
            PinnableImage = new(fresh, "New"),
        });
        AssertRefusedAt(refused.Error, "content.pinnableImage.mediaId");
    }

    // A stale save is told the post changed before its images are judged, as for the body's photos (PP6.1a).
    [Fact]
    public async Task A_stale_save_changing_an_image_is_post_changed()
    {
        var world = await SeedAsync("pim-stale");
        var post = await PostAsync(world.A, PostImages.None);
        var read = post.Version;
        await _harness.ChangeAsync(world.A.Id, db => db.Set<Post>().Single(p => p.Id == post.Id).Title = "Moved on");

        var stale = await UpdateAsync(world.A, post, Content(post) with { FeaturedImage = new(Guid.NewGuid(), "Nobody's") }, read);

        Assert.Equal(PostErrors.PostChanged, stale.Error);
    }

    // History holds a post's words alone: a restore brings back words and leaves both images exactly as they stand.
    [Fact]
    public async Task A_restore_leaves_the_images_as_they_stand()
    {
        var world = await SeedAsync("pim-restore");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var images = new PostImages(new PostImage(photo, "A slice"), new PostImage(photo, "Pin it"));
        var post = await PostAsync(world.A, images);
        var planted = await PlantAsync(world.A, post, PostSnapshot.Of(post) with { Title = "Plum tart" });

        Succeeded(await RestoreAsync(world.A, post.Id, planted));

        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(("Plum tart", images), (after.Title, after.Images()));
    }

    // ---- Readiness and publishing ----

    [Fact]
    public async Task A_published_revision_freezes_both_images_in_format_three()
    {
        var world = await SeedAsync("pim-publish");
        var (featured, pinnable) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));
        var images = new PostImages(new PostImage(featured, "A slice"), new PostImage(pinnable, "Pin it"));
        var post = await PostAsync(world.A, images);

        Assert.True(Succeeded(await ReadinessAsync(world.A, post.Id)).Ready);
        Succeeded(await PublishAsync(_harness, world.A, post));

        var revision = await PublishedRevisionAsync(world.A, post.Id);
        Assert.Equal(PostSnapshotJson.PublishedVersion, revision.SnapshotVersion);
        var snapshot = PostSnapshotJson.ReadPublished(revision.SnapshotVersion, revision.Snapshot);
        Assert.Equal(images, snapshot.Images);
        Assert.Empty(snapshot.Media);
    }

    // A new image is a new published revision - readers are shown it - but no "Updated on" date (owner-approved): the words
    // did not change. New words are one, as before.
    [Fact]
    public async Task A_new_image_is_published_without_moving_the_updated_on_date()
    {
        var world = await SeedAsync("pim-material");
        var (first, second) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));
        var post = await PostAsync(world.A, new PostImages(new PostImage(first, "A slice"), null));
        Succeeded(await PublishAsync(_harness, world.A, post));

        post = await SavedAsync(world.A, await RowAsync(world.A, post.Id), Content(await RowAsync(world.A, post.Id)) with
        {
            FeaturedImage = new(second, "A whole tart"),
            PinnableImage = new(first, "Pin it"),
        });
        var republished = Succeeded(await PublishAsync(_harness, world.A, post));

        Assert.True(republished.Changed);
        Assert.Equal(2, await PublishedCountAsync(world.A));
        Assert.Null((await RowAsync(world.A, post.Id)).UpdatedOn);

        post = await RowAsync(world.A, post.Id);
        post = await SavedAsync(world.A, post, Content(post, PostRows.Input("Zest first, juice second.")) with
        {
            FeaturedImage = new(second, "A whole tart"),
            PinnableImage = new(first, "Pin it"),
        });
        Succeeded(await PublishAsync(_harness, world.A, post));
        Assert.Equal(Start, (await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    // A revision written before format 3 hashes differently from the same post written today, and is still a repeat of it:
    // nothing is written and nothing is built. Changing an image is not a repeat.
    [Fact]
    public async Task A_post_published_in_format_two_and_published_again_unchanged_is_a_repeat()
    {
        var world = await SeedAsync("pim-format-two");
        var post = await PostAsync(world.A, PostImages.None, s => (s.Status, s.FirstPublishedAt) = (PostStatus.Published, Start));
        await PlantFormatTwoAsync(world.A, post);

        var repeat = Succeeded(await PublishAsync(_harness, world.A, post));

        Assert.False(repeat.Changed);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
        Assert.Empty(await MessagesAsync(world.A));

        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        post = await SavedAsync(world.A, post, Content(post) with { FeaturedImage = new(photo, "A slice") });
        var changed = Succeeded(await PublishAsync(_harness, world.A, post));
        Assert.True(changed.Changed);
        Assert.Equal(PostSnapshotJson.PublishedVersion, (await PublishedRevisionAsync(world.A, post.Id)).SnapshotVersion);
        Assert.Null((await RowAsync(world.A, post.Id)).UpdatedOn);
    }

    [Theory]
    [InlineData("featured")]
    [InlineData("pinnable")]
    public async Task An_image_the_blog_may_not_use_blocks_publishing_scheduling_and_submitting(string which)
    {
        var world = await SeedAsync("pim-blocks");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var image = new PostImage(photo, "A slice");
        var post = await PostAsync(world.A, which == "featured" ? new(image, null) : new(new PostImage(await PhotoAsync(world.A, MediaStatus.Ready), "Ok"), image));
        await RejectAsync(world.A, photo);

        var readiness = Succeeded(await ReadinessAsync(world.A, post.Id));
        Assert.False(readiness.Ready);
        Assert.Equal(
            [(PostReadinessCode.PhotoUnavailable, $"{which}Image.mediaId")],
            readiness.Items.Where(i => i.Severity == PostReadinessSeverity.Blocking).Select(i => (i.Code, i.Path)));
        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(_harness, world.A, post)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await ScheduleAsync(world.A, post)).Error);
        Assert.Equal(PostErrors.PostNotReady, (await SubmitAsync(world.A, post)).Error);
        Assert.Equal(post.Version, (await RowAsync(world.A, post.Id)).Version);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // Asked again under the post's lock: an image refused between the first look and there is never published.
    [Fact]
    public async Task An_image_refused_between_the_first_look_and_the_lock_is_never_published()
    {
        var world = await SeedAsync("pim-late");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, new PostImages(null, new PostImage(photo, "Pin it")));
        await using var hooked = await HookedAsync(second: () => RejectAsync(world.A, photo));

        Assert.Equal(PostErrors.PostNotReady, (await PublishAsync(hooked, world.A, post)).Error);

        Assert.Equal(PostStatus.Draft, (await RowAsync(world.A, post.Id)).Status);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
        Assert.Empty(await MessagesAsync(world.A));
    }

    [Theory]
    [InlineData(MediaStatus.Ready, ScheduledPublishOutcome.Published)]
    [InlineData(MediaStatus.Rejected, ScheduledPublishOutcome.MissedNotReady)]
    public async Task A_schedules_time_come_judges_the_images(MediaStatus status, ScheduledPublishOutcome outcome)
    {
        var world = await SeedAsync("pim-due");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, new PostImages(new PostImage(photo, "A slice"), null));
        Succeeded(await ScheduleAsync(world.A, post));
        if (status == MediaStatus.Rejected)
        {
            await RejectAsync(world.A, photo);
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            Assert.Equal(
                outcome,
                await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                    .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), default));
        }

        Assert.Equal(outcome == ScheduledPublishOutcome.Published ? PostStatus.Publishing : PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // ---- From review ----

    // The save's own no-op holds the images too: a retry of an image-only save whose answer was lost - sent on the version
    // before it - changes nothing, and words left out are the same as none. Swapping the two images is a change.
    [Fact]
    public async Task A_retry_of_an_image_only_save_changes_nothing_and_a_swap_is_a_change()
    {
        var world = await SeedAsync("pim-retry");
        var (first, second) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));
        var made = Succeeded(await CreateAsync(world.A, PostRows.Content()));
        var read = await RowAsync(world.A, new PostId(made.Id));
        var content = Content(read) with { FeaturedImage = new(first, string.Empty), PinnableImage = new(second, "Pin it") };

        var saved = Succeeded(await UpdateAsync(world.A, read, content));
        var retried = Succeeded(await UpdateAsync(world.A, read, content));
        var noWords = Succeeded(await UpdateAsync(world.A, read, content with { FeaturedImage = new(first, null) }));

        Assert.Equal((saved.Version, saved.Version), (retried.Version, noWords.Version));
        Assert.Null(retried.Revision);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));

        var swapped = Succeeded(await UpdateAsync(
            world.A,
            await RowAsync(world.A, read.Id),
            content with { FeaturedImage = new(second, "Pin it"), PinnableImage = new(first, string.Empty) }));
        Assert.NotEqual(saved.Version, swapped.Version);
        Assert.Equal((second, first), (swapped.FeaturedImage!.MediaId, swapped.PinnableImage!.MediaId));
    }

    // An image-only save writes no revision, so its version moving is all that stops a publish freezing an image its caller
    // never saw. One landing between the first look and the lock is post-changed - for a post already live too, whose first
    // look asks no version - and nothing is frozen or built.
    [Theory]
    [InlineData(PostStatus.Draft)]
    [InlineData(PostStatus.Published)]
    public async Task An_image_only_save_landing_before_the_lock_is_post_changed(PostStatus status)
    {
        var world = await SeedAsync("pim-race");
        var (first, second) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));
        var post = await PostAsync(world.A, new PostImages(new PostImage(first, "A slice"), null), s =>
        {
            if (status == PostStatus.Published)
            {
                (s.Status, s.FirstPublishedAt) = (PostStatus.Published, Start);
            }
        });
        await using var hooked = await HookedAsync(afterFirst: () => _harness.ChangeAsync(
            world.A.Id,
            db => db.Set<Post>().Single(p => p.Id == post.Id).SetImages(new PostImages(new PostImage(second, "Changed"), null))));

        Assert.Equal(PostErrors.PostChanged, (await PublishAsync(hooked, world.A, post)).Error);

        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
        Assert.Empty(await MessagesAsync(world.A));
    }

    [Fact]
    public async Task An_approval_is_refused_once_an_image_is_refused()
    {
        var world = await SeedAsync("pim-approve-refused");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, new PostImages(new PostImage(photo, "A slice"), null));
        Succeeded(await SubmitAsync(world.A, post));
        await RejectAsync(world.A, photo);

        Assert.Equal(PostErrors.PostNotReady, (await ApproveAsync(world.A, post.Id)).Error);

        Assert.Equal((PostReviewState.Submitted, PostStatus.Draft), ((await RowAsync(world.A, post.Id)).ReviewState, (await RowAsync(world.A, post.Id)).Status));
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // An approval of an update that changes only an image publishes it - a new format-3 revision - takes the post out of
    // review, and moves no "Updated on" date.
    [Fact]
    public async Task Approving_an_update_that_changes_only_an_image_publishes_it_without_updated_on()
    {
        var world = await SeedAsync("pim-approve");
        var (first, second) = (await PhotoAsync(world.A, MediaStatus.Ready), await PhotoAsync(world.A, MediaStatus.Ready));
        var post = await PostAsync(world.A, new PostImages(new PostImage(first, "A slice"), null));
        Succeeded(await PublishAsync(_harness, world.A, post));
        post = await SavedAsync(world.A, await RowAsync(world.A, post.Id), Content(await RowAsync(world.A, post.Id)) with
        {
            FeaturedImage = new(second, "A whole tart"),
        });
        Succeeded(await SubmitAsync(world.A, post));

        var approved = Succeeded(await ApproveAsync(world.A, post.Id));

        Assert.True(approved.Changed);
        var after = await RowAsync(world.A, post.Id);
        Assert.Equal((PostReviewState.None, (DateTimeOffset?)null), (after.ReviewState, after.UpdatedOn));
        Assert.Equal(2, await PublishedCountAsync(world.A));
        var revision = await PublishedRevisionAsync(world.A, post.Id);
        Assert.Equal(
            new PostImage(second, "A whole tart"),
            PostSnapshotJson.ReadPublished(revision.SnapshotVersion, revision.Snapshot).Images.Featured);
    }

    // A schedule sends no version, so its publish is judged under the lock alone: an image refused between the first look
    // and there misses the schedule, and the post stays set for its passed time.
    [Fact]
    public async Task An_image_refused_between_the_first_look_and_the_lock_misses_the_schedule()
    {
        var world = await SeedAsync("pim-due-late");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var post = await PostAsync(world.A, new PostImages(null, new PostImage(photo, "Pin it")));
        Succeeded(await ScheduleAsync(world.A, post));
        await using var hooked = await HookedAsync(second: () => RejectAsync(world.A, photo));

        await using (var scope = hooked.In(world.A.Id))
        {
            Assert.Equal(
                ScheduledPublishOutcome.MissedNotReady,
                await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                    .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, December1, world.A.Owner.Value), default));
        }

        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
        Assert.Equal(0, await CountAsync<PostRevision>(world.A));
    }

    // A post published in format 2, taken down, and published again unchanged shows the revision it was published with:
    // a repeat across formats writes nothing new, leaves no "Updated on" date, and names that revision.
    [Fact]
    public async Task A_post_taken_down_after_a_format_two_publish_and_published_again_unchanged_shows_that_revision()
    {
        var world = await SeedAsync("pim-format-two-again");
        var post = await PostAsync(world.A, PostImages.None, s => (s.Status, s.FirstPublishedAt) = (PostStatus.Unpublished, Start));
        var planted = await PlantFormatTwoAsync(world.A, post);

        var again = Succeeded(await PublishAsync(_harness, world.A, post));

        Assert.True(again.Changed);
        Assert.Equal(planted.Value, again.Revision);
        Assert.Equal(1, await CountAsync<PostRevision>(world.A));
        var after = await RowAsync(world.A, post.Id);
        Assert.Equal((PostStatus.Publishing, (DateTimeOffset?)null), (after.Status, after.UpdatedOn));
        Assert.Single(await MessagesAsync(world.A));
    }

    // The images are the post's as they stand, never a version's: one refused since never stops a restore, which leaves both.
    [Fact]
    public async Task A_restore_is_not_stopped_by_an_image_refused_since()
    {
        var world = await SeedAsync("pim-restore-refused");
        var photo = await PhotoAsync(world.A, MediaStatus.Ready);
        var images = new PostImages(new PostImage(photo, "A slice"), new PostImage(photo, "Pin it"));
        var post = await PostAsync(world.A, images);
        await RejectAsync(world.A, photo);
        var planted = await PlantAsync(world.A, post, PostSnapshot.Of(post) with { Title = "Plum tart" });

        Succeeded(await RestoreAsync(world.A, post.Id, planted));

        var after = await RowAsync(world.A, post.Id);
        Assert.Equal(("Plum tart", images), (after.Title, after.Images()));
    }

    private static BlockDocumentInput Input(params string[] blocks) => BlockDocumentReaderTests.Input(BlockDocumentReaderTests.Doc(blocks));

    private static ImageBlock Image(Guid id) => new(new BlockImage(id, "A lemon tart"));

    // The post's words as they stand, sent back whole, with no image unless the caller adds one. The body is the planted
    // post's own unless another is sent.
    private static PostContent Content(Post post, BlockDocumentInput? body = null) => PostRows.Content(
        title: post.Title,
        slug: post.Slug,
        excerpt: post.Excerpt,
        body: body,
        authorId: post.AuthorAccountId!.Value.Value,
        seoTitle: post.SeoTitle,
        metaDescription: post.MetaDescription,
        canonicalUrl: post.CanonicalUrl);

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

    // Media with something done just before its second answer - the one a publish asks for under the post's lock - or just
    // after its first, before that lock is taken.
    private async Task<TwoSiteHarness> HookedAsync(Func<Task>? second = null, Func<Task>? afterFirst = null)
    {
        var calls = 0;
        return await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            Services(services);
            services.AddScoped<IMediaReferences>(provider => new HookedMedia(
                ActivatorUtilities.CreateInstance<MediaReferencesFacade>(provider),
                () => ++calls == 2 && second is not null ? second() : Task.CompletedTask,
                () => calls == 1 && afterFirst is not null ? afterFirst() : Task.CompletedTask));
        });
    }

    private async Task<Result<PostPublished>> ApproveAsync(SeededSite site, PostId post)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>()
            .ApproveAsync(site.Owner, site.Slug, new PostPublishingRequest(post, version), default);
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        return world;
    }

    private async Task<Guid> PhotoAsync(SeededSite site, MediaStatus status)
    {
        var photo = MediaAssetRows.NewIn(site.Id, status);
        await _harness.ChangeAsync(site.Id, db => db.Add(photo));
        return photo.Id.Value;
    }

    private async Task<Guid> UnusableAsync(SeededSite site, string which) =>
        which == "unknown" ? Guid.NewGuid() : await PhotoAsync(site, Enum.Parse<MediaStatus>(which));

    private async Task RejectAsync(SeededSite site, Guid photo) => await _harness.ChangeAsync(
        site.Id,
        db => db.Set<MediaAsset>().Single(m => m.Id == new MediaAssetId(photo)).Reject(MediaProblem.Unreadable));

    // A draft with these images and blocks, planted: no save checked them.
    private async Task<Post> PostAsync(SeededSite site, PostImages images, params Block[] blocks) =>
        await PostAsync(site, images, shape: null, blocks);

    private async Task<Post> PostAsync(SeededSite site, PostImages images, Action<Post>? shape, params Block[] blocks)
    {
        var post = PostRows.NewPost();
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        post.SetImages(images);
        if (blocks.Length > 0)
        {
            post.SetBody(new BlockDocument(blocks));
        }

        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    private async Task<PostRevisionId> PlantAsync(SeededSite site, Post post, PostSnapshot words)
    {
        var revision = PostRevisionRules.NewRevision(
            new PostRevisionId(Guid.NewGuid()), post.Id, 1, PostRevisionKind.Draft, PostSnapshotJson.Write(words), Start);
        await _harness.ChangeAsync(site.Id, db => db.Add(revision));
        return revision.Id;
    }

    // The published revision a post published before PP6.1b holds: format 2's bytes, which are format 3's up to the images.
    private async Task<PostRevisionId> PlantFormatTwoAsync(SeededSite site, Post post)
    {
        var today = PostSnapshotJson.WritePublished(new PublishedPostSnapshot(PostSnapshot.Of(post), [], [], [], [], PostImages.None)).Json;
        const string images = ",\"featuredImage\":null,\"pinnableImage\":null}";
        Assert.EndsWith(images, today, StringComparison.Ordinal);
        var json = today[..^images.Length] + "}";
        var id = new PostRevisionId(Guid.NewGuid());
        await _harness.ChangeAsync(site.Id, db => db.Add(new PostRevision
        {
            Id = id,
            PostId = post.Id,
            Number = 1,
            Kind = PostRevisionKind.Published,
            SnapshotVersion = PostSnapshotJson.FirstPublishedVersion,
            Snapshot = json,
            ContentHash = SHA256.HashData(Encoding.UTF8.GetBytes(json)),
            CreatedAt = Start,
        }));
        return id;
    }

    private async Task<Post> SavedAsync(SeededSite site, Post post, PostContent content)
    {
        Succeeded(await UpdateAsync(site, post, content));
        return await RowAsync(site, post.Id);
    }

    private async Task<Result<PostDetail>> CreateAsync(SeededSite site, PostContent content)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().CreateAsync(site.Owner, site.Slug, content, default);
    }

    private async Task<Result<PostDetail>> UpdateAsync(SeededSite site, Post post, PostContent content, byte[]? read = null)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().UpdateAsync(
            site.Owner,
            site.Slug,
            post.Id,
            new UpdatePostRequest(PostVersion.Write(read ?? post.Version), content),
            default);
    }

    private async Task<Result<PostRevisionRestored>> RestoreAsync(SeededSite site, PostId post, PostRevisionId revision)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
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

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<PostRevision> PublishedRevisionAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<PostRevision>().AsNoTracking()
            .Where(r => r.PostId == post && r.Kind == PostRevisionKind.Published)
            .OrderByDescending(r => r.Number)
            .FirstAsync();
    }

    private async Task<int> CountAsync<T>(SeededSite site)
        where T : class, ISiteOwned
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<T>().CountAsync();
    }

    private async Task<int> PublishedCountAsync(SeededSite site)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<PostRevision>().CountAsync(r => r.Kind == PostRevisionKind.Published);
    }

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
