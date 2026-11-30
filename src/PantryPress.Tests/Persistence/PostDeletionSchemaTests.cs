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

// PP5.6: the day a post was deleted, against the schema the migration service applies. A deleted post releases its web
// address - the unique index counts only the posts that are not deleted - and only a draft is ever deleted, so a post
// readers have seen can never be hidden by one statement.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostDeletionSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int DuplicateIndexKey = 2601;
    private const int RollbackRefused = 51021;

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_deleted_post_comes_back_with_the_day_it_was_deleted()
    {
        var world = await _harness.SeedAsync("pds-read");
        var post = PostRows.NewDraft("pds-read");
        post.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);

        Assert.Equal(PostRows.Published, read.DeletedAt);
        Assert.Equal(PostStatus.Draft, read.Status);
    }

    // Each case breaks the deleted-date check alone, so the constraint that answers is the one under test.
    [Theory]
    [InlineData("[DeletedAt] = '2026-11-25T09:00:00+00:00'")]
    [InlineData("[Status] = 2, [FirstPublishedAt] = '2026-11-26T11:00:00+00:00'")]
    [InlineData("[Status] = 1, [ScheduledAt] = '2026-11-27T11:00:00+00:00'")]
    [InlineData("[Status] = 4, [FirstPublishedAt] = '2026-11-26T11:00:00+00:00'")]
    public async Task The_table_refuses_a_deleted_post_that_is_not_a_draft_made_before_it(string set)
    {
        var world = await _harness.SeedAsync("pds-check");
        var post = PostRows.NewDraft("pds-check");
        post.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, post, set));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostConfiguration.DeletedAtConstraintName, error.Message, StringComparison.Ordinal);
    }

    // A post taken down first is one no reader sees, so it may be in the trash (PP5.14).
    [Fact]
    public async Task The_table_keeps_a_deleted_post_that_was_taken_down_first()
    {
        var world = await _harness.SeedAsync("pds-down");
        var post = PostRows.NewDraft("pds-down");
        post.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await UpdateAsync(world.A.Id, post, "[Status] = 3, [FirstPublishedAt] = '2026-11-26T11:00:00+00:00'");

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(PostStatus.Unpublished, (await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id)).Status);
    }

    // Deleting a post releases its address: the whole point of the filtered index, so a blogger is never told an address
    // is taken by a post they can no longer see.
    [Fact]
    public async Task A_deleted_post_releases_its_address()
    {
        var world = await _harness.SeedAsync("pds-free");
        var deleted = PostRows.NewDraft("pds-free-slug");
        deleted.DeletedAt = PostRows.Published;
        var second = PostRows.NewDraft("pds-free-slug");
        var third = PostRows.NewDraft("pds-free-slug");
        third.DeletedAt = PostRows.Published;

        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(deleted, second, third));

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(3, await Db(scope).Set<Post>().CountAsync(p => p.Slug == "pds-free-slug"));
    }

    // And two posts that are not deleted still cannot share one.
    [Fact]
    public async Task Two_posts_that_are_not_deleted_cannot_share_an_address()
    {
        var world = await _harness.SeedAsync("pds-clash");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(PostRows.NewDraft("pds-clash-slug")));

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => _harness.ChangeAsync(world.A.Id, db => db.Add(PostRows.NewDraft("pds-clash-slug"))));

        var sql = Assert.IsType<SqlException>(error.InnerException);
        Assert.Equal(DuplicateIndexKey, sql.Number);
        Assert.Contains($"'{PostConfiguration.SlugIndexName}'", sql.Message, StringComparison.Ordinal);
    }

    // Putting a post back into an address another post took is refused by the index itself, not only by the save's own
    // check: two requests racing cannot both come back to one address.
    [Fact]
    public async Task Putting_a_post_back_into_a_taken_address_is_refused_by_the_index()
    {
        var world = await _harness.SeedAsync("pds-restore");
        var gone = PostRows.NewDraft("pds-restore-slug");
        gone.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(gone, PostRows.NewDraft("pds-restore-slug")));

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, gone, "[DeletedAt] = NULL"));

        Assert.Equal(DuplicateIndexKey, error.Number);
        Assert.Contains(PostConfiguration.SlugIndexName, error.Message, StringComparison.Ordinal);
    }

    // The indexes as the migration made them, not as the model says: a hand edit of the migration alone would show here.
    [Fact]
    public async Task The_migrated_indexes_are_the_filtered_unique_one_and_the_lists()
    {
        await using var scope = _harness.Scope();

        var indexes = await Db(scope).Database.SqlQueryRaw<IndexRow>(
            "SELECT i.[name] AS [Name], CAST(i.[is_unique] AS int) AS [Unique], i.[filter_definition] AS [Filter], "
            + "STUFF((SELECT ',' + c.[name] FROM sys.index_columns ic "
            + "  JOIN sys.columns c ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id] "
            + "  WHERE ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id] AND ic.[is_included_column] = 0 "
            + "  ORDER BY ic.[key_ordinal] FOR XML PATH('')), 1, 1, '') AS [Columns] "
            + "FROM sys.indexes i WHERE i.[object_id] = OBJECT_ID(N'dbo.Posts') AND i.[name] IS NOT NULL").ToListAsync();

        var slug = Assert.Single(indexes, i => i.Name == PostConfiguration.SlugIndexName);
        Assert.Equal(("SiteId,Slug", 1, "([DeletedAt] IS NULL)"), (slug.Columns, slug.Unique, slug.Filter));

        var list = Assert.Single(indexes, i => i.Name == PostConfiguration.ListIndexName);
        Assert.Equal(("SiteId,UpdatedAt,Id", 0, null), (list.Columns, list.Unique, list.Filter));
    }

    // What the migration does, and in which order: the unique index is dropped before the column it is then filtered on
    // exists, and nothing destructive happens.
    [Fact]
    public void The_migration_adds_a_column_two_indexes_and_a_check()
    {
        var up = new PantryPress.MigrationService.Migrations.PostDeletion().UpOperations;

        Assert.Equal(PostConfiguration.SlugIndexName, Assert.IsType<DropIndexOperation>(up[0]).Name);
        Assert.Equal(nameof(Post.DeletedAt), Assert.IsType<AddColumnOperation>(up[1]).Name);
        Assert.Equal(PostConfiguration.ListIndexName, Assert.IsType<CreateIndexOperation>(up[2]).Name);

        var slug = Assert.IsType<CreateIndexOperation>(up[3]);
        Assert.Equal((PostConfiguration.SlugIndexName, true, PostConfiguration.LiveSlugFilter), (slug.Name, slug.IsUnique, slug.Filter));
        Assert.Equal(PostConfiguration.DeletedAtConstraintName, Assert.IsType<AddCheckConstraintOperation>(up[4]).Name);
        Assert.Equal(5, up.Count);
    }

    // Rolling the migration back refuses while any post is in the trash, before it drops anything: the unfiltered index it
    // puts back could not be built, and every deleted post would come back to the blogger who threw it away. Run inside a
    // transaction that is rolled back, so the shared database keeps its column.
    [Fact]
    public async Task Rolling_back_refuses_while_a_post_is_in_the_trash()
    {
        var down = new PantryPress.MigrationService.Migrations.PostDeletion().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);

        // Held from the check to the drop, so no post is deleted between them.
        Assert.Contains("[Posts] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[DeletedAt] IS NOT NULL", guard.Sql, StringComparison.Ordinal);

        var world = await _harness.SeedAsync("pds-rollback");
        var post = PostRows.NewDraft("pds-rollback");
        post.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(RollbackRefused, error.Number);
        await transaction.RollbackAsync();
    }

    // The guard's other side: with nothing in the trash it lets the rollback through. Every deleted post in the shared
    // database is taken out of the trash inside a transaction that is rolled back, so the other tests' posts come back.
    // Each is given its own id as its address at the same time - a GUID's text is a well-formed address - because two of
    // them may be sharing one, which is the whole point of the filtered index, and the unfiltered one would refuse them.
    [Fact]
    public async Task Rolling_back_proceeds_when_the_trash_is_empty()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostDeletion().DownOperations[0]);
        var world = await _harness.SeedAsync("pds-rollback-empty");
        var post = PostRows.NewDraft("pds-rollback-empty");
        post.DeletedAt = PostRows.Published;
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();

        await db.ExecuteSqlRawAsync(
            "UPDATE [Posts] SET [DeletedAt] = NULL, [Slug] = LOWER(CONVERT(nvarchar(36), [Id])) WHERE [DeletedAt] IS NOT NULL");
        await db.ExecuteSqlRawAsync(guard.Sql);
        await transaction.RollbackAsync();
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

    private sealed record IndexRow(string Name, int Unique, string? Filter, string Columns);
}
