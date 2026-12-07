using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
using PantryPress.Domain.Modules.Posts.Facades;
using PantryPress.MigrationService.Migrations;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP6.7 (MED-004; Template G): the photo uses index, kept by the facades against the migrated database, and the order every
// writer takes - a post's lock, then a photo's. A create, a save, and a restore index where the working copy names photos; a
// publish indexes what it makes live, an unpublish takes that away, and the trash keeps a post's rows. And the races: a delete
// and a save naming the photo anew, in each order, never leave a post naming a photo that is gone - the save that commits
// first is found by the delete, and a delete that commits first leaves the save no photo to name; a publish running beside a
// delete never lets a photo it shows go. The other site is MediaLibraryTwoSiteTests'.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostPhotoUsesIndexTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    /// <summary>How long a call blocked on a lock is given to show it is not finishing on its own.</summary>
    private static readonly TimeSpan Blocked = TimeSpan.FromSeconds(1);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    /// <summary>Run inside a save's locked photo check, once its locks are held, when a race test sets it.</summary>
    private Func<Task>? _afterPhotoLock;

    /// <summary>Run inside a publish's check under the post's lock, when a race test sets it.</summary>
    private Func<Task>? _publishUnderLock;

    /// <summary>Run inside a delete, under the photo's lock, before it asks where the photo is used, when a race test sets it.</summary>
    private Func<Task>? _deleteUnderLock;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
    {
        services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
        services.AddSingleton<IClock>(new FixedClock(Start));
        services.AddScoped<IMediaReferences>(provider => new HookedMedia(
            ActivatorUtilities.CreateInstance<MediaReferencesFacade>(provider),
            provider.GetRequiredService<PantryPressDbContext>(),
            this));
        services.RemoveAll<IPhotoUses>();
        services.AddScoped<IPhotoUses>(provider => new HookedUses(ActivatorUtilities.CreateInstance<PostPhotoUses>(provider), this));
    });

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // ---- The index ----

    [Fact]
    public async Task A_new_post_is_indexed_where_it_names_photos()
    {
        var world = await SeedAsync("ppu-new");
        var (one, two, three) = (await PhotoAsync(world.A), await PhotoAsync(world.A), await PhotoAsync(world.A));

        var made = Succeeded(await CreateAsync(world.A, PostRows.Content(
            body: Input(BlockDocumentReaderTests.Image(one.ToString()), BlockDocumentReaderTests.Gallery(two.ToString(), one.ToString())),
            featuredImage: PostRows.Image(three),
            pinnableImage: PostRows.Image(one))));

        Assert.Equal(
            Set((one, PostPhotoPlace.Body), (two, PostPhotoPlace.Body), (three, PostPhotoPlace.FeaturedImage), (one, PostPhotoPlace.PinnableImage)),
            await IndexAsync(world.A, new PostId(made.Id)));
    }

    // A save moves the index with the post: a photo taken out leaves, one put in arrives, and a refused save writes nothing.
    [Fact]
    public async Task A_save_moves_the_index_and_a_refused_one_writes_nothing()
    {
        var world = await SeedAsync("ppu-save");
        var (one, two) = (await PhotoAsync(world.A), await PhotoAsync(world.A));
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(one.ToString())));

        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(two.ToString()))));
        Assert.Equal(Set((two, PostPhotoPlace.Body)), await IndexAsync(world.A, post));

        var refused = await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(Guid.NewGuid().ToString())));
        Assert.Equal("validation-failed", refused.Error?.Code);
        Assert.Equal(Set((two, PostPhotoPlace.Body)), await IndexAsync(world.A, post));
    }

    // A restore brings back a version's body and indexes its photos; the images, which are not a version's words, stay.
    [Fact]
    public async Task A_restore_indexes_the_restored_body()
    {
        var world = await SeedAsync("ppu-restore");
        var (one, two, featured) = (await PhotoAsync(world.A), await PhotoAsync(world.A), await PhotoAsync(world.A));
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(one.ToString())), PostRows.Image(featured));
        var first = await LatestRevisionAsync(world.A, post);
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(two.ToString())), PostRows.Image(featured)));

        await using (var scope = _harness.In(world.A.Id))
        {
            Succeeded(await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>().RestoreAsync(
                world.A.Owner,
                world.A.Slug,
                new RestorePostRevisionRequest(post, first, PostVersion.Write((await RowAsync(world.A, post)).Version)),
                default));
        }

        Assert.Equal(Set((one, PostPhotoPlace.Body), (featured, PostPhotoPlace.FeaturedImage)), await IndexAsync(world.A, post));
    }

    // A publish indexes what it makes live; the working copy moving on leaves that alone; an unpublish takes it away; the
    // trash keeps the working copy's rows; and publishing again brings what is shown back.
    [Fact]
    public async Task Publishing_indexes_what_readers_see_until_it_is_taken_down()
    {
        var world = await SeedAsync("ppu-publish");
        var (one, two) = (await PhotoAsync(world.A), await PhotoAsync(world.A));
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(one.ToString())));

        Succeeded(await PublishAsync(world.A, post));
        Assert.Equal(Set((one, PostPhotoPlace.Body), (one, PostPhotoPlace.Published)), await IndexAsync(world.A, post));

        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(two.ToString()))));
        Assert.Equal(Set((two, PostPhotoPlace.Body), (one, PostPhotoPlace.Published)), await IndexAsync(world.A, post));

        Succeeded(await PublishAsync(world.A, post));
        Assert.Equal(Set((two, PostPhotoPlace.Body), (two, PostPhotoPlace.Published)), await IndexAsync(world.A, post));

        await UnpublishAsync(world.A, post);
        Assert.Equal(Set((two, PostPhotoPlace.Body)), await IndexAsync(world.A, post));

        // Taken down and published again unchanged: the revision it shows again is indexed again.
        Succeeded(await PublishAsync(world.A, post));
        Assert.Equal(Set((two, PostPhotoPlace.Body), (two, PostPhotoPlace.Published)), await IndexAsync(world.A, post));
        await UnpublishAsync(world.A, post);

        await using (var scope = _harness.In(world.A.Id))
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IPostsFacade>().DeleteAsync(
                world.A.Owner,
                world.A.Slug,
                post,
                default)).IsSuccess);
        }

        Assert.Equal(Set((two, PostPhotoPlace.Body)), await IndexAsync(world.A, post));
    }

    // An approval publishes through the same publisher, so what it makes live is indexed the same way.
    [Fact]
    public async Task An_approval_indexes_what_readers_see()
    {
        var world = await SeedAsync("ppu-approve");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(photo.ToString())));
        await using (var scope = _harness.In(world.A.Id))
        {
            var review = scope.ServiceProvider.GetRequiredService<IPostReviewFacade>();
            Succeeded(await review.SubmitAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post, PostVersion.Write((await RowAsync(world.A, post)).Version)),
                default));
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            Succeeded(await scope.ServiceProvider.GetRequiredService<IPostReviewFacade>().ApproveAsync(
                world.A.Owner,
                world.A.Slug,
                new PostPublishingRequest(post, PostVersion.Write((await RowAsync(world.A, post)).Version)),
                default));
        }

        Assert.Equal(Set((photo, PostPhotoPlace.Body), (photo, PostPhotoPlace.Published)), await IndexAsync(world.A, post));
    }

    // A save of an image alone keeps no revision but moves its row, and clearing an image removes it.
    [Fact]
    public async Task A_save_of_an_image_alone_moves_its_row()
    {
        var world = await SeedAsync("ppu-image");
        var (one, two) = (await PhotoAsync(world.A), await PhotoAsync(world.A));
        var body = Input(BlockDocumentReaderTests.Para);
        var post = await CreatedAsync(world.A, body, PostRows.Image(one));
        Assert.Equal(Set((one, PostPhotoPlace.FeaturedImage)), await IndexAsync(world.A, post));

        Succeeded(await UpdateAsync(world.A, post, body, PostRows.Image(two)));
        Assert.Equal(Set((two, PostPhotoPlace.FeaturedImage)), await IndexAsync(world.A, post));

        Succeeded(await UpdateAsync(world.A, post, body));
        Assert.Empty(await IndexAsync(world.A, post));
    }

    // The backfill's reading of a body and a snapshot is the save's and the publish's: a post written before PP6.7, read by
    // the same SQL the migration ran, gives the rows a save and a publish of it give. MigrationTests' own run covers the rest.
    [Fact]
    public async Task The_backfill_reads_a_post_as_a_save_and_a_publish_read_it()
    {
        var world = await SeedAsync("ppu-backfill");
        var (one, two, three) = (await PhotoAsync(world.A), await PhotoAsync(world.A), await PhotoAsync(world.A));
        var post = await CreatedAsync(
            world.A,
            Input(BlockDocumentReaderTests.Image(one.ToString()), BlockDocumentReaderTests.Gallery(two.ToString(), one.ToString())),
            PostRows.Image(three));
        Succeeded(await PublishAsync(world.A, post));
        var indexed = await IndexAsync(world.A, post);

        var backfilled = new HashSet<(Guid, PostPhotoPlace)>();
        await using (var scope = _harness.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
            foreach (var query in new[] { MediaUsageTracking.WorkingCopyUses, MediaUsageTracking.PublishedUses })
            {
                // Narrowed to this post, so other tests' posts are left out of it; nothing is written.
                // The migration's own text, a constant, around this post's id as a parameter.
                var sql = "SELECT u.[SiteId], u.[PostId], u.[MediaAssetId], u.[Place] FROM (" + query + ") AS u WHERE u.[PostId] = @post";
                var rows = await db.Database
                    .SqlQueryRaw<BackfilledUse>(sql, new Microsoft.Data.SqlClient.SqlParameter("@post", post.Value))
                    .ToListAsync();
                Assert.All(rows, row => Assert.Equal(world.A.Id.Value, row.SiteId));
                backfilled.UnionWith(rows.Select(row => (row.MediaAssetId, (PostPhotoPlace)row.Place)));
            }
        }

        Assert.Equal(indexed, backfilled);
        Assert.Equal(6, indexed.Count);
    }

    /// <summary>One row the migration's backfill reads.</summary>
    internal sealed class BackfilledUse
    {
        public Guid SiteId { get; init; }

        public Guid PostId { get; init; }

        public Guid MediaAssetId { get; init; }

        public int Place { get; init; }
    }

    [Fact]
    public async Task The_backfill_reads_nothing_of_a_post_taken_down_or_never_published()
    {
        var world = await SeedAsync("ppu-backfill-down");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(photo.ToString())));
        Succeeded(await PublishAsync(world.A, post));
        await UnpublishAsync(world.A, post);

        await using var scope = _harness.Scope();
        var sql = "SELECT COUNT(*) AS [Value] FROM (" + MediaUsageTracking.PublishedUses + ") AS u WHERE u.[PostId] = @post";
        var count = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database
            .SqlQueryRaw<int>(sql, new Microsoft.Data.SqlClient.SqlParameter("@post", post.Value))
            .SingleAsync();
        Assert.Equal(0, count);
    }

    // ---- Races: a post's lock, then a photo's ----

    // The save first: it holds the photo's lock from its check to its commit, so the delete waits for it - and then finds the
    // use it committed, and is refused.
    [Fact]
    public async Task A_save_naming_a_photo_that_commits_first_is_found_by_the_delete()
    {
        var world = await SeedAsync("ppu-race-save");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Para));
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _afterPhotoLock = async () =>
        {
            _afterPhotoLock = null;
            holding.SetResult();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };

        var save = UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Image(photo.ToString())));
        await holding.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var delete = DeleteAsync(world.A, photo);
        Assert.NotSame(delete, await Task.WhenAny(delete, Task.Delay(Blocked)));

        go.SetResult();
        Succeeded(await save);
        var refused = await delete;

        Assert.Equal(MediaErrors.PhotoInUseCode, refused.Error?.Code);
        var use = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PhotoUse>>(refused.Error!.Extensions[MediaErrors.UsesExtension]));
        Assert.Equal(post.Value, use.Id);
        Assert.Equal([PhotoUsePlace.Body], use.Places);
        Assert.True(await PhotoExistsAsync(world.A, photo));
    }

    // The delete first: it holds the photo's lock from before it asks where the photo is used to its commit, so the save - a
    // new post's or an existing one's - waits for it, and then finds no photo to name: refused at the photo's place, nothing
    // written, nothing indexed.
    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task A_delete_that_commits_first_leaves_the_save_no_photo_to_name(string how)
    {
        var world = await SeedAsync($"ppu-race-del-{how}");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Para), slug: "existing");
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _deleteUnderLock = async () =>
        {
            _deleteUnderLock = null;
            holding.SetResult();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };

        var delete = DeleteAsync(world.A, photo);
        await holding.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var body = Input(BlockDocumentReaderTests.Image(photo.ToString()));
        var save = how == "create"
            ? CreateAsync(world.A, PostRows.Content(slug: "raced", body: body))
            : UpdateAsync(world.A, post, body);
        Assert.NotSame(save, await Task.WhenAny(save, Task.Delay(Blocked)));

        go.SetResult();
        Assert.True((await delete).IsSuccess, (await delete).Error?.Code);
        var refused = await save;

        Assert.Equal("validation-failed", refused.Error?.Code);
        Assert.Equal([PostMessages.UnknownPhoto], Assert.Single(refused.Error!.Fields).Value);
        Assert.False(await PhotoExistsAsync(world.A, photo));
        Assert.Empty(await UsesOfAsync(world.A, photo));
    }

    // A restore is a save: a delete that commits first leaves it no photo to bring back, and it waits for that delete rather
    // than coming between its check and its commit.
    [Fact]
    public async Task A_delete_that_commits_first_leaves_a_restore_no_photo()
    {
        var world = await SeedAsync("ppu-race-restore");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(photo.ToString())));
        var first = await LatestRevisionAsync(world.A, post);
        Succeeded(await UpdateAsync(world.A, post, Input(BlockDocumentReaderTests.Para)));
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _deleteUnderLock = async () =>
        {
            _deleteUnderLock = null;
            holding.SetResult();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };

        var delete = DeleteAsync(world.A, photo);
        await holding.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var version = PostVersion.Write((await RowAsync(world.A, post)).Version);
        var restore = RestoreAsync(world.A, post, first, version);
        Assert.NotSame(restore, await Task.WhenAny(restore, Task.Delay(Blocked)));

        go.SetResult();
        Assert.True((await delete).IsSuccess, (await delete).Error?.Code);
        Assert.Equal("validation-failed", (await restore).Error?.Code);
        Assert.Empty(await IndexAsync(world.A, post));
    }

    // A publish under its post's lock beside a delete: the photo the publish shows is one its working copy names, already in the
    // index, so the delete is refused in either order and never waits for the publish - nothing deadlocks, nothing is lost.
    [Theory]
    [InlineData("publish first")]
    [InlineData("delete first")]
    public async Task A_publish_beside_a_delete_never_lets_a_photo_it_shows_go(string order)
    {
        var world = await SeedAsync($"ppu-race-pub-{order[0]}");
        var photo = await PhotoAsync(world.A);
        var post = await CreatedAsync(world.A, Input(BlockDocumentReaderTests.Image(photo.ToString())));
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Hold()
        {
            holding.SetResult();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        Task<Result<PostPublished>> publish;
        Task<Result> delete;
        if (order == "publish first")
        {
            _publishUnderLock = async () =>
            {
                _publishUnderLock = null;
                await Hold();
            };
            publish = PublishAsync(world.A, post);
            await holding.Task.WaitAsync(TimeSpan.FromSeconds(30));

            // The publish holds its post's lock and no photo's: the delete is answered at once.
            delete = DeleteAsync(world.A, photo);
            Assert.Same(delete, await Task.WhenAny(delete, Task.Delay(TimeSpan.FromSeconds(20))));
            go.SetResult();
        }
        else
        {
            _deleteUnderLock = async () =>
            {
                _deleteUnderLock = null;
                await Hold();
            };
            delete = DeleteAsync(world.A, photo);
            await holding.Task.WaitAsync(TimeSpan.FromSeconds(30));

            // The delete holds the photo's lock: a publish takes none, so it finishes while the delete waits.
            publish = PublishAsync(world.A, post);
            Assert.Same(publish, await Task.WhenAny(publish, Task.Delay(TimeSpan.FromSeconds(20))));
            go.SetResult();
        }

        Succeeded(await publish);
        Assert.Equal(MediaErrors.PhotoInUseCode, (await delete).Error?.Code);
        Assert.True(await PhotoExistsAsync(world.A, photo));
        Assert.Equal(Set((photo, PostPhotoPlace.Body), (photo, PostPhotoPlace.Published)), await IndexAsync(world.A, post));
    }

    private static BlockDocumentInput Input(params string[] blocks) => BlockDocumentReaderTests.Input(BlockDocumentReaderTests.Doc(blocks));

    private static HashSet<(Guid, PostPhotoPlace)> Set(params (Guid Photo, PostPhotoPlace Place)[] uses) => [.. uses];

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {string.Join(", ", result.Error.Fields?.Keys ?? [])}");
        return result.Value;
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        _confirmed.Add(world.A.Owner);
        return world;
    }

    private async Task<Guid> PhotoAsync(SeededSite site)
    {
        var photo = MediaAssetRows.NewReady(site.Id);
        MediaAssetRows.Plant(photo, nameof(MediaAsset.CreatedByAccountId), site.Owner);
        await _harness.ChangeAsync(site.Id, db => db.Add(photo));
        return photo.Id.Value;
    }

    private async Task<PostId> CreatedAsync(SeededSite site, BlockDocumentInput body, PostImageInput? featured = null, string slug = "lemon-tart") =>
        new(Succeeded(await CreateAsync(site, PostRows.Content(slug: slug, body: body, featuredImage: featured))).Id);

    private async Task<Result<PostDetail>> CreateAsync(SeededSite site, PostContent content)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().CreateAsync(site.Owner, site.Slug, content, default);
    }

    private async Task<Result<PostDetail>> UpdateAsync(SeededSite site, PostId post, BlockDocumentInput body, PostImageInput? featured = null)
    {
        var row = await RowAsync(site, post);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostsFacade>().UpdateAsync(
            site.Owner,
            site.Slug,
            post,
            new UpdatePostRequest(
                PostVersion.Write(row.Version),
                PostRows.Content(slug: row.Slug, body: body, authorId: row.AuthorAccountId!.Value.Value, featuredImage: featured)),
            default);
    }

    private async Task<Result<PostRevisionRestored>> RestoreAsync(SeededSite site, PostId post, PostRevisionId revision, string version)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .RestoreAsync(site.Owner, site.Slug, new RestorePostRevisionRequest(post, revision, version), default);
    }

    private async Task<Result<PostPublished>> PublishAsync(SeededSite site, PostId post)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .PublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, version), default);
    }

    private async Task UnpublishAsync(SeededSite site, PostId post)
    {
        var version = PostVersion.Write((await RowAsync(site, post)).Version);
        await using var scope = _harness.In(site.Id);
        Succeeded(await scope.ServiceProvider.GetRequiredService<IPostPublishingFacade>()
            .UnpublishAsync(site.Owner, site.Slug, new PostPublishingRequest(post, version), default));
    }

    private async Task<Result> DeleteAsync(SeededSite site, Guid photo)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>()
            .DeleteAsync(site.Owner, site.Slug, new MediaAssetId(photo), default);
    }

    private async Task<HashSet<(Guid, PostPhotoPlace)>> IndexAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return [.. (await Db(scope).Set<PostPhotoUse>().AsNoTracking().Where(u => u.PostId == post).ToListAsync())
            .Select(u => (u.MediaAssetId.Value, u.Place))];
    }

    private async Task<List<PostPhotoUse>> UsesOfAsync(SeededSite site, Guid photo)
    {
        await using var scope = _harness.In(site.Id);
        var id = new MediaAssetId(photo);
        return await Db(scope).Set<PostPhotoUse>().AsNoTracking().Where(u => u.MediaAssetId == id).ToListAsync();
    }

    private async Task<bool> PhotoExistsAsync(SeededSite site, Guid photo)
    {
        await using var scope = _harness.In(site.Id);
        var id = new MediaAssetId(photo);
        return await Db(scope).Set<MediaAsset>().AnyAsync(m => m.Id == id);
    }

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<PostRevisionId> LatestRevisionAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await Db(scope).Set<PostRevision>().AsNoTracking()
            .Where(r => r.PostId == post)
            .OrderByDescending(r => r.Number)
            .Select(r => r.Id)
            .FirstAsync();
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    // Media's references, with a race test's hold run once a save's photo locks are taken, or inside a publish's check under
    // its post's lock (the one asked inside a transaction).
    private sealed class HookedMedia(IMediaReferences inner, PantryPressDbContext db, PostPhotoUsesIndexTests test) : IMediaReferences
    {
        public async Task<IReadOnlySet<MediaAssetId>> FindUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken)
        {
            var usable = await inner.FindUsableAsync(photos, cancellationToken);
            if (db.Database.CurrentTransaction is not null && test._publishUnderLock is { } hold)
            {
                await hold();
            }

            return usable;
        }

        public async Task<IReadOnlySet<MediaAssetId>> LockUsableAsync(IReadOnlyCollection<MediaAssetId> photos, CancellationToken cancellationToken)
        {
            var usable = await inner.LockUsableAsync(photos, cancellationToken);
            if (db.Database.CurrentTransaction is not null && test._afterPhotoLock is { } hold)
            {
                await hold();
            }

            return usable;
        }
    }

    // Where a photo is used, with a race test's hold run first: the delete asks this under the photo's lock.
    private sealed class HookedUses(IPhotoUses inner, PostPhotoUsesIndexTests test) : IPhotoUses
    {
        public async Task<IReadOnlyList<PhotoUse>> FindAsync(MediaAssetId photo, PhotoUseViewer viewer, CancellationToken cancellationToken)
        {
            if (test._deleteUnderLock is { } hold)
            {
                await hold();
            }

            return await inner.FindAsync(photo, viewer, cancellationToken);
        }
    }
}
