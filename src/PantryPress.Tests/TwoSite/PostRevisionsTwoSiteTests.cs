using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.4: a post revision is site-owned and append-only, in the two-site world (tenancy.md, "Two-site test"). It owes the
// floor - for an append-only type, reads keep to the site and every change or removal is refused, whoever's row it is - and
// its own paths owe the rest: the raw query that locks a post and every revision read see only the entered site's rows; a
// save, a list, a comparison, and a restore of another site's post are answered exactly like an unknown one; a revision id
// of A's is no revision of B's post; and two sites holding the very same ids save, number, and keep their history apart.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRevisionsTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_revision_is_isolated_and_append_only()
    {
        var world = await SeedAsync("prs-iso");

        await TwoSiteChecks.AssertAppendOnlySiteOwnedIsolatedAsync<PostRevision>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost();
                db.Add(post);
                var revision = PostRevisionSchemaTests.NewRevision(post.Id, 1, """{"title":"Lemon tart"}""");
                db.Add(revision);
                return Task.FromResult(revision);
            },
            set => set.SetProperty(r => r.Kind, PostRevisionKind.Published),
            nameof(PostRevision.Snapshot),
            """{"title":"Changed"}""");
    }

    // The one raw query: the post read under its lock. Working as A, it finds A's post and never B's, whichever id it is
    // given.
    [Fact]
    public async Task The_locked_read_sees_only_the_entered_sites_post()
    {
        var world = await SeedAsync("prs-lock");
        var ids = new List<PostId>();

        await TwoSiteChecks.AssertReadPathIsolatedAsync<Post>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost();
                db.Add(post);
                ids.Add(post.Id);
                return Task.FromResult(post);
            },
            async services =>
            {
                var db = services.GetRequiredService<PantryPressDbContext>();
                var repository = services.GetRequiredService<PostRepository>();
                await using var transaction = await db.Database.BeginTransactionAsync();
                var keys = new List<object?[]>();
                foreach (var id in ids)
                {
                    if (await repository.FindLockedAsync(id, CancellationToken.None) is { } found)
                    {
                        keys.Add([found.SiteId, found.Id]);
                    }

                    if (await repository.FindAsync(id, CancellationToken.None) is { } read)
                    {
                        keys.Add([read.SiteId, read.Id]);
                    }
                }

                return keys;
            });
    }

    // The same ids on both sites, so the locked read is asked for exactly the id B has: as A it finds A's row, never B's.
    [Fact]
    public async Task The_locked_read_never_crosses_to_a_twin_with_the_same_id()
    {
        var world = await SeedAsync("prs-twin-lock");
        var id = new PostId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Titled(id, "A's tart")));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(Titled(id, "B's tart")));

        await using var scope = _harness.In(world.A.Id);
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var found = await scope.ServiceProvider.GetRequiredService<PostRepository>().FindLockedAsync(id, CancellationToken.None);

        Assert.Equal((world.A.Id, "A's tart"), (found!.SiteId, found.Title));
    }

    // The locked read takes one row lock on a hit and none on a miss (PP4.4's audit). A range lock - HOLDLOCK - would lock
    // the gap after the id asked for, up to the next key, which can be another site's post, so a save against B's id as A
    // would stall B's edits and time them. Read from the server's own lock table, within the read's transaction, so the
    // answer does not depend on how the shared database's sites happen to sort. B also holds a twin of A's post, the very
    // same id, so a query that lost its site would lock B's row as well and show two.
    [Fact]
    public async Task The_locked_read_locks_one_row_on_a_hit_and_none_on_a_miss()
    {
        var world = await SeedAsync("prs-gap");
        var mine = new PostId(Guid.NewGuid());
        var theirs = new PostId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Titled(mine, "A's tart")));
        await _harness.ChangeAsync(world.B.Id, db =>
        {
            db.Add(Titled(mine, "B's twin"));
            db.Add(Titled(theirs, "B's own", slug: "another-tart"));
        });

        await using var scope = _harness.In(world.A.Id);
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<PostRepository>();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.Null(await repository.FindLockedAsync(theirs, CancellationToken.None));
            Assert.Null(await repository.FindLockedAsync(new PostId(Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff")), CancellationToken.None));
            Assert.Empty(await PostKeyLocksAsync(db));
        }

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.NotNull(await repository.FindLockedAsync(mine, CancellationToken.None));
            Assert.Equal(["U"], await PostKeyLocksAsync(db));
        }
    }

    // Every revision read - the retry check by id, the latest of a kind, the highest number, one revision's snapshot, and a
    // page of history - goes through the site filter: working as A, each finds A's revisions and never B's.
    [Fact]
    public async Task The_revision_reads_see_only_the_entered_sites_revisions()
    {
        var world = await SeedAsync("prs-reads");
        var made = new List<PostRevision>();

        await TwoSiteChecks.AssertReadPathIsolatedAsync<PostRevision>(
            _harness.Services,
            world.A.Id,
            world.B.Id,
            db =>
            {
                var post = PostRows.NewPost();
                db.Add(post);
                var revision = PostRevisionSchemaTests.NewRevision(post.Id, 1, "{}");
                db.Add(revision);
                made.Add(revision);
                return Task.FromResult(revision);
            },
            async services =>
            {
                var revisions = services.GetRequiredService<PostRevisionRepository>();
                var site = services.GetRequiredService<ISiteContext>().Required;
                var keys = new List<object?[]>();
                foreach (var revision in made)
                {
                    if (await revisions.FindLandedAsync(revision.Id, revision.PostId, CancellationToken.None) is not null)
                    {
                        keys.Add([site, revision.Id]);
                    }

                    if (await revisions.FindLatestAsync(revision.PostId, PostRevisionKind.Draft, CancellationToken.None) is { } head)
                    {
                        keys.Add([site, head.Id]);
                    }

                    // The restore retry's read: the latest draft below a number (PP5.12).
                    if (await revisions.FindLatestAsync(
                        revision.PostId,
                        PostRevisionKind.Draft,
                        CancellationToken.None,
                        below: revision.Number + 1) is { } below)
                    {
                        keys.Add([site, below.Id]);
                    }

                    if (await revisions.FindContentAsync(revision.Id, revision.PostId, CancellationToken.None) is { } content)
                    {
                        keys.Add([site, content.Id]);
                    }

                    foreach (var listed in await revisions.ListAsync(revision.PostId, 10, null, CancellationToken.None))
                    {
                        keys.Add([site, listed.Id]);
                    }
                }

                return keys;
            });
    }

    // The retry check by id never meets another site's revision, even one with the very id a save minted - which would
    // make A answer B's number as its own - and the number and latest reads never see B's post's history.
    [Fact]
    public async Task The_retry_check_never_meets_another_sites_revision_with_the_same_id()
    {
        var world = await SeedAsync("prs-landed");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.B.Id, db => db.Add(post));
        var theirs = PostRevisionSchemaTests.NewRevision(post.Id, 5, "{}");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(theirs));

        await using var scope = _harness.In(world.A.Id);
        var revisions = scope.ServiceProvider.GetRequiredService<PostRevisionRepository>();

        Assert.Null(await revisions.FindLandedAsync(theirs.Id, post.Id, CancellationToken.None));
        Assert.Null(await revisions.FindLatestNumberAsync(post.Id, CancellationToken.None));
        Assert.Null(await revisions.FindLatestAsync(post.Id, PostRevisionKind.Draft, CancellationToken.None));
        Assert.Null(await revisions.FindLatestAsync(post.Id, PostRevisionKind.Draft, CancellationToken.None, below: 6));
        Assert.Null(await revisions.FindContentAsync(theirs.Id, post.Id, CancellationToken.None));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<PostRepository>().FindBylineAsync(post.Id, CancellationToken.None));
        Assert.Empty(await revisions.ListAsync(post.Id, 10, null, CancellationToken.None));
    }

    // Through the facade: A's post is answered to B exactly as a post that never existed is, on every one of the four
    // calls, and nothing of A's moves.
    [Fact]
    public async Task As_post_is_answered_to_B_like_a_post_that_never_existed()
    {
        var world = await SeedAsync("prs-facade");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var mine = Succeeded(await SaveAsync(world.A.Id, post.Id));
        var unknown = new PostId(Guid.NewGuid());

        var before = await RowAsync(world.A.Id, post.Id);

        // Asked with A's own row version, read as A, so nothing but the ownership check can refuse it.
        (Error? Asked, Error? Nothing)[] answers =
        [
            ((await SaveAsync(world.B.Id, post.Id, versionFrom: world.A.Id)).Error,
                (await SaveAsync(world.B.Id, unknown, versionFrom: world.A.Id)).Error),
            (await ListAsync(world.B.Id, post.Id), await ListAsync(world.B.Id, unknown)),
            (await CompareAsync(world.B.Id, post.Id, mine.Id), await CompareAsync(world.B.Id, unknown, mine.Id)),
            (await RestoreAsync(world.B.Id, post.Id, mine.Id, versionFrom: world.A.Id),
                await RestoreAsync(world.B.Id, unknown, mine.Id, versionFrom: world.A.Id)),
        ];

        foreach (var (asked, nothing) in answers)
        {
            Assert.Equal(PostErrors.PostNotFound, asked);
            Assert.Equal(nothing, asked);
        }

        // A restore is the one call that writes the post's row, so A's row is proved untouched, version and all.
        Assert.Equal(before, await RowAsync(world.A.Id, post.Id));
        Assert.Equal(1, await CountAsync(world.A.Id, post.Id));
        Assert.Equal(0, await CountAsync(world.B.Id, post.Id));
    }

    // A revision id of A's is no revision of B's own post: answered as an unknown id is, so an id says nothing about any
    // other site, and B's post is left alone.
    [Fact]
    public async Task As_revision_is_no_revision_of_Bs_post()
    {
        var world = await SeedAsync("prs-revision");
        var theirs = PostRows.NewPost();
        var mine = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(theirs));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(mine));
        var hers = Succeeded(await SaveAsync(world.A.Id, theirs.Id));
        var before = await TitleAsync(world.B.Id, mine.Id);

        Assert.Equal(PostErrors.RevisionNotFound, await RestoreAsync(world.B.Id, mine.Id, hers.Id));
        Assert.Equal(PostErrors.RevisionNotFound, await RestoreAsync(world.B.Id, mine.Id, Guid.NewGuid()));
        Assert.Equal(PostErrors.RevisionNotFound, await CompareAsync(world.B.Id, mine.Id, hers.Id));
        Assert.Equal(PostErrors.RevisionNotFound, await CompareToAsync(world.B.Id, mine.Id, hers.Id));

        Assert.Equal(before, await TitleAsync(world.B.Id, mine.Id));
        Assert.Equal(0, await CountAsync(world.B.Id, mine.Id));
        Assert.Equal(1, await CountAsync(world.A.Id, theirs.Id));
    }

    // Two sites holding the very same post id number their history apart, from one each, and each freezes its own words.
    [Fact]
    public async Task Twin_posts_are_numbered_and_frozen_per_site()
    {
        var world = await SeedAsync("prs-twin");
        var id = new PostId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Titled(id, "A's tart")));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(Titled(id, "B's tart")));

        var a = Succeeded(await SaveAsync(world.A.Id, id));
        var b = Succeeded(await SaveAsync(world.B.Id, id));

        Assert.Equal((1, 1), (a.Number, b.Number));
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal("A's tart", await FrozenTitleAsync(world.A.Id, a.Id));
        Assert.Equal("B's tart", await FrozenTitleAsync(world.B.Id, b.Id));
        Assert.Equal(1, await CountAsync(world.A.Id, id));
        Assert.Equal(1, await CountAsync(world.B.Id, id));
    }

    // A save is never a repeat of - nor coalesced into - another site's revision, even when the words and the ids are the
    // same on both sides: B's first save writes B's own revision.
    [Fact]
    public async Task A_save_is_never_a_repeat_of_another_sites_revision()
    {
        var world = await SeedAsync("prs-repeat");
        var id = new PostId(Guid.NewGuid());
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Titled(id, "The same words")));
        await _harness.ChangeAsync(world.B.Id, db => db.Add(Titled(id, "The same words")));
        var a = Succeeded(await SaveAsync(world.A.Id, id));

        var b = Succeeded(await SaveAsync(world.B.Id, id));

        Assert.Equal(PostRevisionSaveOutcome.Created, b.Outcome);
        Assert.NotEqual(a.Id, b.Id);

        // The same words, so the same hash: the hash alone never crosses a site, because every read is filtered first.
        await using var scope = _harness.In(world.B.Id);
        var theirs = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().SingleAsync(r => r.Id == new PostRevisionId(b.Id));
        Assert.Equal(world.B.Id, theirs.SiteId);
        Assert.Equal(1, theirs.Number);
    }

    // A comparison of two of A's revisions, asked for as B, is no comparison at all: neither side is read.
    [Fact]
    public async Task A_comparison_never_crosses_sites()
    {
        var world = await SeedAsync("prs-compare");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var first = Succeeded(await SaveAsync(world.A.Id, post.Id));

        await using var scope = _harness.In(world.B.Id);
        var (account, slug) = Caller(world.B.Id);
        var result = await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>().CompareAsync(
            account,
            slug,
            new ComparePostRevisionsRequest(post.Id, new PostRevisionId(first.Id), null),
            CancellationToken.None);

        Assert.Equal(PostErrors.PostNotFound, result.Error);
    }

    // Each site's owner is who asks for that site: the owner reaches every post, so a refusal is the site's alone.
    private readonly Dictionary<SiteId, SeededSite> _sites = [];

    private async Task<TwoSiteWorld> SeedAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        _sites[world.A.Id] = world.A;
        _sites[world.B.Id] = world.B;
        return world;
    }

    private (AccountId Account, string Slug) Caller(SiteId site) => (_sites[site].Owner, _sites[site].Slug);

    private static Post Titled(PostId id, string title, string slug = "lemon-tart")
    {
        var post = PostRows.NewPost(id, slug);
        post.Title = title;
        return post;
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<Result<PostRevisionSaved>> SaveAsync(SiteId site, PostId post, SiteId? versionFrom = null)
    {
        var version = await VersionAsync(versionFrom ?? site, post);
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .SaveDraftRevisionAsync(new SaveDraftRevisionRequest(post, version), CancellationToken.None);
    }

    // The row version as the site that has the post reads it, so a cross-site refusal is never the concurrency check's.
    // A post this site does not have has no version to read; eight bytes that are nobody's stand in.
    private async Task<byte[]> VersionAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .Where(p => p.Id == post).Select(p => p.Version).SingleOrDefaultAsync() ?? [1, 2, 3, 4, 5, 6, 7, 8];
    }

    private async Task<Error?> ListAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return (await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .ListAsync(account, slug, new ListPostRevisionsRequest(post), CancellationToken.None)).Error;
    }

    private async Task<Error?> CompareAsync(SiteId site, PostId post, Guid revision)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return (await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .CompareAsync(
                account,
                slug,
                new ComparePostRevisionsRequest(post, new PostRevisionId(revision), null),
                CancellationToken.None)).Error;
    }

    // The newer side of a comparison is looked up as the older side is.
    private async Task<Error?> CompareToAsync(SiteId site, PostId post, Guid revision)
    {
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return (await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .CompareAsync(
                account,
                slug,
                new ComparePostRevisionsRequest(post, null, new PostRevisionId(revision)),
                CancellationToken.None)).Error;
    }

    // tenancy.md rule 4: a caller's role is the entered site's. A slug naming another site - one the caller is a member of -
    // is a bug in the request's plumbing, never an answer about that site, so every call throws and neither site moves.
    [Fact]
    public async Task A_slug_naming_another_site_than_the_one_entered_throws_on_every_call()
    {
        var world = await SeedAsync("prs-slug");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var mine = Succeeded(await SaveAsync(world.A.Id, post.Id));
        var before = await RowAsync(world.A.Id, post.Id);
        var version = PostVersion.Write(await VersionAsync(world.A.Id, post.Id));

        await using (var scope = _harness.In(world.A.Id))
        {
            var facade = scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>();
            var posts = scope.ServiceProvider.GetRequiredService<IPostsFacade>();
            var revision = new PostRevisionId(mine.Id);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => facade.ListAsync(world.Shared, world.B.Slug, new ListPostRevisionsRequest(post.Id), CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => facade.CompareAsync(
                    world.Shared,
                    world.B.Slug,
                    new ComparePostRevisionsRequest(post.Id, revision, null),
                    CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => facade.RestoreAsync(
                    world.Shared,
                    world.B.Slug,
                    new RestorePostRevisionRequest(post.Id, revision, version),
                    CancellationToken.None));

            // The post's own routes ask the same question through the same PostCaller.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => posts.GetAsync(world.Shared, world.B.Slug, post.Id, CancellationToken.None));
        }

        Assert.Equal(before, await RowAsync(world.A.Id, post.Id));
        Assert.Equal(1, await CountAsync(world.A.Id, post.Id));
    }

    private async Task<Error?> RestoreAsync(SiteId site, PostId post, Guid revision, SiteId? versionFrom = null)
    {
        var version = await VersionAsync(versionFrom ?? site, post);
        await using var scope = _harness.In(site);
        var (account, slug) = Caller(site);
        return (await scope.ServiceProvider.GetRequiredService<IPostRevisionsFacade>()
            .RestoreAsync(
                account,
                slug,
                new RestorePostRevisionRequest(post, new PostRevisionId(revision), PostVersion.Write(version)),
                CancellationToken.None)).Error;
    }

    private async Task<int> CountAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .CountAsync(r => r.PostId == post);
    }

    private async Task<string> RowAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        var row = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
        return string.Join(
            " ",
            row.Title,
            row.Slug,
            row.Excerpt,
            row.SeoTitle,
            row.MetaDescription,
            row.CanonicalUrl,
            row.Status,
            row.UpdatedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToHexString(row.Version),
            row.Body);
    }

    private async Task<string> TitleAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .Where(p => p.Id == post).Select(p => p.Title).SingleAsync();
    }

    private async Task<string> FrozenTitleAsync(SiteId site, Guid revision)
    {
        await using var scope = _harness.In(site);
        var row = await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<PostRevision>()
            .AsNoTracking().SingleAsync(r => r.Id == new PostRevisionId(revision));
        return PostSnapshotJson.Read(row.SnapshotVersion, row.Snapshot).Title;
    }

    private static async Task<List<string>> PostKeyLocksAsync(PantryPressDbContext db) =>
        await db.Database.SqlQueryRaw<string>(
                "SELECT l.request_mode AS [Value] FROM sys.dm_tran_locks AS l "
                + "JOIN sys.partitions AS p ON p.hobt_id = l.resource_associated_entity_id "
                + "WHERE l.request_session_id = @@SPID AND l.resource_type = 'KEY' AND p.object_id = OBJECT_ID(N'[Posts]')")
            .ToListAsync();
}
