using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.MigrationService;

namespace PantryPress.Tests.Posts;

// PP5.4: the post revisions table in the design-time model - site-owned and private (PP-D06), written once, with a trigger
// behind it, numbered one by one under its post, and holding the whole snapshot - so no database is needed. The migrated
// schema's refusals are PostRevisionSchemaTests'; the isolation floor is PostRevisionsTwoSiteTests'.
public sealed class PostRevisionModelTests
{
    [Fact]
    public void The_table_is_site_owned_append_only_and_led_by_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);

        Assert.Equal(PostRevisionConfiguration.TableName, entity.GetTableName());
        Assert.True(typeof(ISiteOwned).IsAssignableFrom(typeof(PostRevision)));
        Assert.True(typeof(IAppendOnly).IsAssignableFrom(typeof(PostRevision)));
        Assert.NotNull(entity.FindDeclaredQueryFilter(SiteQueryFilterConvention.FilterName));
        Assert.Equal(["SiteId", "Id"], entity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.All(entity.GetIndexes(), index => Assert.Equal(nameof(ISiteOwned.SiteId), index.Properties[0].Name));
        Assert.Equal(
            PostRevisionConfiguration.ImmutableTriggerName,
            Assert.Single(entity.GetDeclaredTriggers()).GetDatabaseName());
    }

    // A revision holds the post's words and nothing about where the post stands or who wrote it (PP5.3's hand-off): no
    // author, status, schedule, publish time, or row version. A column added here is added on purpose, and is in the
    // snapshot's reader and writer too.
    [Fact]
    public void The_revision_holds_exactly_these_columns()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[] { "SiteId", "Id", "PostId", "Number", "Kind", "SnapshotVersion", "Snapshot", "ContentHash", "CreatedAt" }
                .Order(StringComparer.Ordinal),
            Entity(db).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_checks_are_these_four()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[]
            {
                PostRevisionConfiguration.NumberConstraintName, PostRevisionConfiguration.KindConstraintName,
                PostRevisionConfiguration.SnapshotVersionConstraintName, PostRevisionConfiguration.SnapshotConstraintName,
            }.Order(StringComparer.Ordinal),
            Entity(db).GetCheckConstraints().Select(c => c.Name!).Order(StringComparer.Ordinal));
    }

    // The kind check lists its values one by one, so a kind added to the enum without a migration fails closed rather than
    // reaching the table.
    [Fact]
    public void The_kind_check_lists_every_kind_by_number()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var check = Entity(db).GetCheckConstraints().Single(c => c.Name == PostRevisionConfiguration.KindConstraintName);

        Assert.Equal("[Kind] IN (1, 2)", check.Sql);
    }

    // One of each number per post, which is also how a page of history is read backwards; and a post's latest of a kind
    // read backwards along the second. Both led by the site.
    [Fact]
    public void Revisions_are_numbered_once_each_per_post()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var indexes = Entity(db).GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        var number = indexes[PostRevisionConfiguration.NumberIndexName];
        Assert.True(number.IsUnique);
        Assert.Equal(["SiteId", "PostId", "Number"], number.Properties.Select(p => p.Name));

        var kind = indexes[PostRevisionConfiguration.KindIndexName];
        Assert.False(kind.IsUnique);
        Assert.Equal(["SiteId", "PostId", "Kind", "Number"], kind.Properties.Select(p => p.Name));
        Assert.Equal(2, indexes.Count);
    }

    // A revision hangs off its post by site and id on both sides, so the database refuses one under another site's post,
    // and Restrict: a post with history is archived, never deleted (PP5.6 owns the archive).
    [Fact]
    public void A_revision_belongs_to_its_post_by_site_and_id_and_holds_it_back()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var key = Assert.Single(Entity(db).GetForeignKeys());

        Assert.Equal(typeof(Post), key.PrincipalEntityType.ClrType);
        Assert.Equal(["SiteId", "PostId"], key.Properties.Select(p => p.Name));
        Assert.Equal(["SiteId", "Id"], key.PrincipalKey.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
        Assert.True(key.IsRequired);
    }

    [Fact]
    public void The_snapshot_is_whole_and_the_hash_is_its_sha256()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);

        var snapshot = entity.FindProperty(nameof(PostRevision.Snapshot))!;
        Assert.Equal("nvarchar(max)", snapshot.GetColumnType());
        Assert.False(snapshot.IsNullable);

        var hash = entity.FindProperty(nameof(PostRevision.ContentHash))!;
        Assert.Equal("binary(32)", hash.GetColumnType());
        Assert.Equal(PostRevisionConfiguration.ContentHashLength, hash.GetMaxLength());
        Assert.True(hash.IsFixedLength());
        Assert.False(hash.IsNullable);
    }

    // Nothing about a revision is generated or moved by the database: it has no row version, because it never changes, and
    // its id is minted by the facade before the save, so a retried save meets its own row.
    [Fact]
    public void Nothing_is_generated_and_nothing_is_a_concurrency_token_but_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);

        Assert.All(entity.GetProperties(), p => Assert.Equal(ValueGenerated.Never, p.ValueGenerated));
        Assert.Equal(["SiteId"], entity.GetProperties().Where(p => p.IsConcurrencyToken).Select(p => p.Name));
    }

    [Fact]
    public void The_kind_numbers_are_pinned()
    {
        Assert.Equal(1, (int)PostRevisionKind.Draft);
        Assert.Equal(2, (int)PostRevisionKind.Published);
        Assert.Equal(2, Enum.GetValues<PostRevisionKind>().Length);
    }

    // A revision freezes the post's words, and is never rewritten, so a column added to the post and left out of the
    // snapshot would be missing from every revision for good. Each of the post's columns is either frozen or left out on
    // purpose: a new one fails here until it is put in one list - and, if frozen, in the snapshot, its writer, its reader,
    // the comparison, and the restore - on purpose.
    private static readonly string[] Frozen =
        ["Id", "Title", "Slug", "Excerpt", "Body", "SeoTitle", "MetaDescription", "CanonicalUrl"];

    // The site is the stamp's; the author is account data a revision never freezes (PP5.3); the status, schedule, publish
    // time, and the day it was deleted (PP5.6) say where the post stands, not what it said - a restore brings back words,
    // never a post from the trash; the times and version are the row's own bookkeeping. The "Updated on" date (PP5.15) is a
    // publish's, set beside the revision rather than in it, because a snapshot's hash must depend on the words alone. Where
    // the post stands with its reviewers, and a reviewer's note (PP5.17), are the workflow's, never the post's words: a
    // restore never puts a post back into review, and a reviewer's note never reaches a reader. The featured and pinnable
    // images (PP6.1b) stand with the byline and the filing: the words' format never moves, so a published revision freezes
    // them in its own format (3) and a draft revision does not, and a restore leaves them as they stand.
    private static readonly string[] NotFrozen =
    [
        "SiteId", "AuthorAccountId", "Status", "ScheduledAt", "FirstPublishedAt", "DeletedAt", "CreatedAt", "UpdatedAt",
        "UpdatedOn", "Version", "ReviewState", "ReviewNote", "ReviewChangedAt", "FeaturedImageId", "FeaturedImageAlt",
        "PinnableImageId", "PinnableImageAlt",
    ];

    [Fact]
    public void Every_post_column_is_frozen_or_left_out_on_purpose()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var columns = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Post))!.GetProperties().Select(p => p.Name);

        Assert.Equal(Frozen.Order(StringComparer.Ordinal), columns.Except(NotFrozen).Order(StringComparer.Ordinal));
    }

    private static IEntityType Entity(DbContext db) =>
        db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PostRevision))!;
}
