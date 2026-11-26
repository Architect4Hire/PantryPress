using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.MigrationService;

namespace PantryPress.Tests.Posts;

// PP5.5: the categories and tags tables in the design-time model - site-owned and private (PP-D06), one table for both
// kinds, and a join keyed by site on both sides - so no database is needed. The migrated schema's refusals are
// PostTermSchemaTests'; the isolation floor is PostTermsTwoSiteTests'.
public sealed class PostTermModelTests
{
    [Fact]
    public void The_terms_table_is_site_owned_and_led_by_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Terms(db);

        Assert.Equal(PostTermConfiguration.TableName, entity.GetTableName());
        Assert.True(typeof(ISiteOwned).IsAssignableFrom(typeof(PostTerm)));
        Assert.NotNull(entity.FindDeclaredQueryFilter(SiteQueryFilterConvention.FilterName));
        Assert.Equal(["SiteId", "Id"], entity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.All(entity.GetIndexes(), index => Assert.Equal(nameof(ISiteOwned.SiteId), index.Properties[0].Name));
        Assert.Empty(entity.GetDeclaredTriggers());

        // No foreign key at all, as with posts: a module never names another's entities, and the stamp keeps the site real.
        Assert.Empty(entity.GetForeignKeys());
    }

    // A word is a name, an address, and a line of text: nothing about a hierarchy (no parent, no nesting; PP-D18), and
    // nothing counted here, because how many posts carry it is the join's and page data's.
    [Fact]
    public void A_term_holds_exactly_these_columns()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[] { "SiteId", "Id", "Kind", "Name", "Slug", "Description", "CreatedAt", "UpdatedAt", "Version" }
                .Order(StringComparer.Ordinal),
            Terms(db).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_checks_are_these_five()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[]
            {
                PostTermConfiguration.KindConstraintName, PostTermConfiguration.NameConstraintName,
                PostTermConfiguration.SlugShapeConstraintName, PostTermConfiguration.DescriptionConstraintName,
                PostTermConfiguration.UpdatedAtConstraintName,
            }.Order(StringComparer.Ordinal),
            Terms(db).GetCheckConstraints().Select(c => c.Name!).Order(StringComparer.Ordinal));
    }

    // The kind check lists its values one by one, so a kind added to the enum without a migration fails closed rather than
    // reaching the table.
    [Fact]
    public void The_kind_check_lists_every_kind_by_number()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            "[Kind] IN (1, 2)",
            Terms(db).GetCheckConstraints().Single(c => c.Name == PostTermConfiguration.KindConstraintName).Sql);
    }

    // The slug check is the post slug's text at the same length, under the binary collation, so neither uniqueness nor the
    // shape depends on the server's default (PP5.3's finding).
    [Fact]
    public void The_slug_check_is_the_post_slugs_shape_under_the_binary_collation()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            "LEN([Slug]) BETWEEN 1 AND 100 AND [Slug] NOT LIKE '%[^a-z0-9-]%' COLLATE Latin1_General_100_BIN2 "
            + "AND [Slug] NOT LIKE '-%' AND [Slug] NOT LIKE '%-' AND [Slug] NOT LIKE '%--%'",
            Terms(db).GetCheckConstraints().Single(c => c.Name == PostTermConfiguration.SlugShapeConstraintName).Sql);
    }

    [Fact]
    public void A_name_is_blank_checked_and_a_description_is_only_checked_when_there_is_one()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var checks = Terms(db).GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql);

        Assert.Equal("LEN([Name]) > 0", checks[PostTermConfiguration.NameConstraintName]);
        Assert.Equal("[Description] IS NULL OR LEN([Description]) > 0", checks[PostTermConfiguration.DescriptionConstraintName]);
        Assert.Equal("[UpdatedAt] >= [CreatedAt]", checks[PostTermConfiguration.UpdatedAtConstraintName]);
    }

    // One address per kind per site, which is also how a slug is looked up before a save; and a kind's words by name,
    // which is the list's order and how a page of it seeks. Both led by the site.
    [Fact]
    public void The_two_indexes_are_the_unique_address_and_the_lists_order()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var indexes = Terms(db).GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        var slug = indexes[PostTermConfiguration.SlugIndexName];
        Assert.True(slug.IsUnique);
        Assert.Equal(["SiteId", "Kind", "Slug"], slug.Properties.Select(p => p.Name));

        var name = indexes[PostTermConfiguration.NameIndexName];
        Assert.False(name.IsUnique);
        Assert.Equal(["SiteId", "Kind", "Name"], name.Properties.Select(p => p.Name));
        Assert.Equal(2, indexes.Count);
    }

    // Unicode, so the check sees the letter actually sent (PP5.3's finding), under the binary collation for the slug and a
    // case- and accent-insensitive one for the name, which the list's order and its paging both read.
    [Fact]
    public void The_text_columns_are_sized_and_collated()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Terms(db);

        var name = entity.FindProperty(nameof(PostTerm.Name))!;
        Assert.Equal("nvarchar(60)", name.GetColumnType());
        Assert.Equal(PostTermLimits.MaxNameLength, name.GetMaxLength());
        Assert.Equal(PostTermConfiguration.NameCollation, name.GetCollation());
        Assert.False(name.IsNullable);

        var slug = entity.FindProperty(nameof(PostTerm.Slug))!;
        Assert.Equal("nvarchar(100)", slug.GetColumnType());
        Assert.Equal(PostTermLimits.MaxSlugLength, slug.GetMaxLength());
        Assert.Equal(PostTermConfiguration.BinaryCollation, slug.GetCollation());
        Assert.False(slug.IsNullable);

        var description = entity.FindProperty(nameof(PostTerm.Description))!;
        Assert.Equal("nvarchar(500)", description.GetColumnType());
        Assert.Equal(PostTermLimits.MaxDescriptionLength, description.GetMaxLength());
        Assert.True(description.IsNullable);
    }

    // The id is minted by the facade before the save, so a retried save meets its own row; the version is the database's,
    // and is the token a change is read by, beside the site.
    [Fact]
    public void Only_the_version_is_generated_and_the_tokens_are_the_version_and_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Terms(db);

        Assert.Equal(ValueGenerated.Never, entity.FindProperty(nameof(PostTerm.Id))!.ValueGenerated);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, entity.FindProperty(nameof(PostTerm.Version))!.ValueGenerated);
        Assert.Equal("rowversion", entity.FindProperty(nameof(PostTerm.Version))!.GetColumnType());
        Assert.Equal(
            new[] { "SiteId", "Version" }.Order(StringComparer.Ordinal),
            entity.GetProperties().Where(p => p.IsConcurrencyToken).Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_kind_numbers_are_pinned()
    {
        Assert.Equal(1, (int)PostTermKind.Category);
        Assert.Equal(2, (int)PostTermKind.Tag);
        Assert.Equal(2, Enum.GetValues<PostTermKind>().Length);
    }

    [Fact]
    public void The_link_table_is_site_owned_and_keyed_by_the_post_and_the_word()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Links(db);

        Assert.Equal(PostTermLinkConfiguration.TableName, entity.GetTableName());
        Assert.True(typeof(ISiteOwned).IsAssignableFrom(typeof(PostTermLink)));
        Assert.NotNull(entity.FindDeclaredQueryFilter(SiteQueryFilterConvention.FilterName));
        Assert.Equal(["SiteId", "PostId", "PostTermId"], entity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal(
            new[] { "SiteId", "PostId", "PostTermId", "Position" }.Order(StringComparer.Ordinal),
            entity.GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            PostTermLinkConfiguration.PositionConstraintName,
            Assert.Single(entity.GetCheckConstraints()).Name);
        Assert.Equal("[Position] >= 0", Assert.Single(entity.GetCheckConstraints()).Sql);
        Assert.All(entity.GetIndexes(), index => Assert.Equal(nameof(ISiteOwned.SiteId), index.Properties[0].Name));

        // No row version: a post's own version guards the words it is filed under, because its save writes them (PP5.6).
        Assert.Equal(["SiteId"], entity.GetProperties().Where(p => p.IsConcurrencyToken).Select(p => p.Name));
    }

    // Both sides are referred to by site and id, so the database refuses a row under another site's post or word; and both
    // are Cascade, so a row goes with whichever of the two is removed and no post is left filed under a word that is gone.
    [Fact]
    public void A_link_hangs_off_the_post_and_the_word_by_site_and_id_and_goes_with_either()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var keys = Links(db).GetForeignKeys().ToDictionary(k => k.PrincipalEntityType.ClrType);

        var post = keys[typeof(Post)];
        Assert.Equal(["SiteId", "PostId"], post.Properties.Select(p => p.Name));
        Assert.Equal(["SiteId", "Id"], post.PrincipalKey.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Cascade, post.DeleteBehavior);
        Assert.True(post.IsRequired);

        var term = keys[typeof(PostTerm)];
        Assert.Equal(["SiteId", "PostTermId"], term.Properties.Select(p => p.Name));
        Assert.Equal(["SiteId", "Id"], term.PrincipalKey.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Cascade, term.DeleteBehavior);
        Assert.True(term.IsRequired);
        Assert.Equal(2, keys.Count);
    }

    [Fact]
    public void The_links_one_index_finds_the_posts_filed_under_a_word()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var index = Assert.Single(Links(db).GetIndexes());

        Assert.Equal(PostTermLinkConfiguration.TermIndexName, index.GetDatabaseName());
        Assert.False(index.IsUnique);
        Assert.Equal(["SiteId", "PostTermId"], index.Properties.Select(p => p.Name));
    }

    [Fact]
    public void A_terms_address_is_as_long_as_a_posts()
    {
        Assert.Equal(PostLimits.MaxSlugLength, PostTermLimits.MaxSlugLength);
        Assert.Equal(60, PostTermLimits.MaxNameLength);
        Assert.Equal(500, PostTermLimits.MaxDescriptionLength);
        Assert.Equal(50, PostTermLimits.DefaultPageSize);
        Assert.Equal(100, PostTermLimits.MaxPageSize);
    }

    private static IEntityType Terms(DbContext db) =>
        db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PostTerm))!;

    private static IEntityType Links(DbContext db) =>
        db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PostTermLink))!;
}
