using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Media;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP6.1a: the photos a post names in the two-site world (tenancy.md, "Two-site test"), over ApiService and through the
// Worker's facade. Media's read is in the floor; B saves, restores, publishes, schedules, and submits with A's real, ready
// photo and hears exactly what an id nobody holds hears; a schedule's time come on B is missed for both alike; and the same id
// on both sites is each site's own - whichever one is ready, and whichever site the shared account is on. PP6.1b: the same of
// a post's featured and pinnable images.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostPhotosTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private TwoSiteHarness _harness = null!;

    // The API runs on the real clock, so the time asked for is a month from now.
    private string _date = string.Empty;

    public async Task InitializeAsync()
    {
        _harness = await TwoSiteHarness.CreateAsync(
            database,
            withApi: true,
            domainServices: services =>
            {
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.AddAccountPublishingEligibility();
                services.AddPostsWorker();
            });
        await using var scope = _harness.Scope();
        var now = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow;
        _date = PostScheduling.WriteDate(DateOnly.FromDateTime(now.UtcDateTime.AddDays(30)));
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Medias_read_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("ppt-floor");

        // The floor seeds A's photo and then B's, so each answered id's site is known by which was made first; a ready row
        // spells its own site in its blob's name.
        var made = new List<MediaAssetId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var photo = MediaAssetRows.NewReady(made.Count == 0 ? world.A.Id : world.B.Id);
                made.Add(photo.Id);
                db.Add(photo);
                return Task.FromResult(photo);
            },
            async services =>
            {
                var usable = await services.GetRequiredService<IMediaReferences>().FindUsableAsync(made, CancellationToken.None);
                return [.. usable.Select(id => new object?[] { made.IndexOf(id) == 0 ? world.A.Id : world.B.Id, id })];
            });
    }

    // The locking read a save asks for the photos it names anew (PP6.7) is in the floor too, inside a transaction as a save
    // asks it: working as A, only A's photo answers.
    [Fact]
    public async Task The_locking_read_is_in_the_floor()
    {
        var world = await _harness.SeedAsync("ppt-lock-floor");
        var made = new List<MediaAssetId>();
        await TwoSiteChecks.AssertReadPathIsolatedAsync<MediaAsset>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var photo = MediaAssetRows.NewReady(made.Count == 0 ? world.A.Id : world.B.Id);
                made.Add(photo.Id);
                db.Add(photo);
                return Task.FromResult(photo);
            },
            async services =>
            {
                await using var transaction = await services.GetRequiredService<PantryPressDbContext>().Database.BeginTransactionAsync();
                var usable = await services.GetRequiredService<IMediaReferences>().LockUsableAsync(made, CancellationToken.None);
                return [.. usable.Select(id => new object?[] { made.IndexOf(id) == 0 ? world.A.Id : world.B.Id, id })];
            });
    }

    // B's save naming A's photo id, holding its transaction open, locks nothing of A's: A's own delete of that photo goes ahead.
    [Fact]
    public async Task A_save_under_B_naming_As_photo_holds_up_nothing_of_As()
    {
        var world = await _harness.SeedAsync("ppt-lock-cross");
        var photo = MediaAssetRows.NewReady(world.A.Id);
        MediaAssetRows.Plant(photo, nameof(MediaAsset.CreatedByAccountId), world.A.Owner);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(photo));

        await using var b = _harness.In(world.B.Id);
        await using var transaction = await b.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.BeginTransactionAsync();
        Assert.Empty(await b.ServiceProvider.GetRequiredService<IMediaReferences>().LockUsableAsync([photo.Id], CancellationToken.None));

        await using var a = _harness.In(world.A.Id);
        var delete = a.ServiceProvider.GetRequiredService<IMediaLibraryFacade>()
            .DeleteAsync(world.A.Owner, world.A.Slug, photo.Id, CancellationToken.None);
        Assert.Same(delete, await Task.WhenAny(delete, Task.Delay(TimeSpan.FromSeconds(20))));
        Assert.True((await delete).IsSuccess, (await delete).Error?.Code);
    }

    // With no site entered there is no answer at all, rather than an empty one that would read as "none of these".
    [Fact]
    public async Task With_no_site_entered_the_read_throws()
    {
        await using var scope = _harness.Scope();
        var media = scope.ServiceProvider.GetRequiredService<IMediaReferences>();

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => media.FindUsableAsync([new MediaAssetId(Guid.NewGuid())], default));
        Assert.Contains("needs a site", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_other_sites_photo_is_no_photo_to_a_save()
    {
        var world = await _harness.SeedAsync("ppt-save");
        var (theirs, nobodys) = (await ReadyAsync(world.A), Guid.NewGuid());
        var onB = await CreateAsync(world.B, world.B.Owner, "plain");
        using var client = _harness.ClientFor(world.B.Owner);

        // A gallery's other photo is B's own and ready, so the one refused is all that is wrong with it.
        foreach (var gallery in new[] { (Guid?)null, await ReadyAsync(world.B) })
        {
            using var made = await PostAsync(client, world.B, Content("made", Body(theirs, gallery)));
            using var unmade = await PostAsync(client, world.B, Content("made", Body(nobodys, gallery)));
            await TwoSiteChecks.AssertIndistinguishableAsync(made, unmade, HttpStatusCode.BadRequest, "validation-failed");

            using var saved = await PutAsync(client, world.B, onB, Body(theirs, gallery));
            using var unsaved = await PutAsync(client, world.B, onB, Body(nobodys, gallery));
            await TwoSiteChecks.AssertIndistinguishableAsync(saved, unsaved, HttpStatusCode.BadRequest, "validation-failed");
        }

        Assert.Equal(onB.Version, VersionOf(await RowAsync(world.B, onB.Id)));
        await AssertOwnWorksAsync(world.A, theirs);
    }

    // The shared account owns B and writes on A: which photos it may name is decided by the site of the route, never by
    // where else it is a member.
    [Fact]
    public async Task A_member_of_both_sites_names_each_sites_photos_on_that_site_alone()
    {
        var world = await _harness.SeedAsync("ppt-shared");
        var (ofA, ofB) = (await ReadyAsync(world.A), await ReadyAsync(world.B));
        using var shared = _harness.ClientFor(world.Shared);

        foreach (var (site, own, other) in new[] { (world.A, ofA, ofB), (world.B, ofB, ofA) })
        {
            using var refused = await PostAsync(shared, site, Content("other", Body(other)));
            using var nobodys = await PostAsync(shared, site, Content("other", Body(Guid.NewGuid())));
            using var made = await PostAsync(shared, site, Content("own", Body(own)));

            await TwoSiteChecks.AssertIndistinguishableAsync(refused, nobodys, HttpStatusCode.BadRequest, "validation-failed");
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        }
    }

    [Fact]
    public async Task The_other_sites_photo_is_no_photo_to_a_restore()
    {
        var world = await _harness.SeedAsync("ppt-restore");
        var (theirs, nobodys) = (await ReadyAsync(world.A), Guid.NewGuid());
        var onB = await CreateAsync(world.B, world.B.Owner, "plain");
        var row = await RowAsync(world.B, onB.Id);
        var versions = new[] { theirs, nobodys }.Select((photo, i) => Planted(row, i + 2, photo)).ToList();
        await _harness.ChangeAsync(world.B.Id, db => db.AddRange(versions));
        using var client = _harness.ClientFor(world.B.Owner);

        using var first = await RestoreAsync(client, world.B, onB, versions[0]);
        using var second = await RestoreAsync(client, world.B, onB, versions[1]);

        await TwoSiteChecks.AssertIndistinguishableAsync(first, second, HttpStatusCode.BadRequest, "validation-failed");
        Assert.Equal(onB.Version, VersionOf(await RowAsync(world.B, onB.Id)));
    }

    // Planted, since no save lets one in: a post naming A's photo, and one naming nobody's, hear the same from each route that
    // would put it in front of readers, and neither moves.
    [Theory]
    [InlineData("publish")]
    [InlineData("schedule")]
    [InlineData("submit")]
    public async Task The_other_sites_photo_is_no_photo_to_anything_that_would_show_it(string route)
    {
        var world = await _harness.SeedAsync("ppt-" + route);
        await ConfirmAsync(world.B.Owner);
        var theirs = await PlantAsync(world.B, "theirs", await ReadyAsync(world.A));
        var nobodys = await PlantAsync(world.B, "nobodys", Guid.NewGuid());
        using var client = _harness.ClientFor(world.B.Owner);

        using var first = await SendAsync(client, world.B, theirs, route);
        using var second = await SendAsync(client, world.B, nobodys, route);

        await TwoSiteChecks.AssertIndistinguishableAsync(first, second, HttpStatusCode.Conflict, PostErrors.PostNotReady.Code);
        foreach (var post in new[] { theirs, nobodys })
        {
            Assert.Equal(post.Version, (await RowAsync(world.B, post.Id.Value)).Version);
        }

        // The photo alone is what was wrong: the same post naming B's own is taken.
        var own = await PlantAsync(world.B, "own", await ReadyAsync(world.B));
        using var taken = await SendAsync(client, world.B, own, route);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
    }

    // A draft holding A's id from before anything checked: saved, emptied of it, and refused it again exactly as one holding an
    // id nobody holds, so what the post already names is never a way to ask what A has.
    [Fact]
    public async Task A_post_already_naming_the_other_sites_photo_is_saved_exactly_as_one_naming_nobodys()
    {
        var world = await _harness.SeedAsync("ppt-kept");
        using var client = _harness.ClientFor(world.B.Owner);
        var refusals = new List<HttpResponseMessage>();
        foreach (var (slug, photo) in new[] { ("theirs", await ReadyAsync(world.A)), ("nobodys", Guid.NewGuid()) })
        {
            var post = await PlantAsync(world.B, slug, photo);
            var kept = await SavedAsync(client, world.B, post, Body(photo, await ReadyAsync(world.B)));
            var emptied = await SavedAsync(client, world.B, kept, PostRows.Input("Zest first."));
            refusals.Add(await PutAsync(client, world.B, emptied, Body(photo)));
        }

        await TwoSiteChecks.AssertIndistinguishableAsync(refusals[0], refusals[1], HttpStatusCode.BadRequest, "validation-failed");
        refusals.ForEach(r => r.Dispose());
    }

    // An approval, and the readiness that names the place: the same for both, whatever the photo is on A.
    [Fact]
    public async Task The_other_sites_photo_is_no_photo_to_an_approval_or_to_readiness()
    {
        var world = await _harness.SeedAsync("ppt-approve");
        await ConfirmAsync(world.B.Owner);
        var photos = new[] { await ReadyAsync(world.A), Guid.NewGuid() };
        using var client = _harness.ClientFor(world.B.Owner);
        var answers = new List<HttpResponseMessage>();
        var items = new List<IReadOnlyList<PostReadinessItem>>();
        for (var i = 0; i < photos.Length; i++)
        {
            var post = await PlantAsync(world.B, "waiting-" + i, photos[i], p => (p.ReviewState, p.ReviewChangedAt) = (PostReviewState.Submitted, PostRows.Created));
            answers.Add(await SendAsync(client, world.B, post, "approve"));
            items.Add((await client.GetFromJsonAsync<PostReadiness>($"{Posts(world.B)}/{post.Id}/readiness", Web))!.Items);
        }

        await TwoSiteChecks.AssertIndistinguishableAsync(answers[0], answers[1], HttpStatusCode.Conflict, PostErrors.PostNotReady.Code);
        Assert.Equal(items[0], items[1]);
        Assert.Equal(
            [(PostReadinessCode.PhotoUnavailable, "body.doc.content[0].attrs.mediaId"), (PostReadinessCode.FeaturedImageMissing, "featuredImage")],
            items[0].Select(i => (i.Code, i.Path!)));
        answers.ForEach(a => a.Dispose());
    }

    // On the site entered, as the Worker enters it; the Worker's own delivery is PostScheduleWorkerTests'.
    [Fact]
    public async Task A_schedules_time_come_is_missed_for_the_other_sites_photo_as_for_nobodys()
    {
        var world = await _harness.SeedAsync("ppt-due");
        await ConfirmAsync(world.B.Owner);
        var at = new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);
        var outcomes = new List<ScheduledPublishOutcome>();
        foreach (var (slug, photo) in new[]
        {
            ("theirs", await ReadyAsync(world.A)), ("nobodys", Guid.NewGuid()), ("own", await ReadyAsync(world.B)),
        })
        {
            var post = await PlantAsync(world.B, slug, photo, p => (p.Status, p.ScheduledAt) = (PostStatus.Scheduled, at));
            await using var scope = _harness.In(world.B.Id);
            outcomes.Add(await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, at, world.B.Owner.Value), default));
        }

        Assert.Equal(
            [ScheduledPublishOutcome.MissedNotReady, ScheduledPublishOutcome.MissedNotReady, ScheduledPublishOutcome.Published],
            outcomes);
    }

    // Twins: one id on both sites, ready on A and refused on B. A names its own; B hears that the photo is not one it can use;
    // and the other way round once their states are swapped.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_id_on_both_sites_is_each_sites_own(bool readyOnA)
    {
        var world = await _harness.SeedAsync("ppt-twin");
        var id = new MediaAssetId(Guid.NewGuid());
        var (ready, refused) = readyOnA ? (world.A, world.B) : (world.B, world.A);
        await _harness.ChangeAsync(ready.Id, db => db.Add(MediaAssetRows.NewReady(ready.Id, id)));
        await _harness.ChangeAsync(refused.Id, db => db.Add(MediaAssetRows.NewIn(refused.Id, MediaStatus.Rejected, id)));

        await AssertOwnWorksAsync(ready, id.Value);
        await ConfirmAsync(refused.Owner);
        using var client = _harness.ClientFor(refused.Owner);
        using var here = await PostAsync(client, refused, Content("twin", Body(id.Value)));
        using var nobodys = await PostAsync(client, refused, Content("twin", Body(Guid.NewGuid())));
        await TwoSiteChecks.AssertIndistinguishableAsync(here, nobodys, HttpStatusCode.BadRequest, "validation-failed");

        // To a restore and to readiness as well: what the twin is on the other site never answers for it here.
        var plain = await CreateAsync(refused, refused.Owner, "plain");
        var version = Planted(await RowAsync(refused, plain.Id), 2, id.Value);
        await _harness.ChangeAsync(refused.Id, db => db.Add(version));
        using var restored = await RestoreAsync(client, refused, plain, version);
        Assert.Equal(HttpStatusCode.BadRequest, restored.StatusCode);

        var planted = await PlantAsync(refused, "planted", id.Value);
        var readiness = await client.GetFromJsonAsync<PostReadiness>($"{Posts(refused)}/{planted.Id}/readiness", Web);
        Assert.Contains(readiness!.Items, i => i.Code == PostReadinessCode.PhotoUnavailable);
        using var published = await SendAsync(client, refused, planted, "publish");
        Assert.Equal(PostErrors.PostNotReady.Code, await published.CodeAsync());
    }

    // ---- The featured and pinnable images (PP6.1b) ----

    // B makes and saves a post with A's real, ready photo as either image, and hears exactly what an id nobody holds hears.
    [Theory]
    [InlineData("featured")]
    [InlineData("pinnable")]
    public async Task The_other_sites_photo_is_no_image_to_a_save(string which)
    {
        var world = await _harness.SeedAsync("ppt-image-save");
        var (theirs, nobodys) = (await ReadyAsync(world.A), Guid.NewGuid());
        var onB = await CreateAsync(world.B, world.B.Owner, "plain");
        using var client = _harness.ClientFor(world.B.Owner);

        using var made = await PostAsync(client, world.B, WithImage(PostRows.Content(slug: "made"), which, theirs));
        using var unmade = await PostAsync(client, world.B, WithImage(PostRows.Content(slug: "made"), which, nobodys));
        await TwoSiteChecks.AssertIndistinguishableAsync(made, unmade, HttpStatusCode.BadRequest, "validation-failed");

        var save = PostRows.Content(slug: onB.Slug, authorId: onB.AuthorId);
        using var saved = await PutAsync(client, world.B, onB.Id, onB.Version, WithImage(save, which, theirs));
        using var unsaved = await PutAsync(client, world.B, onB.Id, onB.Version, WithImage(save, which, nobodys));
        await TwoSiteChecks.AssertIndistinguishableAsync(saved, unsaved, HttpStatusCode.BadRequest, "validation-failed");

        Assert.Equal(onB.Version, VersionOf(await RowAsync(world.B, onB.Id)));
        Assert.Equal(PostImages.None, (await RowAsync(world.B, onB.Id)).Images());
        await AssertOwnImageWorksAsync(world.A, which, theirs);
    }

    // A post of B's holding A's id as either image - planted, as one from before any check could be - is told exactly what
    // one holding an id nobody has is: by readiness, a publish, a schedule, a submission, and an approval.
    [Theory]
    [InlineData("featured")]
    [InlineData("pinnable")]
    public async Task The_other_sites_photo_is_no_image_to_readiness_a_publish_or_an_approval(string which)
    {
        var world = await _harness.SeedAsync("ppt-image-publish");
        await ConfirmAsync(world.B.Owner);
        var (theirs, nobodys, own) = (await ReadyAsync(world.A), Guid.NewGuid(), await ReadyAsync(world.B));
        using var client = _harness.ClientFor(world.B.Owner);

        var readiness = new List<IReadOnlyList<PostReadinessItem>>();
        foreach (var route in new[] { "publish", "schedule", "submit", "approve" })
        {
            var answers = new List<HttpResponseMessage>();
            var planted = new List<Post>();
            foreach (var (slug, photo) in new[] { ($"theirs-{route}", theirs), ($"nobodys-{route}", nobodys) })
            {
                var post = await PlantAsync(world.B, slug, own, p =>
                {
                    p.SetImages(Images(which, photo, own));
                    if (route == "approve")
                    {
                        (p.ReviewState, p.ReviewChangedAt) = (PostReviewState.Submitted, PostRows.Created);
                    }
                });
                planted.Add(post);
                readiness.Add((await client.GetFromJsonAsync<PostReadiness>($"{Posts(world.B)}/{post.Id}/readiness", Web))!.Items);
                answers.Add(await SendAsync(client, world.B, post, route));
            }

            await TwoSiteChecks.AssertIndistinguishableAsync(answers[0], answers[1], HttpStatusCode.Conflict, PostErrors.PostNotReady.Code);
            foreach (var post in planted)
            {
                Assert.Equal(VersionOf(post), VersionOf(await RowAsync(world.B, post.Id.Value)));
            }

            answers.ForEach(a => a.Dispose());
        }

        Assert.All(readiness, items => Assert.Equal(readiness[0], items));
        Assert.Equal([(PostReadinessCode.PhotoUnavailable, $"{which}Image.mediaId")], readiness[0].Select(i => (i.Code, i.Path!)));
    }

    // A schedule's time come on B is missed for A's photo as an image exactly as for nobody's, and publishes B's own.
    [Theory]
    [InlineData("featured")]
    [InlineData("pinnable")]
    public async Task A_schedules_time_come_is_missed_for_the_other_sites_photo_as_an_image(string which)
    {
        var world = await _harness.SeedAsync("ppt-image-due");
        await ConfirmAsync(world.B.Owner);
        var at = new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);
        var own = await ReadyAsync(world.B);
        var outcomes = new List<ScheduledPublishOutcome>();
        foreach (var (slug, photo) in new[] { ("theirs", await ReadyAsync(world.A)), ("nobodys", Guid.NewGuid()), ("own", own) })
        {
            var post = await PlantAsync(world.B, slug, own, p =>
            {
                p.SetImages(Images(which, photo, own));
                (p.Status, p.ScheduledAt) = (PostStatus.Scheduled, at);
            });
            await using var scope = _harness.In(world.B.Id);
            outcomes.Add(await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
                .PublishDueAsync(new PostScheduleDueMessage(post.Id.Value, at, world.B.Owner.Value), default));
        }

        Assert.Equal(
            [ScheduledPublishOutcome.MissedNotReady, ScheduledPublishOutcome.MissedNotReady, ScheduledPublishOutcome.Published],
            outcomes);
    }

    // A post of B's already holding A's id as an image: kept, moved into the body, taken out, and refused when put back,
    // exactly as one holding an id nobody holds - so what the post already names is never a way to ask what A has.
    [Fact]
    public async Task A_post_already_naming_the_other_sites_photo_as_an_image_is_saved_exactly_as_one_naming_nobodys()
    {
        var world = await _harness.SeedAsync("ppt-image-kept");
        var own = await ReadyAsync(world.B);
        using var client = _harness.ClientFor(world.B.Owner);
        var refusals = new List<HttpResponseMessage>();
        foreach (var (slug, photo) in new[] { ("theirs", await ReadyAsync(world.A)), ("nobodys", Guid.NewGuid()) })
        {
            var post = await PlantAsync(world.B, slug, own, p => p.SetImages(new PostImages(new PostImage(photo, "Kept"), null)));
            PostContent Save(PostDetail at, BlockDocumentInput body, Guid? featured) =>
                PostRows.Content(slug: at.Slug, body: body, authorId: at.AuthorId) with
                {
                    FeaturedImage = featured is { } id ? PostRows.Image(id) : null,
                };

            var kept = await SavedAsync(PutAsync(
                client, world.B, post.Id.Value, VersionOf(post),
                PostRows.Content(slug: post.Slug, body: Body(own), authorId: post.AuthorAccountId!.Value.Value) with
                {
                    FeaturedImage = PostRows.Image(photo),
                }));
            var moved = await SavedAsync(PutAsync(client, world.B, kept.Id, kept.Version, Save(kept, Body(photo), featured: null)));
            var emptied = await SavedAsync(PutAsync(client, world.B, moved.Id, moved.Version, Save(moved, PostRows.Input("Zest first."), featured: null)));
            refusals.Add(await PutAsync(client, world.B, emptied.Id, emptied.Version, Save(emptied, PostRows.Input("Zest first."), photo)));
        }

        await TwoSiteChecks.AssertIndistinguishableAsync(refusals[0], refusals[1], HttpStatusCode.BadRequest, "validation-failed");
        refusals.ForEach(r => r.Dispose());
    }

    // Twins: one id on both sites, ready on one and refused on the other. Each site's post may hold it as either image only
    // where it is ready: refused on create, and told by readiness and a publish, as an id nobody holds is.
    [Theory]
    [InlineData(true, "featured")]
    [InlineData(false, "featured")]
    [InlineData(true, "pinnable")]
    [InlineData(false, "pinnable")]
    public async Task The_same_id_on_both_sites_is_each_sites_own_image(bool readyOnA, string which)
    {
        var world = await _harness.SeedAsync("ppt-image-twin");
        var id = new MediaAssetId(Guid.NewGuid());
        var (ready, refused) = readyOnA ? (world.A, world.B) : (world.B, world.A);
        await _harness.ChangeAsync(ready.Id, db => db.Add(MediaAssetRows.NewReady(ready.Id, id)));
        await _harness.ChangeAsync(refused.Id, db => db.Add(MediaAssetRows.NewIn(refused.Id, MediaStatus.Rejected, id)));

        await AssertOwnImageWorksAsync(ready, which, id.Value);
        await ConfirmAsync(refused.Owner);
        using var client = _harness.ClientFor(refused.Owner);
        using var here = await PostAsync(client, refused, WithImage(PostRows.Content(slug: "twin"), which, id.Value));
        using var nobodys = await PostAsync(client, refused, WithImage(PostRows.Content(slug: "twin"), which, Guid.NewGuid()));
        await TwoSiteChecks.AssertIndistinguishableAsync(here, nobodys, HttpStatusCode.BadRequest, "validation-failed");

        var own = await ReadyAsync(refused);
        var planted = await PlantAsync(refused, "planted", own, p => p.SetImages(Images(which, id.Value, own)));
        var readiness = await client.GetFromJsonAsync<PostReadiness>($"{Posts(refused)}/{planted.Id}/readiness", Web);
        Assert.Equal([(PostReadinessCode.PhotoUnavailable, $"{which}Image.mediaId")], readiness!.Items.Select(i => (i.Code, i.Path!)));
        using var published = await SendAsync(client, refused, planted, "publish");
        Assert.Equal(PostErrors.PostNotReady.Code, await published.CodeAsync());
    }

    // A post's images with this photo as the one named; the other, for a pinnable one, the site's own ready photo, so no
    // other item is in the way.
    private static PostImages Images(string which, Guid photo, Guid own) => which == "featured"
        ? new PostImages(new PostImage(photo, "A slice"), null)
        : new PostImages(new PostImage(own, "Ours"), new PostImage(photo, "Pin it"));

    // The image is a real one where it belongs: saved as either image, read back, and published with it there.
    private async Task AssertOwnImageWorksAsync(SeededSite site, string which, Guid photo)
    {
        await ConfirmAsync(site.Owner);
        using var client = _harness.ClientFor(site.Owner);
        using var made = await PostAsync(client, site, WithImage(PostRows.Content(slug: "own-" + which), which, photo));
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var post = (await made.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        Assert.Equal(new PostImage(photo, "A slice of lemon tart"), which == "featured" ? post.FeaturedImage : post.PinnableImage);
        using var published = await SendAsync(client, site, await RowAsync(site, post.Id), "publish");
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
    }

    private static PostContent WithImage(PostContent content, string which, Guid photo) => which == "featured"
        ? content with { FeaturedImage = PostRows.Image(photo) }
        : content with { PinnableImage = PostRows.Image(photo) };

    // The photo is a real one where it belongs: saved and published there, so a refusal elsewhere is about the site alone.
    private async Task AssertOwnWorksAsync(SeededSite site, Guid photo)
    {
        await ConfirmAsync(site.Owner);
        using var client = _harness.ClientFor(site.Owner);
        using var made = await PostAsync(client, site, Content("own", Body(photo)));
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var post = (await made.Content.ReadFromJsonAsync<PostDetail>(Web))!;
        using var published = await SendAsync(client, site, await RowAsync(site, post.Id), "publish");
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
    }

    private static string Posts(SeededSite site) => $"/api/v1/sites/{site.Slug}/posts";

    private static string VersionOf(Post row) => PostVersion.Write(row.Version);

    private static PostContent Content(string slug, BlockDocumentInput body) => PostRows.Content(slug: slug, body: body);

    private static BlockDocumentInput Body(Guid photo, Guid? beside = null) => BlockDocumentReaderTests.Input(BlockDocumentReaderTests.Doc(
        beside is { } other
            ? BlockDocumentReaderTests.Gallery(photo.ToString("D"), other.ToString("D"))
            : BlockDocumentReaderTests.Image(photo.ToString("D"))));

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, SeededSite site, PostContent content) =>
        client.PostAsJsonAsync(Posts(site), content, Web);

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, SeededSite site, PostDetail post, BlockDocumentInput body) =>
        PutAsync(client, site, post.Id, post.Version, PostRows.Content(slug: post.Slug, body: body, authorId: post.AuthorId));

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, SeededSite site, Guid post, string version, PostContent content) =>
        client.PutAsJsonAsync($"{Posts(site)}/{post:D}", new UpdatePostRequest(version, content), Web);

    private static Task<PostDetail> SavedAsync(HttpClient client, SeededSite site, Post post, BlockDocumentInput body) => SavedAsync(
        PutAsync(client, site, post.Id.Value, VersionOf(post), PostRows.Content(slug: post.Slug, body: body, authorId: post.AuthorAccountId!.Value.Value)));

    private static Task<PostDetail> SavedAsync(HttpClient client, SeededSite site, PostDetail post, BlockDocumentInput body) =>
        SavedAsync(PutAsync(client, site, post, body));

    private static async Task<PostDetail> SavedAsync(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private static Task<HttpResponseMessage> RestoreAsync(HttpClient client, SeededSite site, PostDetail post, PostRevision revision) =>
        client.PostAsJsonAsync(
            $"{Posts(site)}/{post.Id:D}/revisions/{revision.Id.Value:D}/restore",
            new RestorePostRevisionBody(post.Version),
            Web);

    // Every route reads its body as its own record; the schedule's extra fields are ignored by the other binders.
    private Task<HttpResponseMessage> SendAsync(HttpClient client, SeededSite site, Post post, string route) =>
        client.PostAsJsonAsync(
            $"{Posts(site)}/{post.Id}/{route}",
            new SchedulePostBody(
                VersionOf(post),
                _date,
                "12:00"),
            Web);

    private static PostRevision Planted(Post row, int number, Guid photo) => PostRevisionRules.NewRevision(
        new PostRevisionId(Guid.NewGuid()),
        row.Id,
        number,
        PostRevisionKind.Draft,
        PostSnapshotJson.Write(PostSnapshot.Of(row) with { Body = Document(photo) }),
        PostRows.Created);

    private static BlockDocument Document(Guid photo) => new([new ImageBlock(new BlockImage(photo, "A lemon tart"))]);

    private async Task<Guid> ReadyAsync(SeededSite site)
    {
        var photo = MediaAssetRows.NewReady(site.Id);
        await _harness.ChangeAsync(site.Id, db => db.Add(photo));
        return photo.Id.Value;
    }

    private async Task<Post> PlantAsync(SeededSite site, string slug, Guid photo, Action<Post>? shape = null)
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Draft;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = site.Owner;
        post.SetBody(Document(photo));
        shape?.Invoke(post);
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id.Value);
    }

    private async Task<PostDetail> CreateAsync(SeededSite site, AccountId account, string slug)
    {
        using var client = _harness.ClientFor(account);
        using var response = await PostAsync(client, site, PostRows.Content(slug: slug));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PostDetail>(Web))!;
    }

    private async Task<Post> RowAsync(SeededSite site, Guid post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == new PostId(post));
    }

    // An account row for a seeded account, its address confirmed; a second call for one already there does nothing.
    private async Task ConfirmAsync(AccountId account)
    {
        var email = $"photos-{account.Value:N}@example.com";
        await _harness.ChangeAsync(db =>
        {
            if (db.Set<ApplicationUser>().Any(u => u.Id == account.Value))
            {
                return;
            }

            db.Add(new ApplicationUser
            {
                Id = account.Value,
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                ConcurrencyStamp = Guid.NewGuid().ToString(),
            });
        });
    }
}
