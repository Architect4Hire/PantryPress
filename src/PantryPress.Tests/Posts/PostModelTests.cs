using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.MigrationService;

namespace PantryPress.Tests.Posts;

// PP5.3: the posts table is site-owned and private (PP-D06): the working copy, which page data never reads. These read the
// design-time model - which keeps collations, check constraints, and keys - so no database is needed; the migrated schema's
// refusals are PostSchemaTests'.
public sealed class PostModelTests
{
    [Fact]
    public void The_table_is_site_owned_and_led_by_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);

        Assert.Equal(PostConfiguration.TableName, entity.GetTableName());
        Assert.True(typeof(ISiteOwned).IsAssignableFrom(typeof(Post)));
        Assert.NotNull(entity.FindDeclaredQueryFilter(SiteQueryFilterConvention.FilterName));
        Assert.Equal(["SiteId", "Id"], entity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.All(entity.GetIndexes(), index => Assert.Equal(nameof(ISiteOwned.SiteId), index.Properties[0].Name));
        Assert.Equal(
            new[]
            {
                PostConfiguration.TitleConstraintName, PostConfiguration.SlugShapeConstraintName, PostConfiguration.TextConstraintName,
                PostConfiguration.BodyConstraintName, PostConfiguration.CanonicalUrlConstraintName, PostConfiguration.StatusConstraintName,
                PostConfiguration.ScheduledAtConstraintName, PostConfiguration.FirstPublishedAtConstraintName,
                PostConfiguration.UpdatedAtConstraintName, PostConfiguration.UpdatedOnConstraintName,
            PostConfiguration.DeletedAtConstraintName, PostConfiguration.ReviewStateConstraintName,
            PostConfiguration.ReviewConstraintName, PostConfiguration.FeaturedImageConstraintName,
            PostConfiguration.PinnableImageConstraintName,
            }.Order(StringComparer.Ordinal),
            entity.GetCheckConstraints().Select(c => c.Name!).Order(StringComparer.Ordinal));

        // No foreign key at all: not to the tenant root (the Sites module's alone; PP-D03), not to accounts (a module never
        // names another's entities), to media (the same, PP6.1), or to taxonomy (PP5.5).
        Assert.Empty(entity.GetForeignKeys());
    }

    // POST-004's fields, less categories and tags, which are rows of their own (PP5.5); the featured and pinnable images, each
    // a photo id and the post's words for it (PP6.1b); plus where the post stands with its reviewers (POST-010; PP5.17). A
    // column added here is added on purpose.
    [Fact]
    public void The_post_holds_exactly_these_columns()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[]
            {
                "SiteId", "Id", "Title", "Slug", "Excerpt", "Body", "AuthorAccountId", "SeoTitle", "MetaDescription", "CanonicalUrl",
                "FeaturedImageId", "FeaturedImageAlt", "PinnableImageId", "PinnableImageAlt",
                "Status", "ScheduledAt", "FirstPublishedAt", "UpdatedOn", "DeletedAt", "ReviewState", "ReviewNote",
                "ReviewChangedAt", "CreatedAt", "UpdatedAt", "Version",
            }.Order(StringComparer.Ordinal),
            Entity(db).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Text_is_unicode_and_sized_by_the_limits()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        AssertText(db, nameof(Post.Title), PostLimits.MaxTitleLength, nullable: false);
        AssertText(db, nameof(Post.Excerpt), PostLimits.MaxExcerptLength, nullable: true);
        AssertText(db, nameof(Post.SeoTitle), PostLimits.MaxSeoTitleLength, nullable: true);
        AssertText(db, nameof(Post.MetaDescription), PostLimits.MaxMetaDescriptionLength, nullable: true);
        AssertText(db, nameof(Post.CanonicalUrl), PostLimits.MaxCanonicalUrlLength, nullable: true);
        AssertText(db, nameof(Post.ReviewNote), PostLimits.MaxReviewNoteLength, nullable: true);
        AssertText(db, nameof(Post.FeaturedImageAlt), BlockDocumentLimits.MaxAltLength, nullable: true);
        AssertText(db, nameof(Post.PinnableImageAlt), BlockDocumentLimits.MaxAltLength, nullable: true);

        // The body is bounded by the reader's limits (BlockDocumentLimits), not the column.
        var body = Entity(db).FindProperty(nameof(Post.Body))!;
        Assert.Null(body.GetMaxLength());
        Assert.NotEqual(false, body.IsUnicode());
        Assert.False(body.IsNullable);
    }

    // The slug compares byte for byte, so uniqueness never depends on the server's default collation. Unlike the site
    // slug's column it is Unicode, so no code page turns a look-alike into an ASCII letter before the shape check sees it
    // (PostSchemaTests).
    [Fact]
    public void The_slug_is_unicode_binary_and_unique_on_its_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);
        var slug = entity.FindProperty(nameof(Post.Slug))!;

        Assert.Equal(PostLimits.MaxSlugLength, slug.GetMaxLength());
        Assert.NotEqual(false, slug.IsUnicode());
        Assert.Equal("nvarchar(100)", slug.GetColumnType());
        Assert.False(slug.IsNullable);
        Assert.Equal(PostConfiguration.BinaryCollation, slug.GetCollation());

        var index = Assert.Single(entity.GetIndexes(), i => i.GetDatabaseName() == PostConfiguration.SlugIndexName);
        Assert.Equal(["SiteId", "Slug"], index.Properties.Select(p => p.Name));
        Assert.True(index.IsUnique);

        // Filtered on the posts that are not deleted (PP5.6): deleting a post releases its address, so a blogger is never
        // told an address is taken by a post they can no longer see.
        Assert.Equal(PostConfiguration.LiveSlugFilter, index.GetFilter());
    }

    // The editor's list reads most recently saved first, so the page is a seek on this index rather than a sort of the
    // site's posts. Not filtered: the trash is read through the same index (PP5.6).
    [Fact]
    public void The_list_has_an_index_led_by_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        var index = Assert.Single(
            Entity(db).GetIndexes(),
            i => i.GetDatabaseName() == PostConfiguration.ListIndexName);

        Assert.Equal(["SiteId", "UpdatedAt", "Id"], index.Properties.Select(p => p.Name));
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    // A post in the trash was deleted after it was made, and only a draft is ever deleted (PP5.6).
    [Fact]
    public void Only_a_post_no_reader_sees_is_deleted_and_never_before_it_was_made()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);
        var deleted = entity.FindProperty(nameof(Post.DeletedAt))!;

        Assert.True(deleted.IsNullable);
        Assert.Equal(
            "[DeletedAt] IS NULL OR ([DeletedAt] >= [CreatedAt] AND [Status] IN (0, 3))",
            Assert.Single(entity.GetCheckConstraints(), c => c.Name == PostConfiguration.DeletedAtConstraintName).Sql);
    }

    // The author is optional - a post from the publishing API or an import has none until one is chosen - unreferenced, and
    // never generated.
    [Fact]
    public void The_author_is_optional_and_unreferenced()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var author = Entity(db).FindProperty(nameof(Post.AuthorAccountId))!;

        Assert.True(author.IsNullable);
        Assert.Equal(ValueGenerated.Never, author.ValueGenerated);
        Assert.Empty(author.GetContainingForeignKeys());
        Assert.Equal("uniqueidentifier", author.GetColumnType());
    }

    [Fact]
    public void The_post_has_a_row_version_and_an_id_the_facade_mints()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);
        var version = entity.FindProperty(nameof(Post.Version))!;

        Assert.True(version.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, version.ValueGenerated);
        Assert.Equal(ValueGenerated.Never, entity.FindProperty(nameof(Post.Id))!.ValueGenerated);
    }

    // Stored as these numbers, so they never change.
    [Fact]
    public void The_status_numbers_are_pinned()
    {
        Assert.Equal(0, (int)PostStatus.Draft);
        Assert.Equal(1, (int)PostStatus.Scheduled);
        Assert.Equal(2, (int)PostStatus.Published);
        Assert.Equal(3, (int)PostStatus.Unpublished);
        Assert.Equal(4, (int)PostStatus.Publishing);
        Assert.Equal(5, Enum.GetValues<PostStatus>().Length);
        Assert.Equal(PostStatus.Draft, new Post().Status);
    }

    // A new post's body is one empty paragraph, in the canonical form, and a document the reader takes back without a
    // failure - so a post is never stored with a body the schema refuses.
    [Fact]
    public void A_new_post_holds_the_empty_body()
    {
        var failures = new List<string>();
        var read = BlockDocumentReader.Read(BlockDocumentReaderTests.Input(Post.EmptyBody), string.Empty, (path, message) => failures.Add(path + message));

        Assert.Empty(failures);
        Assert.Equal(Post.EmptyBody, BlockDocumentJson.Write(read!));
        Assert.Equal("""{"version":1,"doc":{"type":"doc","content":[{"type":"paragraph"}]}}""", Post.EmptyBody);
        Assert.Equal(Post.EmptyBody, new Post().Body);
    }

    // The body is only ever the canonical writer's output (PP5.2's hand-off): the same document gives the same text.
    [Fact]
    public void Setting_the_body_keeps_the_canonical_form()
    {
        var post = new Post();
        var document = PostRows.EveryBlock();

        post.SetBody(document);

        Assert.Equal(BlockDocumentJson.Write(document), post.Body);
        Assert.NotEqual(Post.EmptyBody, post.Body);
        Assert.True(typeof(Post).GetProperty(nameof(Post.Body))!.SetMethod!.IsPrivate);
    }

    // No row can tell this check apart from CK_Posts_FirstPublishedAt, which also refuses any other number, so its text is
    // pinned: exactly the enum's values.
    [Fact]
    public void The_status_check_lists_exactly_the_enum_values()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal("[Status] IN (0, 1, 2, 3, 4)", Entity(db).FindCheckConstraint(PostConfiguration.StatusConstraintName)!.Sql);
    }

    // The column is binary already, so no row shows the check's own collation; it is pinned so the check stays byte-wise
    // even if the column's collation ever changes.
    [Fact]
    public void The_slug_check_compares_bytes()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Contains(
            "NOT LIKE '%[^a-z0-9-]%' COLLATE " + PostConfiguration.BinaryCollation,
            Entity(db).FindCheckConstraint(PostConfiguration.SlugShapeConstraintName)!.Sql,
            StringComparison.Ordinal);
    }

    private static void AssertText(DbContext db, string name, int length, bool nullable)
    {
        var property = Entity(db).FindProperty(name)!;
        Assert.Equal(length, property.GetMaxLength());
        Assert.NotEqual(false, property.IsUnicode());
        Assert.Equal(nullable, property.IsNullable);
        Assert.Null(property.GetCollation());
    }

    // The design-time model: the runtime one drops collations and check constraints, which only migrations need.
    private static IEntityType Entity(DbContext db) => db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Post))!;
}
