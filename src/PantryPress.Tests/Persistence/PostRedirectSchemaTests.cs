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

// PP5.15: the redirects table and a post's "Updated on" date, against the schema the migration service applies. A
// redirect's old address has a post address's shape and compares byte for byte; one post has one redirect per old address,
// while two posts may each have left the same one; the date never comes before the post first went live; and rolling the
// migration back refuses while either holds anything.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRedirectSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int DuplicateIndexKey = 2601;
    private const int RedirectsRollbackRefused = 51024;
    private const int UpdatedOnRollbackRefused = 51025;

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_redirect_comes_back_as_it_was_written()
    {
        var world = await _harness.SeedAsync("prs-read");
        var post = PostRows.NewPost(slug: "prs-read-new");
        var redirect = Redirect(post.Id, "prs-read-old");
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(redirect);
        });

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<PostRedirect>().AsNoTracking().SingleAsync(r => r.Id == redirect.Id);

        Assert.Equal(
            ("prs-read-old", post.Id, PostRows.Published, world.A.Id),
            (read.FromSlug, read.PostId, read.CreatedAt, read.SiteId));
    }

    // The posts table's own shape, letter for letter: a full-width or accented letter is refused, never folded into ASCII.
    [Theory]
    [InlineData("")]
    [InlineData("Lemon-tart")]
    [InlineData("-lemon")]
    [InlineData("lemon-")]
    [InlineData("lemon--tart")]
    [InlineData("lemon tart")]
    [InlineData("lemon_tart")]
    [InlineData("lemon-tārt")]
    [InlineData("lemon-ｔart")]
    public async Task The_table_refuses_an_old_address_that_is_not_an_address(string from)
    {
        var world = await _harness.SeedAsync("prs-shape");
        var post = PostRows.NewDraft("prs-shape");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var error = await Assert.ThrowsAsync<SqlException>(() => InsertAsync(world.A.Id, post.Id, from));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostRedirectConfiguration.FromSlugShapeConstraintName, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_table_refuses_an_old_address_longer_than_a_post_address()
    {
        var world = await _harness.SeedAsync("prs-long");
        var post = PostRows.NewDraft("prs-long");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await Assert.ThrowsAsync<SqlException>(() => InsertAsync(world.A.Id, post.Id, new string('a', PostLimits.MaxSlugLength + 1)));
        await InsertAsync(world.A.Id, post.Id, new string('a', PostLimits.MaxSlugLength));
    }

    // One redirect per post and old address; two posts may each have left the same address at different times.
    [Fact]
    public async Task One_post_has_one_redirect_per_old_address_and_two_posts_may_share_one()
    {
        var world = await _harness.SeedAsync("prs-unique");
        var first = PostRows.NewDraft("prs-unique-1");
        var second = PostRows.NewDraft("prs-unique-2");
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(first, second));
        await InsertAsync(world.A.Id, first.Id, "prs-unique-old");
        await InsertAsync(world.A.Id, second.Id, "prs-unique-old");

        var error = await Assert.ThrowsAsync<SqlException>(() => InsertAsync(world.A.Id, first.Id, "prs-unique-old"));

        Assert.Equal(DuplicateIndexKey, error.Number);
        Assert.Contains(PostRedirectConfiguration.PostIndexName, error.Message, StringComparison.Ordinal);
    }

    // Restrict: a post a redirect leads to is never removed from under it (a post is only ever put in the trash).
    [Fact]
    public async Task A_post_with_a_redirect_cannot_be_deleted()
    {
        var world = await _harness.SeedAsync("prs-keep");
        var post = PostRows.NewDraft("prs-keep");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        await InsertAsync(world.A.Id, post.Id, "prs-keep-old");

        await using var scope = _harness.Scope();
        var error = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlAsync(
            $"DELETE FROM [Posts] WHERE [SiteId] = {world.A.Id.Value} AND [Id] = {post.Id.Value}"));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains("FK_Redirects_Posts_SiteId_PostId", error.Message, StringComparison.Ordinal);
    }

    // A post never published has no "Updated on" date, and one published has none before its first published date.
    [Theory]
    [InlineData("[UpdatedOn] = '2026-11-27T09:00:00+00:00'")]
    [InlineData("[Status] = 2, [FirstPublishedAt] = '2026-11-26T11:00:00+00:00', [UpdatedOn] = '2026-11-26T10:59:59+00:00'")]
    public async Task The_table_refuses_an_updated_on_date_before_the_post_went_live(string set)
    {
        var world = await _harness.SeedAsync("prs-updated");
        var post = PostRows.NewDraft("prs-updated");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, post, set));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostConfiguration.UpdatedOnConstraintName, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_table_keeps_an_updated_on_date_from_the_first_published_date_on()
    {
        var world = await _harness.SeedAsync("prs-updated-ok");
        var post = PostRows.NewPost(slug: "prs-updated-ok");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await UpdateAsync(world.A.Id, post, "[UpdatedOn] = [FirstPublishedAt]");
        await UpdateAsync(world.A.Id, post, "[UpdatedOn] = DATEADD(day, 1, [FirstPublishedAt])");

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(
            PostRows.Published.AddDays(1),
            (await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id)).UpdatedOn);
    }

    // The indexes as the migration made them: both led by the site, the unique one also standing for the post's key.
    [Fact]
    public async Task The_migrated_indexes_are_led_by_the_site()
    {
        await using var scope = _harness.Scope();

        var indexes = await Db(scope).Database.SqlQueryRaw<IndexRow>(
            "SELECT i.[name] AS [Name], CAST(i.[is_unique] AS int) AS [Unique], "
            + "STUFF((SELECT ',' + c.[name] FROM sys.index_columns ic "
            + "  JOIN sys.columns c ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id] "
            + "  WHERE ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id] AND ic.[is_included_column] = 0 "
            + "  ORDER BY ic.[key_ordinal] FOR XML PATH('')), 1, 1, '') AS [Columns] "
            + "FROM sys.indexes i WHERE i.[object_id] = OBJECT_ID(N'dbo.Redirects') AND i.[name] IS NOT NULL").ToListAsync();

        Assert.Equal(
            [("IX_Redirects_FromSlug", 0, "SiteId,FromSlug"), ("PK_Redirects", 1, "SiteId,Id"), ("UX_Redirects_Post", 1, "SiteId,PostId,FromSlug")],
            indexes.Select(i => (i.Name, i.Unique, i.Columns)).Order());
    }

    // What the migration does: a column, a table, a check, two indexes, and nothing destructive.
    [Fact]
    public void The_migration_adds_a_column_a_table_a_check_and_two_indexes()
    {
        var up = new PantryPress.MigrationService.Migrations.PostRedirects().UpOperations;

        Assert.Equal(nameof(Post.UpdatedOn), Assert.IsType<AddColumnOperation>(up[0]).Name);
        Assert.Equal(PostRedirectConfiguration.TableName, Assert.IsType<CreateTableOperation>(up[1]).Name);
        Assert.Equal(PostConfiguration.UpdatedOnConstraintName, Assert.IsType<AddCheckConstraintOperation>(up[2]).Name);
        Assert.Equal(PostRedirectConfiguration.FromSlugIndexName, Assert.IsType<CreateIndexOperation>(up[3]).Name);
        var unique = Assert.IsType<CreateIndexOperation>(up[4]);
        Assert.Equal((PostRedirectConfiguration.PostIndexName, true), (unique.Name, unique.IsUnique));
        Assert.Equal(5, up.Count);
    }

    // And back: once the guard lets it through, the table, the check, and the column go, and nothing else.
    [Fact]
    public void The_rollback_drops_the_table_the_check_and_the_column_and_nothing_else()
    {
        var down = new PantryPress.MigrationService.Migrations.PostRedirects().DownOperations;

        Assert.IsType<SqlOperation>(down[0]);
        Assert.Equal(PostRedirectConfiguration.TableName, Assert.IsType<DropTableOperation>(down[1]).Name);
        Assert.Equal(PostConfiguration.UpdatedOnConstraintName, Assert.IsType<DropCheckConstraintOperation>(down[2]).Name);
        Assert.Equal(nameof(Post.UpdatedOn), Assert.IsType<DropColumnOperation>(down[3]).Name);
        Assert.Equal(4, down.Count);
    }

    // Rolling back refuses while a redirect exists, before it drops anything: every old address would stop leading
    // anywhere. Run inside a transaction that is rolled back, so the shared database keeps its table.
    [Fact]
    public async Task Rolling_back_refuses_while_a_redirect_exists()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostRedirects().DownOperations[0]);
        Assert.Contains("[Redirects] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[Posts] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        var world = await _harness.SeedAsync("prs-rollback");
        var post = PostRows.NewDraft("prs-rollback");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        await InsertAsync(world.A.Id, post.Id, "prs-rollback-old");

        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(RedirectsRollbackRefused, error.Number);
        await transaction.RollbackAsync();
    }

    // And while a post holds an "Updated on" date, with no redirect anywhere; then with neither, it lets the rollback through.
    [Fact]
    public async Task Rolling_back_refuses_while_a_post_has_an_updated_on_date_and_proceeds_with_neither()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostRedirects().DownOperations[0]);
        var world = await _harness.SeedAsync("prs-rollback-date");
        var post = PostRows.NewPost(slug: "prs-rollback-date");
        post.UpdatedOn = PostRows.Published.AddDays(1);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();

        await db.ExecuteSqlRawAsync("DELETE FROM [Redirects]");
        var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(UpdatedOnRollbackRefused, error.Number);
        await transaction.RollbackAsync();

        await using var again = await db.BeginTransactionAsync();
        await db.ExecuteSqlRawAsync("DELETE FROM [Redirects]");
        await db.ExecuteSqlRawAsync("UPDATE [Posts] SET [UpdatedOn] = NULL WHERE [UpdatedOn] IS NOT NULL");
        await db.ExecuteSqlRawAsync(guard.Sql);
        await again.RollbackAsync();
    }

    private static PostRedirect Redirect(PostId post, string from) => new()
    {
        Id = new PostRedirectId(Guid.NewGuid()),
        FromSlug = from,
        PostId = post,
        CreatedAt = PostRows.Published,
    };

    private async Task InsertAsync(SiteId site, PostId post, string from)
    {
        await using var scope = _harness.Scope();
        await Db(scope).Database.ExecuteSqlAsync(
            $"INSERT INTO [Redirects] ([Id], [SiteId], [FromSlug], [PostId], [CreatedAt]) VALUES ({Guid.NewGuid()}, {site.Value}, {from}, {post.Value}, {PostRows.Published})");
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

    private sealed record IndexRow(string Name, int Unique, string Columns);
}
