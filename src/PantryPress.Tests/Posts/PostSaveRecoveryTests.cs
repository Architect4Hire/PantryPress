using Aspire.Hosting.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.MigrationService;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.6: what a post's save does when the database itself refuses it, or when a statement lands and its answer is lost.
// These are the paths no ordinary call reaches: a commit that landed and is retried, an address a second post took in the
// same moment, and a category taken off the blog while a post was being filed under it. A refusal is explained in words a
// blogger can act on, or it is a bug and the database's own failure is let out - never a blogger told to reload something
// reloading will not fix.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostSaveRecoveryTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly MovableClock _clock = new(Start);
    private TwoSiteHarness _harness = null!;
    private string _connection = null!;

    public async Task InitializeAsync()
    {
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: s => s.AddSingleton<IClock>(_clock));
        _connection = await database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName, CancellationToken.None)
            ?? throw new InvalidOperationException("The test database has no connection string.");
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // The retry of a create whose commit landed meets its own post, and makes no second one: the post's id and its first
    // revision's are both minted before the first attempt for exactly this.
    [Fact]
    public async Task A_create_whose_commit_landed_answers_with_that_post()
    {
        var world = await _harness.SeedAsync("psr-create");
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: fault.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = retrying.In(world.A.Id);
        var made = Succeeded(await Facade(scope).CreateAsync(
            world.A.Owner,
            world.A.Slug,
            PostRows.Content(slug: "psr-create"),
            CancellationToken.None));

        Assert.Equal(2, fault.Attempts);
        Assert.Equal("psr-create", made.Slug);
        Assert.NotEmpty(made.Version);
        Assert.Single(await RowsAsync(world.A.Id));

        // Its history is its own too: one revision, not two, and the answer names the one that landed.
        var revision = Assert.Single(await RevisionsAsync(world.A.Id, new PostId(made.Id)));
        Assert.Equal((revision.Id.Value, 1), (made.Revision!.Id, made.Revision.Number));
    }

    // The retry of a save whose commit landed finds the post already saying what the save asked, so it is a repeat: it
    // writes nothing more and answers the version the row holds, which the next save can be read by.
    [Fact]
    public async Task A_save_whose_commit_landed_answers_the_version_the_row_holds()
    {
        var world = await _harness.SeedAsync("psr-save");
        var post = PostRows.NewDraft("psr-save");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var version = await VersionAsync(_harness, world.A.Id, post.Id);
        var fault = new LandedCommitFault();
        await using var retrying = await TwoSiteHarness.CreateAsync(
            database,
            configure: fault.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = retrying.In(world.A.Id);
        var saved = Succeeded(await Facade(scope).UpdateAsync(
            world.A.Owner,
            world.A.Slug,
            post.Id,
            new UpdatePostRequest(version, PostRows.Content(title: "Landed", slug: "psr-save")),
            CancellationToken.None));

        Assert.Equal(2, fault.Attempts);
        Assert.Equal("Landed", saved.Title);
        Assert.NotEqual(version, saved.Version);
        Assert.Equal(saved.Version, await VersionAsync(_harness, world.A.Id, post.Id));

        // And the version it kept is the one that landed, named by the retry rather than written again.
        Assert.Single(await RevisionsAsync(world.A.Id, post.Id));
        Assert.Equal(PostRevisionSaveOutcome.Created, saved.Revision!.Outcome);
    }

    // A category taken off the blog as a create was filing a post under it: the filing row's key is gone, the database
    // refuses the save, and the blogger is told which word went - not that a post they were making had changed.
    [Fact]
    public async Task A_create_whose_word_vanished_names_the_word()
    {
        var world = await _harness.SeedAsync("psr-vanish");
        var term = await WordAsync(world.A.Id, "Desserts");
        var vanishing = new VanishingWord(_connection, world.A.Id.Value, term.Value);
        await using var racing = await TwoSiteHarness.CreateAsync(
            database,
            configure: vanishing.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = racing.In(world.A.Id);
        var refused = await Facade(scope).CreateAsync(
            world.A.Owner,
            world.A.Slug,
            PostRows.Content(slug: "psr-vanish", categoryIds: [term.Value]),
            CancellationToken.None);

        Assert.Equal(1, vanishing.Saves);
        AssertField(refused, "categoryIds[0]", PostMessages.UnknownCategory);
        Assert.Empty(await RowsAsync(world.A.Id));
    }

    // The same race on a save of a post that is there, where the post itself never moved: the word is named, and the post
    // is left exactly as it was.
    [Fact]
    public async Task A_save_whose_word_vanished_names_the_word_and_saves_nothing()
    {
        var world = await _harness.SeedAsync("psr-vanish-save");
        var term = await WordAsync(world.A.Id, "Desserts");
        var post = PostRows.NewDraft("psr-vanish-save");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var version = await VersionAsync(_harness, world.A.Id, post.Id);
        var vanishing = new VanishingWord(_connection, world.A.Id.Value, term.Value);
        await using var racing = await TwoSiteHarness.CreateAsync(
            database,
            configure: vanishing.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = racing.In(world.A.Id);
        var refused = await Facade(scope).UpdateAsync(
            world.A.Owner,
            world.A.Slug,
            post.Id,
            new UpdatePostRequest(version, PostRows.Content(title: "Filed", slug: "psr-vanish-save", categoryIds: [term.Value])),
            CancellationToken.None);

        AssertField(refused, "content.categoryIds[0]", PostMessages.UnknownCategory);
        var row = await RowAsync(world.A.Id, post.Id);
        Assert.Equal("Draft", row.Title);
        Assert.Equal(version, PostVersion.Write(row.Version));
    }

    // A second post taking the address between a create's check and its commit: an address the blogger chose is answered
    // as taken, and nothing is written.
    [Fact]
    public async Task An_address_taken_under_a_create_is_answered_as_taken()
    {
        var world = await _harness.SeedAsync("psr-race");
        var racing = new RacingPost(_connection, world.A.Id.Value, "psr-race");
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: racing.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = harness.In(world.A.Id);
        var refused = await Facade(scope).CreateAsync(
            world.A.Owner,
            world.A.Slug,
            PostRows.Content(slug: "psr-race"),
            CancellationToken.None);

        Assert.Equal(1, racing.Saves);
        Assert.Equal("post-slug-taken", refused.Error!.Code);
        Assert.Single(await RowsAsync(world.A.Id));
    }

    // The same race on an address nobody chose: the blogger typed a title, so being told to pick a different address
    // would be nonsense, and they are asked for one of their own instead.
    [Fact]
    public async Task An_address_taken_under_a_derived_one_asks_for_an_address()
    {
        var world = await _harness.SeedAsync("psr-race-derived");
        var racing = new RacingPost(_connection, world.A.Id.Value, "lemon-tart");
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: racing.Configure,
            domainServices: s => s.AddSingleton<IClock>(_clock));

        await using var scope = harness.In(world.A.Id);
        var refused = await Facade(scope).CreateAsync(
            world.A.Owner,
            world.A.Slug,
            PostRows.Content(slug: null),
            CancellationToken.None);

        AssertField(refused, "slug", PostMessages.SlugExhausted);
    }

    // A refusal nothing it can ask explains is a bug, so the database's own failure is let out rather than a blogger
    // being told to reload: here a check constraint broken by a clock that has gone backwards, which no reload fixes.
    [Fact]
    public async Task A_refusal_it_cannot_explain_is_let_out_as_the_bug_it_is()
    {
        var world = await _harness.SeedAsync("psr-bug");
        var post = PostRows.NewDraft("psr-bug");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        var version = await VersionAsync(_harness, world.A.Id, post.Id);

        // A save dated before the post was made breaks CK_Posts_UpdatedAt, which no validator sees and no reload mends.
        _clock.Now = PostRows.Created.AddDays(-1);

        await using var scope = _harness.In(world.A.Id);
        var failure = await Assert.ThrowsAnyAsync<DbUpdateException>(() => Facade(scope).UpdateAsync(
            world.A.Owner,
            world.A.Slug,
            post.Id,
            new UpdatePostRequest(version, PostRows.Content(title: "Before it was made", slug: "psr-bug")),
            CancellationToken.None));

        Assert.Contains("CK_Posts_UpdatedAt", failure.InnerException?.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("Draft", (await RowAsync(world.A.Id, post.Id)).Title);
    }

    private async Task<PostTermId> WordAsync(SiteId site, string name)
    {
        var term = new PostTerm
        {
            Id = new PostTermId(Guid.NewGuid()),
            Kind = PostTermKind.Category,
            Name = name,
            Slug = name.ToLowerInvariant(),
            CreatedAt = Start,
            UpdatedAt = Start,
        };
        await _harness.ChangeAsync(site, db => db.Add(term));
        return term.Id;
    }

    private async Task<Post> RowAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private async Task<IReadOnlyList<Post>> RowsAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<Post>().AsNoTracking().ToListAsync();
    }

    private async Task<IReadOnlyList<PostRevision>> RevisionsAsync(SiteId site, PostId post)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostRevision>().AsNoTracking().Where(r => r.PostId == post).ToListAsync();
    }

    private static async Task<string> VersionAsync(TwoSiteHarness harness, SiteId site, PostId post)
    {
        await using var scope = harness.In(site);
        return PostVersion.Write((await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post)).Version);
    }

    private static IPostsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostsFacade>();

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {result.Error.Title}");
        return result.Value;
    }

    private static void AssertField<T>(Result<T> result, string field, string message)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal("validation-failed", result.Error!.Code);
        Assert.Contains(message, result.Error.Fields[field]);
    }

    private sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateTimeOffset UtcNow => Now;
    }
}
