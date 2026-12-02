using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Posts;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Persistence;

// PP6.1b: a post's featured and pinnable images against the schema the migration service applies. Each is a photo id and the
// post's words for it, together or not at all; the words may be empty and are kept exactly; nobody's id is refused; and the
// words hold the limit and not one more character. There is no foreign key to the photo. Rolling the migration back refuses
// while any post holds an image, or any published revision is in format 3, which the build before it cannot read.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostImagesSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int RollbackRefused = 51030;
    private const int FormatThreeRollbackRefused = 51031;
    private const string ClearImages =
        "UPDATE [Posts] SET [FeaturedImageId] = NULL, [FeaturedImageAlt] = NULL, [PinnableImageId] = NULL, [PinnableImageAlt] = NULL";
    private const string Nobody = "'00000000-0000-0000-0000-000000000000'";

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // Exactly as written, spaces and all, and an id no photo row holds: whose it is, is the save's to ask, never a key's.
    [Fact]
    public async Task Both_images_and_their_words_come_back_exactly()
    {
        var world = await _harness.SeedAsync("pis-read");
        var images = new PostImages(new PostImage(Guid.NewGuid(), "  A slice, café-style 🍋  "), new PostImage(Guid.NewGuid(), string.Empty));
        var post = PostRows.NewDraft("pis-read");
        post.SetImages(images);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);

        Assert.Equal(images, read.Images());
    }

    [Theory]
    [InlineData("Featured")]
    [InlineData("Pinnable")]
    public async Task The_table_refuses_an_image_without_its_words_or_words_without_an_image(string which)
    {
        var world = await _harness.SeedAsync("pis-check");
        var post = await DraftAsync(world.A.Id, "pis-check");
        var constraint = which == "Featured" ? PostConfiguration.FeaturedImageConstraintName : PostConfiguration.PinnableImageConstraintName;

        foreach (var set in new[]
        {
            $"[{which}ImageId] = NEWID()",
            $"[{which}ImageAlt] = N''",
            $"[{which}ImageAlt] = N'A slice'",
            $"[{which}ImageId] = {Nobody}, [{which}ImageAlt] = N'A slice'",
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(world.A.Id, post, set));
            Assert.Equal(CheckViolation, error.Number);
            Assert.Contains(constraint, error.Message, StringComparison.Ordinal);
        }

        await UpdateAsync(world.A.Id, post, $"[{which}ImageId] = NEWID(), [{which}ImageAlt] = N''");
        await UpdateAsync(world.A.Id, post, $"[{which}ImageId] = NEWID(), [{which}ImageAlt] = N' A slice '");
        await UpdateAsync(world.A.Id, post, $"[{which}ImageId] = NULL, [{which}ImageAlt] = NULL");
    }

    [Fact]
    public async Task Words_past_their_limit_are_refused_not_cut()
    {
        var world = await _harness.SeedAsync("pis-long");
        var post = await DraftAsync(world.A.Id, "pis-long");
        await UpdateAsync(world.A.Id, post, $"[FeaturedImageId] = NEWID(), [FeaturedImageAlt] = REPLICATE(N'a', {BlockDocumentLimits.MaxAltLength})");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(
            world.A.Id,
            post,
            $"[PinnableImageId] = NEWID(), [PinnableImageAlt] = REPLICATE(CAST(N'a' AS nvarchar(max)), {BlockDocumentLimits.MaxAltLength + 1})"));

        Assert.Contains(error.Number, new[] { 2628, 8152 });
    }

    // Run inside a transaction that is rolled back, so the shared database keeps its columns.
    [Fact]
    public async Task Rolling_back_refuses_while_a_post_holds_an_image_or_a_revision_is_in_format_three()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostImages().DownOperations[0]);
        Assert.Contains("[Posts] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[PostRevisions] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        var world = await _harness.SeedAsync("pis-rollback");
        var post = await DraftAsync(world.A.Id, "pis-rollback");

        // Every other post's images are cleared inside the transaction first, so the guard answers for this one post alone,
        // whatever the shared database's other tests left behind.
        foreach (var which in new[] { "Featured", "Pinnable" })
        {
            await using var scope = _harness.Scope();
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            await db.ExecuteSqlRawAsync(ClearImages);
            await db.ExecuteSqlRawAsync(
                string.Concat("UPDATE [Posts] SET [", which, "ImageId] = NEWID(), [", which, "ImageAlt] = N'' WHERE [SiteId] = {0} AND [Id] = {1}"),
                world.A.Id.Value,
                post.Id.Value);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
            Assert.Equal(RollbackRefused, error.Number);
            await transaction.RollbackAsync();
        }

        // No post holds an image, but a publish since the migration wrote a format-3 revision - one with no image at all.
        var revision = PostRevisionRules.NewPublishedRevision(
            new PostRevisionId(Guid.NewGuid()),
            post.Id,
            1,
            PostSnapshotJson.WritePublished(new PublishedPostSnapshot(PostSnapshot.Of(post), [], [], [], [], PostImages.None)),
            PostRows.Published);
        Assert.Equal(PostSnapshotJson.PublishedVersion, revision.SnapshotVersion);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(revision));
        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            await db.ExecuteSqlRawAsync(ClearImages);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
            Assert.Equal(FormatThreeRollbackRefused, error.Number);
            await transaction.RollbackAsync();
        }

        // With neither, it goes through. History is append-only, so its trigger is set aside inside the transaction to take
        // the format-3 revisions out; the rollback puts trigger and rows back.
        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            await db.ExecuteSqlRawAsync(ClearImages);
            await db.ExecuteSqlRawAsync(string.Concat("DISABLE TRIGGER [", PostRevisionConfiguration.ImmutableTriggerName, "] ON [PostRevisions]"));
            await db.ExecuteSqlRawAsync("DELETE FROM [PostRevisions] WHERE [SnapshotVersion] = 3");
            await db.ExecuteSqlRawAsync(guard.Sql);
            await transaction.RollbackAsync();
        }
    }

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
