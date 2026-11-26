using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Posts;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Persistence;

// PP5.4 (POST-003): the post revisions table against the schema the migration service applies. A revision comes back
// exactly as written; beneath the context's guard, the table's trigger refuses every update and delete - raw SQL, as a bug
// or an operator's script would send it - and its checks and keys refuse what the facade would never write. A post that has
// a revision cannot be deleted, so its history never goes with it (PP5.6 owns the archive that replaces deleting one).
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostRevisionSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckOrReferenceViolation = 547;
    private const int CannotInsertNull = 515;
    private const int DuplicateIndexKey = 2601;
    private const int ImmutableRefusal = 51017;
    private const int RollbackRefused = 51018;
    private const string ForeignKeyName = "FK_PostRevisions_Posts_SiteId_PostId";

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_revision_comes_back_exactly_as_written()
    {
        var (site, post) = await SeedPostAsync("prv-whole");
        var revision = NewRevision(post.Id, 1, """{"title":"Lemon tart ½"}""");
        await _harness.ChangeAsync(site, db => db.Add(revision));

        await using var scope = _harness.In(site);
        var read = await Db(scope).Set<PostRevision>().AsNoTracking().SingleAsync(r => r.Id == revision.Id);

        Assert.Equal(site, read.SiteId);
        Assert.Equal(
            (revision.PostId, revision.Number, revision.Kind, revision.SnapshotVersion, revision.Snapshot, revision.CreatedAt),
            (read.PostId, read.Number, read.Kind, read.SnapshotVersion, read.Snapshot, read.CreatedAt));
        Assert.Equal(revision.ContentHash, read.ContentHash);
    }

    // A whole snapshot of a post with every block and every field of the wording corpus comes back byte for byte, so
    // nothing a revision holds depends on the column's collation or the server's code page.
    [Fact]
    public async Task A_whole_snapshot_comes_back_byte_for_byte()
    {
        var (site, post) = await SeedPostAsync("prv-bytes");
        var written = PostSnapshotOf(post);
        var revision = NewRevision(post.Id, 1, written);
        await _harness.ChangeAsync(site, db => db.Add(revision));

        await using var scope = _harness.In(site);
        var read = await Db(scope).Set<PostRevision>().AsNoTracking().SingleAsync(r => r.Id == revision.Id);

        Assert.Equal(written, read.Snapshot);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(written)), read.ContentHash);
    }

    // The trigger, past every .NET rule: an update of any column, the site's own key included, and a delete.
    [Theory]
    [InlineData("[Snapshot] = N'[]'")]
    [InlineData("[Kind] = 2")]
    [InlineData("[Number] = 9")]
    [InlineData("[CreatedAt] = SYSDATETIMEOFFSET()")]
    [InlineData("[ContentHash] = 0x00")]
    [InlineData("[SnapshotVersion] = [SnapshotVersion]")]
    [InlineData("[PostId] = [PostId]")]
    public async Task An_update_is_refused_by_the_database(string set)
    {
        var (site, revision) = await SeedRevisionAsync("prv-update");

        // The clause is the cases' own constant; the row's key goes as parameters.
        var error = await RefusedAsync(
            string.Concat("UPDATE [PostRevisions] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            site,
            revision.Id.Value);

        Assert.Equal(ImmutableRefusal, error.Number);
        await AssertUnchangedAsync(site, revision);
    }

    [Fact]
    public async Task A_delete_is_refused_by_the_database()
    {
        var (site, revision) = await SeedRevisionAsync("prv-delete");

        var error = await RefusedAsync("DELETE FROM [PostRevisions] WHERE [SiteId] = @site AND [Id] = @id", site, revision.Id.Value);

        Assert.Equal(ImmutableRefusal, error.Number);
        await AssertUnchangedAsync(site, revision);
    }

    // The trigger answers for the whole statement, so a delete that would reach many rows reaches none.
    [Fact]
    public async Task A_bulk_delete_reaches_no_row()
    {
        var (site, first) = await SeedRevisionAsync("prv-bulk");
        var second = NewRevision(first.PostId, 2, "{}");
        await _harness.ChangeAsync(site, db => db.Add(second));

        var error = await RefusedAsync("DELETE FROM [PostRevisions] WHERE [SiteId] = @site AND [Id] <> @id", site, Guid.Empty);

        Assert.Equal(ImmutableRefusal, error.Number);
        await AssertUnchangedAsync(site, first);
        await AssertUnchangedAsync(site, second);
    }

    // POST-003: a post that has a revision is kept; deleting it is refused, and its history stays.
    [Fact]
    public async Task A_post_with_a_revision_cannot_be_deleted()
    {
        var (site, post) = await SeedPostAsync("prv-keep");
        await _harness.ChangeAsync(site, db => db.Add(NewRevision(post.Id, 1, "{}")));

        var error = await RefusedAsync("DELETE FROM [Posts] WHERE [SiteId] = @site AND [Id] = @id", site, post.Id.Value);
        Assert.Equal(CheckOrReferenceViolation, error.Number);
        Assert.Contains(ForeignKeyName, error.Message, StringComparison.Ordinal);

        await using var scope = _harness.In(site);
        var db = Db(scope);
        Assert.True(await db.Set<Post>().AnyAsync(p => p.Id == post.Id));
        Assert.Equal(1, await db.Set<PostRevision>().CountAsync(r => r.PostId == post.Id));
    }

    // Through the context too: the delete reaches the database, and the key refuses it there.
    [Fact]
    public async Task A_post_with_a_revision_cannot_be_removed_through_the_context()
    {
        var (site, post) = await SeedPostAsync("prv-keep-ef");
        await _harness.ChangeAsync(site, db => db.Add(NewRevision(post.Id, 1, "{}")));

        await using var scope = _harness.In(site);
        var db = Db(scope);
        db.Remove(await db.Set<Post>().SingleAsync(p => p.Id == post.Id));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(CheckOrReferenceViolation, Assert.IsType<SqlException>(error.InnerException).Number);
    }

    // A revision under a post only the other site has is refused by the composite key, however the id is known.
    [Fact]
    public async Task A_revision_under_another_sites_post_is_refused()
    {
        var world = await _harness.SeedAsync("prv-other");
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.B.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var db = Db(scope);
        db.Add(NewRevision(post.Id, 1, "{}"));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sql = Assert.IsType<SqlException>(error.InnerException);
        Assert.Equal(CheckOrReferenceViolation, sql.Number);
        Assert.Contains(ForeignKeyName, sql.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_number_is_used_once_per_post()
    {
        var (site, first) = await SeedRevisionAsync("prv-number");

        await using var scope = _harness.In(site);
        var db = Db(scope);
        db.Add(NewRevision(first.PostId, first.Number, "{}"));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sql = Assert.IsType<SqlException>(error.InnerException);
        Assert.Equal(DuplicateIndexKey, sql.Number);
        Assert.Contains(PostRevisionConfiguration.NumberIndexName, sql.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> Refusals => new()
    {
        { "@number = 0", PostRevisionConfiguration.NumberConstraintName },
        { "@number = -1", PostRevisionConfiguration.NumberConstraintName },
        { "@kind = 0", PostRevisionConfiguration.KindConstraintName },
        { "@kind = 3", PostRevisionConfiguration.KindConstraintName },
        { "@version = 0", PostRevisionConfiguration.SnapshotVersionConstraintName },
        { "@snapshot = N'not json'", PostRevisionConfiguration.SnapshotConstraintName },
        { "@snapshot = N''", PostRevisionConfiguration.SnapshotConstraintName },
        { """@snapshot = N'["title"'""", PostRevisionConfiguration.SnapshotConstraintName },
    };

    // Each case breaks one check alone, through a raw insert past every .NET rule.
    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_check_refuses_its_bad_row(string assignment, string constraint)
    {
        var (site, post) = await SeedPostAsync("prv-check");

        var error = await InsertRefusedAsync(site, post.Id, assignment);

        Assert.Equal(CheckOrReferenceViolation, error.Number);
        Assert.Contains($"\"{constraint}\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_revision_with_no_snapshot_or_hash_is_refused()
    {
        var (site, post) = await SeedPostAsync("prv-null");

        Assert.Equal(CannotInsertNull, (await InsertRefusedAsync(site, post.Id, "@snapshot = NULL")).Number);
        Assert.Equal(CannotInsertNull, (await InsertRefusedAsync(site, post.Id, "@hash = NULL")).Number);
    }

    // A revision under no post at all is refused, so an orphan cannot be written even past the context.
    [Fact]
    public async Task A_revision_under_a_post_that_does_not_exist_is_refused()
    {
        var world = await _harness.SeedAsync("prv-orphan");

        await using var scope = _harness.Scope();
        var error = await Assert.ThrowsAsync<SqlException>(
            () => Insert(Db(scope).Database, world.A.Id, new PostId(Guid.NewGuid()), "@number = 1"));

        Assert.Equal(CheckOrReferenceViolation, error.Number);
        Assert.Contains(ForeignKeyName, error.Message, StringComparison.Ordinal);
    }

    // The accept side of the raw insert the refusals use, so a refusal is the case's and not the statement's.
    [Fact]
    public async Task The_raw_insert_is_accepted_as_written()
    {
        var (site, post) = await SeedPostAsync("prv-raw");

        await using var scope = _harness.Scope();
        Assert.Equal(1, await Insert(Db(scope).Database, site, post.Id, "@number = 1"));
    }

    // Rolling the migration back refuses while any revision exists, before it drops anything. Run inside a transaction that
    // is rolled back, so the shared database keeps its tables.
    [Fact]
    public async Task Rolling_back_refuses_while_a_revision_exists()
    {
        var down = new MigrationService.Migrations.PostRevisions().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.IsType<DropTableOperation>(Assert.Single(down.Skip(1)));

        await SeedRevisionAsync("prv-rollback");
        await using var scope = _harness.Scope();
        var db = Db(scope).Database;
        await using var transaction = await db.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(RollbackRefused, error.Number);
        await transaction.RollbackAsync();
    }

    [Fact]
    public void The_migration_creates_the_trigger_the_model_declares()
    {
        var up = new MigrationService.Migrations.PostRevisions().UpOperations;
        var trigger = Assert.Single(up.OfType<SqlOperation>());

        Assert.Contains(
            $"CREATE TRIGGER [{PostRevisionConfiguration.ImmutableTriggerName}] ON [PostRevisions]",
            trigger.Sql,
            StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE, DELETE", trigger.Sql, StringComparison.Ordinal);
        Assert.Contains($"THROW {ImmutableRefusal},", trigger.Sql, StringComparison.Ordinal);
    }

    // The migration adds one table, its two indexes, and the trigger: nothing else, and nothing destructive.
    [Fact]
    public void The_migration_adds_one_table_and_nothing_else()
    {
        var up = new MigrationService.Migrations.PostRevisions().UpOperations;

        var created = Assert.Single(up.OfType<CreateTableOperation>());
        Assert.Equal(PostRevisionConfiguration.TableName, created.Name);
        Assert.Equal(
            new[] { PostRevisionConfiguration.KindIndexName, PostRevisionConfiguration.NumberIndexName }.Order(StringComparer.Ordinal),
            up.OfType<CreateIndexOperation>().Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.Equal(4, up.Count);
    }

    internal static PostRevision NewRevision(PostId post, int number, string snapshot) => new()
    {
        Id = new PostRevisionId(Guid.NewGuid()),
        PostId = post,
        Number = number,
        Kind = PostRevisionKind.Draft,
        SnapshotVersion = 1,
        Snapshot = snapshot,
        ContentHash = SHA256.HashData(Encoding.UTF8.GetBytes(snapshot)),
        CreatedAt = PostRows.Created,
    };

    private static string PostSnapshotOf(Post post)
    {
        post.SetBody(PostRows.EveryBlock());
        return Domain.Modules.Posts.Business.PostSnapshotJson.Write(
            Domain.Modules.Posts.Business.PostSnapshot.Of(post)).Json;
    }

    private async Task<(SiteId Site, Post Post)> SeedPostAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        return (world.A.Id, post);
    }

    private async Task<(SiteId Site, PostRevision Revision)> SeedRevisionAsync(string prefix)
    {
        var (site, post) = await SeedPostAsync(prefix);
        var revision = NewRevision(post.Id, 1, """{"title":"Lemon tart"}""");
        await _harness.ChangeAsync(site, db => db.Add(revision));
        return (site, revision);
    }

    private async Task AssertUnchangedAsync(SiteId site, PostRevision written)
    {
        await using var scope = _harness.In(site);
        var read = await Db(scope).Set<PostRevision>().AsNoTracking().SingleAsync(r => r.Id == written.Id);
        Assert.Equal(
            (written.PostId, written.Number, written.Kind, written.SnapshotVersion, written.Snapshot, written.CreatedAt),
            (read.PostId, read.Number, read.Kind, read.SnapshotVersion, read.Snapshot, read.CreatedAt));
        Assert.Equal(written.ContentHash, read.ContentHash);
    }

    private async Task<SqlException> RefusedAsync(string statement, SiteId site, Guid id)
    {
        await using var scope = _harness.Scope();
        return await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
            statement,
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", id)));
    }

    private async Task<SqlException> InsertRefusedAsync(SiteId site, PostId post, string assignment)
    {
        await using var scope = _harness.Scope();
        return await Assert.ThrowsAsync<SqlException>(() => Insert(Db(scope).Database, site, post, assignment));
    }

    // A whole, valid row in variables, one of them then set by the case's own constant, and inserted as the facade never
    // would: past the context, its guard, and its stamp. No braces: raw SQL with parameters is read as a format string.
    private static Task<int> Insert(DatabaseFacade database, SiteId site, PostId post, string assignment) =>
        database.ExecuteSqlRawAsync(
            string.Concat(
                "DECLARE @number int = 1, @kind int = 1, @version int = 1, @snapshot nvarchar(max) = N'[]', ",
                "@hash binary(32) = HASHBYTES('SHA2_256', N'[]'); SELECT ",
                assignment,
                "; INSERT INTO [PostRevisions] ([Id], [SiteId], [PostId], [Number], [Kind], [SnapshotVersion], [Snapshot], [ContentHash], [CreatedAt]) ",
                "VALUES (NEWID(), @site, @post, @number, @kind, @version, @snapshot, @hash, SYSDATETIMEOFFSET());"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@post", post.Value));

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
