using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Posts;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Persistence;

// PP5.17: the review workflow's columns against the schema the migration service applies. A review state no code knows is
// refused; a post waiting for review or returned says since when, and only such a post does; a note goes only with a post
// returned, and is never blank; a post set for later or in the trash waits for no one. A new site asks for no review, and
// rolling the migration back refuses while anything it would drop is held.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReviewSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int PostsRollbackRefused = 51026;
    private const int SitesRollbackRefused = 51027;
    private const string At = "'2026-11-30T09:00:00+00:00'";

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_post_returned_with_a_note_comes_back_exactly()
    {
        var world = await _harness.SeedAsync("prs-read");
        const string note = "  Shorter intro.\r\nAnd ü, 🍋, and a tab\there.  ";
        var post = PostRows.NewDraft("prs-read");
        post.ReviewState = PostReviewState.Returned;
        post.ReviewNote = note;
        post.ReviewChangedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);

        Assert.Equal((PostReviewState.Returned, note, (DateTimeOffset?)PostRows.Published), (read.ReviewState, read.ReviewNote, read.ReviewChangedAt));
    }

    [Fact]
    public async Task A_post_and_a_site_start_with_no_review()
    {
        var world = await _harness.SeedAsync("prs-default");
        var post = PostRows.NewDraft("prs-default");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);
        var required = await Db(scope).Database
            .SqlQuery<bool>($"SELECT [ReviewRequired] AS [Value] FROM [Sites] WHERE [Id] = {world.A.Id.Value}")
            .SingleAsync();

        Assert.Equal((PostReviewState.None, (string?)null, (DateTimeOffset?)null), (read.ReviewState, read.ReviewNote, read.ReviewChangedAt));
        Assert.False(required);
    }

    [Fact]
    public async Task The_table_refuses_a_review_state_no_code_knows()
    {
        var world = await _harness.SeedAsync("prs-state");
        var post = await DraftAsync(world.A.Id, "prs-state");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, post, $"[ReviewState] = 3, [ReviewChangedAt] = {At}"));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostConfiguration.ReviewStateConstraintName, error.Message, StringComparison.Ordinal);
    }

    // Each case breaks the review check alone, so the constraint that answers is the one under test.
    [Theory]
    [InlineData("[ReviewState] = 1")]
    [InlineData("[ReviewState] = 2")]
    [InlineData("[ReviewChangedAt] = " + At)]
    [InlineData("[ReviewNote] = N'Why'")]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At + ", [ReviewNote] = N'Why'")]
    [InlineData("[ReviewState] = 2, [ReviewChangedAt] = " + At + ", [ReviewNote] = N''")]
    [InlineData("[ReviewState] = 2, [ReviewChangedAt] = " + At + ", [ReviewNote] = N'   '")]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At + ", [Status] = 1, [ScheduledAt] = " + At)]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At + ", [DeletedAt] = " + At)]
    public async Task The_table_refuses_a_review_that_does_not_hang_together(string set)
    {
        var world = await _harness.SeedAsync("prs-check");
        var post = await DraftAsync(world.A.Id, "prs-check");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, post, set));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostConfiguration.ReviewConstraintName, error.Message, StringComparison.Ordinal);
    }

    // What the workflow writes: waiting on a draft and on a live post's update; returned with a note and without one.
    [Theory]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At)]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At + ", [Status] = 2, [FirstPublishedAt] = " + At)]
    [InlineData("[ReviewState] = 1, [ReviewChangedAt] = " + At + ", [Status] = 3, [FirstPublishedAt] = " + At)]
    [InlineData("[ReviewState] = 2, [ReviewChangedAt] = " + At)]
    [InlineData("[ReviewState] = 2, [ReviewChangedAt] = " + At + ", [ReviewNote] = N' Why '")]
    public async Task The_table_keeps_every_review_the_workflow_writes(string set)
    {
        var world = await _harness.SeedAsync("prs-keep");
        var post = await DraftAsync(world.A.Id, "prs-keep");

        await UpdateAsync(world.A.Id, post, set);
    }

    // The note's column holds the limit and not one more character.
    [Fact]
    public async Task A_note_past_its_limit_is_refused_not_cut()
    {
        var world = await _harness.SeedAsync("prs-long");
        var post = await DraftAsync(world.A.Id, "prs-long");
        await UpdateAsync(world.A.Id, post, $"[ReviewState] = 2, [ReviewChangedAt] = {At}, [ReviewNote] = REPLICATE(N'a', {PostLimits.MaxReviewNoteLength})");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(
            world.A.Id,
            post,
            $"[ReviewNote] = REPLICATE(CAST(N'a' AS nvarchar(max)), {PostLimits.MaxReviewNoteLength + 1})"));

        Assert.Contains(error.Number, new[] { 2628, 8152 });
    }

    // Rolling back refuses while a post is in review, or a site asks for it, before it drops anything. Run inside a
    // transaction that is rolled back, so the shared database keeps its columns.
    [Fact]
    public async Task Rolling_back_refuses_while_a_post_is_in_review_or_a_site_asks_for_it()
    {
        var guard = Guard();
        Assert.Contains("[Posts] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[Sites] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        var world = await _harness.SeedAsync("prs-rollback");
        var post = await DraftAsync(world.A.Id, "prs-rollback");
        await UpdateAsync(world.A.Id, post, $"[ReviewState] = 1, [ReviewChangedAt] = {At}");

        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
            Assert.Equal(PostsRollbackRefused, error.Number);
            await transaction.RollbackAsync();
        }

        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            await db.ExecuteSqlRawAsync("UPDATE [Posts] SET [ReviewState] = 0, [ReviewNote] = NULL, [ReviewChangedAt] = NULL");
            await db.ExecuteSqlRawAsync("UPDATE [Sites] SET [ReviewRequired] = 1 WHERE [Id] = {0}", world.A.Id.Value);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
            Assert.Equal(SitesRollbackRefused, error.Number);
            await transaction.RollbackAsync();
        }
    }

    // The guard's other side: with nothing in review anywhere, it lets the rollback through.
    [Fact]
    public async Task Rolling_back_proceeds_when_nothing_is_in_review()
    {
        var guard = Guard();
        var world = await _harness.SeedAsync("prs-rollback-empty");
        var post = await DraftAsync(world.A.Id, "prs-rollback-empty");
        await UpdateAsync(world.A.Id, post, $"[ReviewState] = 1, [ReviewChangedAt] = {At}");

        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();
        await db.ExecuteSqlRawAsync("UPDATE [Posts] SET [ReviewState] = 0, [ReviewNote] = NULL, [ReviewChangedAt] = NULL");
        await db.ExecuteSqlRawAsync("UPDATE [Sites] SET [ReviewRequired] = 0");
        await db.ExecuteSqlRawAsync(guard.Sql);
        await transaction.RollbackAsync();
    }

    private static SqlOperation Guard() =>
        Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostReview().DownOperations[0]);

    private async Task<Post> DraftAsync(SiteId site, string slug)
    {
        var post = PostRows.NewDraft(slug);
        await _harness.ChangeAsync(site, db => db.Add(post));
        return post;
    }

    private async Task UpdateAsync(SiteId site, Post post, string set)
    {
        await using var scope = _harness.Scope();
        await Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [Posts] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", post.Id.Value));
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
