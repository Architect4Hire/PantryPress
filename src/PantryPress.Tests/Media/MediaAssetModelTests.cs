using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.MigrationService;

namespace PantryPress.Tests.Media;

// PP6.1: the media table is site-owned and private (PP-D06). These read the design-time model - which keeps collations,
// check constraints, and keys - so no database is needed; the migrated schema's refusals are MediaAssetSchemaTests'.
public sealed class MediaAssetModelTests
{
    private static readonly SiteId SomeSite = new(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));

    [Fact]
    public void The_table_is_site_owned_and_led_by_the_site()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);

        Assert.Equal(MediaAssetConfiguration.TableName, entity.GetTableName());
        Assert.True(typeof(ISiteOwned).IsAssignableFrom(typeof(MediaAsset)));
        Assert.NotNull(entity.FindDeclaredQueryFilter(SiteQueryFilterConvention.FilterName));
        Assert.Equal(["SiteId", "Id"], entity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal(
            new[]
            {
                MediaAssetConfiguration.FileNameConstraintName, MediaAssetConfiguration.TypeConstraintName,
                MediaAssetConfiguration.SizeBytesConstraintName, MediaAssetConfiguration.ContentHashConstraintName,
                MediaAssetConfiguration.OriginalBlobConstraintName, MediaAssetConfiguration.OriginalKeptConstraintName,
                MediaAssetConfiguration.DimensionsConstraintName, MediaAssetConfiguration.TextConstraintName,
                MediaAssetConfiguration.FocalPointConstraintName, MediaAssetConfiguration.StatusConstraintName,
                MediaAssetConfiguration.UpdatedAtConstraintName, MediaAssetConfiguration.ProblemConstraintName,
                MediaAssetConfiguration.EditVersionConstraintName,
            }.Order(StringComparer.Ordinal),
            entity.GetCheckConstraints().Select(c => c.Name!).Order(StringComparer.Ordinal));

        // No foreign key in or out: not to the tenant root (the Sites module's alone; PP-D03), and none from a post or a
        // recipe, because a module never names another's entities. Two indexes besides the key, each led by the site: the
        // library's list (PP6.6), read backwards for newest first, and the storage an upload is measured against (PP6.8),
        // which carries each photo's size so the sum reads the index alone.
        Assert.Empty(entity.GetForeignKeys());
        Assert.Empty(entity.GetReferencingForeignKeys());
        var indexes = entity.GetIndexes().OrderBy(i => i.GetDatabaseName(), StringComparer.Ordinal).ToList();
        Assert.Equal(
            [MediaAssetConfiguration.ListIndexName, MediaAssetConfiguration.StorageIndexName],
            indexes.Select(i => i.GetDatabaseName()));
        Assert.Equal(["SiteId", "CreatedAt", "Id"], indexes[0].Properties.Select(p => p.Name));
        Assert.Equal(["SiteId", "Status", "SizeBytes"], indexes[1].Properties.Select(p => p.Name));
        Assert.All(indexes, i => Assert.False(i.IsUnique));
    }

    // A column added here is added on purpose. The one account among them is who uploaded the photo (PP6.2), which erasing that
    // account clears (PP19.11a). Problem is what went wrong with it (PP6.6).
    [Fact]
    public void The_asset_holds_exactly_these_columns()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[]
            {
                "SiteId", "Id", "FileName", "Type", "SizeBytes", "ContentHash", "OriginalBlob", "Width", "Height", "AltText",
                "Caption", "Credit", "FocalX", "FocalY", "Status", "CreatedAt", "UpdatedAt", "Version", "CreatedByAccountId",
                "Problem", "EditVersion", "FocalMovedAt",
            }.Order(StringComparer.Ordinal),
            Entity(db).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Text_is_unicode_and_sized_by_the_limits()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        AssertText(db, nameof(MediaAsset.FileName), MediaLimits.MaxFileNameLength, nullable: false);
        AssertText(db, nameof(MediaAsset.AltText), MediaLimits.MaxAltTextLength, nullable: true);
        AssertText(db, nameof(MediaAsset.Caption), MediaLimits.MaxCaptionLength, nullable: true);
        AssertText(db, nameof(MediaAsset.Credit), MediaLimits.MaxCreditLength, nullable: true);
        AssertText(
            db,
            nameof(MediaAsset.OriginalBlob),
            MediaAssetConfiguration.OriginalBlobLength,
            nullable: true,
            MediaAssetConfiguration.BinaryCollation);
    }

    // A photo's own words are offered where a post uses it, so they always fit there. Neither module names the other's.
    [Fact]
    public void A_photos_words_fit_where_a_post_offers_them() =>
        Assert.Equal(BlockDocumentLimits.MaxAltLength, MediaLimits.MaxAltTextLength);

    // Variable-length, so a short or missing hash is the check's to refuse: a fixed-length column would pad it with zeros.
    [Fact]
    public void The_hash_is_never_padded()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var hash = Entity(db).FindProperty(nameof(MediaAsset.ContentHash))!;

        Assert.Equal("varbinary(32)", hash.GetColumnType());
        Assert.False(hash.IsNullable);
    }

    // What the original is, is settled when the row is made, and who uploaded it (PP6.2); the blogger's words, the focal point,
    // and how far it has come are not. Listed both ways, so a column is settled or not on purpose.
    [Fact]
    public void Exactly_what_the_original_is_never_changes()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            new[] { "Id", "SiteId", "FileName", "Type", "SizeBytes", "ContentHash", "CreatedAt", "CreatedByAccountId" }.Order(StringComparer.Ordinal),
            Entity(db).GetProperties()
                .Where(p => p.ValueGenerated == ValueGenerated.Never && p.GetAfterSaveBehavior() == PropertySaveBehavior.Throw)
                .Select(p => p.Name)
                .Order(StringComparer.Ordinal));
        Assert.All(
            [nameof(MediaAsset.OriginalBlob), nameof(MediaAsset.Status), nameof(MediaAsset.Width), nameof(MediaAsset.Height)],
            name => Assert.True(typeof(MediaAsset).GetProperty(name)!.SetMethod!.IsPrivate));
    }

    [Fact]
    public void The_asset_has_a_row_version_and_an_id_the_facade_mints()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var entity = Entity(db);
        var version = entity.FindProperty(nameof(MediaAsset.Version))!;

        Assert.True(version.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, version.ValueGenerated);
        Assert.Equal(ValueGenerated.Never, entity.FindProperty(nameof(MediaAsset.Id))!.ValueGenerated);
    }

    // Stored as these numbers, so they never change. A type nobody set is none of them.
    [Fact]
    public void The_status_and_type_numbers_are_pinned()
    {
        Assert.Equal(
            [(0, "Staged"), (1, "Accepted"), (2, "Ready"), (3, "Rejected")],
            Enum.GetValues<MediaStatus>().Select(s => ((int)s, s.ToString())));
        Assert.Equal(
            [(1, "Jpeg"), (2, "Png"), (3, "WebP"), (4, "Heic")],
            Enum.GetValues<MediaType>().Select(t => ((int)t, t.ToString())));
        Assert.False(Enum.IsDefined(default(MediaType)));
    }

    // No row can tell the status check apart from the two that also name the statuses, so its text is pinned.
    [Fact]
    public void The_status_check_lists_exactly_the_enum_values()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(
            "[Status] IN (0, 1, 2, 3)",
            Entity(db).FindCheckConstraint(MediaAssetConfiguration.StatusConstraintName)!.Sql);
    }

    // Binary, so no look-alike of a slash is taken for one and no slash is missed, whatever the server's default collation.
    [Fact]
    public void The_file_name_check_compares_bytes()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.EndsWith(
            "NOT LIKE '%[/\\]%' COLLATE " + MediaAssetConfiguration.BinaryCollation,
            Entity(db).FindCheckConstraint(MediaAssetConfiguration.FileNameConstraintName)!.Sql,
            StringComparison.Ordinal);
    }

    // It starts where nothing but the scanner may read it, with its focal point in the middle and nothing written.
    [Fact]
    public void A_new_asset_is_staged_and_centered()
    {
        var asset = new MediaAsset();

        Assert.Equal(MediaStatus.Staged, asset.Status);
        Assert.Equal((500, 500), (asset.FocalX, asset.FocalY));
        Assert.All(
            new object?[] { asset.OriginalBlob, asset.Width, asset.Height, asset.AltText, asset.Caption, asset.Credit },
            Assert.Null);
    }

    // Where every original is found, so it never changes: files are kept under these names.
    [Fact]
    public void An_originals_name_is_its_sites_id_and_its_own()
    {
        var name = MediaAsset.OriginalBlobName(SomeSite, new MediaAssetId(Guid.Parse("7C9E6679-7425-40DE-944B-E07FC1F90AE7")));

        Assert.Equal("0f8fad5b-d9cb-469f-a165-70867728950e/7c9e6679-7425-40de-944b-e07fc1f90ae7", name);
        Assert.Equal(MediaAssetConfiguration.OriginalBlobLength, name.Length);
    }

    // Accepted from staged, ready from accepted, and refused from anywhere, for good: every other move changes nothing.
    [Theory]
    [InlineData(MediaStatus.Staged, true, false)]
    [InlineData(MediaStatus.Accepted, false, true)]
    [InlineData(MediaStatus.Ready, false, false)]
    [InlineData(MediaStatus.Rejected, false, false)]
    public void Only_the_next_step_is_taken(MediaStatus from, bool accepts, bool readies)
    {
        var asset = At(from);
        var before = (asset.Status, asset.OriginalBlob, asset.Width, asset.Height);
        if (accepts)
        {
            asset.Accept();
            Assert.Equal((MediaStatus.Accepted, MediaAsset.OriginalBlobName(SomeSite, asset.Id)), (asset.Status, asset.OriginalBlob));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(asset.Accept);
            Assert.Equal(before, (asset.Status, asset.OriginalBlob, asset.Width, asset.Height));
        }

        asset = At(from, asset.Id);
        if (readies)
        {
            asset.MakeReady(10, 20);
            Assert.Equal((MediaStatus.Ready, before.OriginalBlob, 10, 20), (asset.Status, asset.OriginalBlob, asset.Width, asset.Height));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => asset.MakeReady(10, 20));
            Assert.Equal(before, (asset.Status, asset.OriginalBlob, asset.Width, asset.Height));
        }

        asset = At(from);
        asset.Reject(MediaProblem.Unreadable);
        Assert.Equal((MediaStatus.Rejected, null, null, null), (asset.Status, asset.OriginalBlob, asset.Width, asset.Height));
    }

    // The name is the row's own site's, so there is none until the save has stamped it.
    [Fact]
    public void An_asset_that_was_never_saved_is_not_accepted()
    {
        var asset = MediaAssetRows.NewStaged();

        Assert.Throws<InvalidOperationException>(asset.Accept);
        Assert.Equal((MediaStatus.Staged, null), (asset.Status, asset.OriginalBlob));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    public void A_photo_is_never_ready_without_a_size(int width, int height)
    {
        var asset = At(MediaStatus.Accepted);

        Assert.Throws<ArgumentOutOfRangeException>(() => asset.MakeReady(width, height));
        Assert.Equal((MediaStatus.Accepted, null, null), (asset.Status, asset.Width, asset.Height));
    }

    // What was uploaded and what the blogger wrote stay, so they can be told which photo was refused.
    [Fact]
    public void Refusing_a_photo_keeps_what_was_uploaded_and_written()
    {
        var asset = MediaAssetRows.NewReady(SomeSite);

        asset.Reject(MediaProblem.Unreadable);

        Assert.Equal(("IMG_0042.jpg", MediaType.Jpeg, 2_345_678L), (asset.FileName, asset.Type, asset.SizeBytes));
        Assert.Equal(MediaAssetRows.Hash("lemon tart"), asset.ContentHash);
        Assert.Equal(
            ("A lemon tart with a slice cut out", "Best the day it is made.", "Photo: Sam", (short)333, (short)667),
            (asset.AltText, asset.Caption, asset.Credit, asset.FocalX, asset.FocalY));
    }

    private static MediaAsset At(MediaStatus status, MediaAssetId? id = null)
    {
        var asset = MediaAssetRows.NewStaged(id);
        MediaAssetRows.Plant(asset, nameof(MediaAsset.SiteId), SomeSite);
        MediaAssetRows.Plant(asset, nameof(MediaAsset.Status), status);
        if (status is MediaStatus.Accepted or MediaStatus.Ready)
        {
            MediaAssetRows.Plant(asset, nameof(MediaAsset.OriginalBlob), MediaAsset.OriginalBlobName(SomeSite, asset.Id));
        }

        if (status is MediaStatus.Ready)
        {
            MediaAssetRows.Plant(asset, nameof(MediaAsset.Width), 4032);
            MediaAssetRows.Plant(asset, nameof(MediaAsset.Height), 3024);
        }

        return asset;
    }

    private static void AssertText(DbContext db, string name, int length, bool nullable, string? collation = null)
    {
        var property = Entity(db).FindProperty(name)!;
        Assert.Equal(length, property.GetMaxLength());
        Assert.NotEqual(false, property.IsUnicode());
        Assert.Equal(nullable, property.IsNullable);
        Assert.Equal(collation, property.GetCollation());
    }

    // The design-time model: the runtime one drops collations and check constraints, which only migrations need.
    private static IEntityType Entity(DbContext db) =>
        db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MediaAsset))!;
}
