using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.MigrationService;
using PantryPress.Tests.Media;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Persistence;

// PP6.1: the media table against the schema the migration service applies. A photo comes back exactly as written - the
// blogger's words byte for byte, the hash and the original's place as kept - and, beneath the .NET rules, the table refuses
// what its checks rule out. Each refusal case breaks one check alone unless it names more, so the constraint that answers is
// the one under test.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaAssetSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CannotInsertNull = 515;
    private const int CheckViolation = 547;
    private const int RollbackRefused = 51029;
    private const int UploaderRollbackRefused = 51032;
    private const int ProblemRollbackRefused = 51033;

    // String or binary data would be truncated: 2628 names the column (SQL Server 2019 on), 8152 is the older message.
    private static readonly int[] Truncation = [2628, 8152];

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_asset_comes_back_exactly()
    {
        var (site, asset) = await SeedAsync("mda-whole");

        var read = await ReadAsync(site, asset.Id);

        Assert.Equal(site, read.SiteId);
        Assert.Equal(
            (asset.FileName, MediaType.Jpeg, 2_345_678L, $"{site}/{asset.Id}", (int?)4032, (int?)3024),
            (read.FileName, read.Type, read.SizeBytes, read.OriginalBlob, read.Width, read.Height));
        Assert.Equal(
            (asset.AltText, asset.Caption, asset.Credit, (short)333, (short)667, MediaStatus.Ready),
            (read.AltText, read.Caption, read.Credit, read.FocalX, read.FocalY, read.Status));
        Assert.Equal((MediaAssetRows.Created, MediaAssetRows.Created.AddMinutes(5)), (read.CreatedAt, read.UpdatedAt));
        Assert.Equal(asset.ContentHash, read.ContentHash);
        Assert.NotEmpty(read.Version);
    }

    // The words are the blogger's, never trimmed, normalized, or re-encoded: the recipe tables' wording corpus, as far as the
    // narrowest of them (the credit) holds. A file name is as it was uploaded too, where it is not a path.
    [Fact]
    public async Task The_bloggers_wording_comes_back_byte_for_byte()
    {
        var world = await _harness.SeedAsync("mda-words");
        var wording = RecipeSchemaTests.Wording.Where(w => w.Length <= MediaLimits.MaxCreditLength).ToList();
        var assets = wording.Select(words => new MediaAsset
        {
            Id = new MediaAssetId(Guid.NewGuid()),
            FileName = words.Replace('/', '-'),
            Type = MediaType.Png,
            SizeBytes = 1,
            ContentHash = MediaAssetRows.Hash(words),
            AltText = words,
            Caption = words,
            Credit = words,
            CreatedAt = MediaAssetRows.Created,
            UpdatedAt = MediaAssetRows.Created,
        }).ToList();
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(assets));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<MediaAsset>().AsNoTracking().ToDictionaryAsync(m => m.Id);

        Assert.Contains("  two spaces before", wording);
        Assert.Contains("three spaces after   ", wording);
        Assert.Equal(wording.Select(w => w.Replace('/', '-')), assets.Select(m => read[m.Id].FileName), StringComparer.Ordinal);
        Assert.Equal(wording, assets.Select(m => read[m.Id].AltText), StringComparer.Ordinal);
        Assert.Equal(wording, assets.Select(m => read[m.Id].Caption), StringComparer.Ordinal);
        Assert.Equal(wording, assets.Select(m => read[m.Id].Credit), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Rows_at_every_limit_are_accepted_and_read_back()
    {
        var world = await _harness.SeedAsync("mda-limits");
        var site = world.A.Id;
        var bare = MediaAssetRows.NewStaged();
        var rejected = MediaAssetRows.NewReady(site);
        rejected.Reject(MediaProblem.Unreadable);
        var smallest = MediaAssetRows.NewReady(site);
        MediaAssetRows.Plant(smallest, nameof(MediaAsset.Width), 1);
        MediaAssetRows.Plant(smallest, nameof(MediaAsset.Height), 1);
        (smallest.AltText, smallest.Caption, smallest.Credit) = ("a", "c", "r");
        (smallest.FocalX, smallest.FocalY) = (0, 0);
        var longest = new MediaAsset
        {
            Id = new MediaAssetId(Guid.NewGuid()),
            FileName = new string('f', MediaLimits.MaxFileNameLength),
            Type = MediaType.Heic,
            SizeBytes = long.MaxValue,
            ContentHash = MediaAssetRows.Hash("longest"),
            AltText = new string('a', MediaLimits.MaxAltTextLength),
            Caption = new string('c', MediaLimits.MaxCaptionLength),
            Credit = new string('r', MediaLimits.MaxCreditLength),
            FocalX = MediaLimits.FocalScale,
            FocalY = MediaLimits.FocalScale,
            CreatedAt = MediaAssetRows.Created,
            UpdatedAt = MediaAssetRows.Created,
        };
        await _harness.ChangeAsync(site, db => db.AddRange(bare, rejected, smallest, longest));

        var readBare = await ReadAsync(site, bare.Id);
        Assert.Equal((MediaStatus.Staged, (short)500, (short)500), (readBare.Status, readBare.FocalX, readBare.FocalY));
        Assert.All(
            new object?[] { readBare.OriginalBlob, readBare.Width, readBare.Height, readBare.AltText, readBare.Caption, readBare.Credit },
            Assert.Null);

        Assert.Null((await ReadAsync(site, rejected.Id)).OriginalBlob);
        var readSmallest = await ReadAsync(site, smallest.Id);
        Assert.Equal(
            ((int?)1, (int?)1, (short)0, (short)0, "a", "c", "r"),
            (readSmallest.Width, readSmallest.Height, readSmallest.FocalX, readSmallest.FocalY, readSmallest.AltText, readSmallest.Caption, readSmallest.Credit));

        var readLongest = await ReadAsync(site, longest.Id);
        Assert.Equal(
            (longest.FileName, long.MaxValue, MediaLimits.FocalScale, longest.AltText, longest.Caption, longest.Credit),
            (readLongest.FileName, readLongest.SizeBytes, readLongest.FocalX, readLongest.AltText, readLongest.Caption, readLongest.Credit));
    }

    // Text past a column's size is refused, never cut short, and the row that was there is unchanged. Raw SQL, past every
    // .NET rule.
    [Theory]
    [InlineData(nameof(MediaAsset.FileName), MediaLimits.MaxFileNameLength)]
    [InlineData(nameof(MediaAsset.AltText), MediaLimits.MaxAltTextLength)]
    [InlineData(nameof(MediaAsset.Caption), MediaLimits.MaxCaptionLength)]
    [InlineData(nameof(MediaAsset.Credit), MediaLimits.MaxCreditLength)]
    [InlineData(nameof(MediaAsset.OriginalBlob), MediaAssetConfiguration.OriginalBlobLength)]
    public async Task Text_one_past_its_limit_is_refused_not_cut(string column, int limit)
    {
        var (site, asset) = await SeedAsync("mda-too-long");
        var tooLong = column == nameof(MediaAsset.OriginalBlob)
            ? MediaAsset.OriginalBlobName(site, asset.Id) + "0"
            : new string('x', limit + 1);

        await using (var scope = _harness.Scope())
        {
            var raw = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
                string.Concat("UPDATE [MediaAssets] SET [", column, "] = @text WHERE [SiteId] = @site AND [Id] = @id"),
                new SqlParameter("@text", System.Data.SqlDbType.NVarChar, -1) { Value = tooLong },
                new SqlParameter("@site", site.Value),
                new SqlParameter("@id", asset.Id.Value)));
            Assert.Contains(raw.Number, Truncation);
        }

        var read = await ReadAsync(site, asset.Id);
        var property = typeof(MediaAsset).GetProperty(column)!;
        Assert.Equal(property.GetValue(asset), property.GetValue(read));
    }

    // Through EF Core as a save sends it: the words the blogger may change, one past.
    [Theory]
    [InlineData(nameof(MediaAsset.AltText), MediaLimits.MaxAltTextLength)]
    [InlineData(nameof(MediaAsset.Caption), MediaLimits.MaxCaptionLength)]
    [InlineData(nameof(MediaAsset.Credit), MediaLimits.MaxCreditLength)]
    public async Task Words_one_past_their_limit_are_refused_through_ef_core(string column, int limit)
    {
        var (site, asset) = await SeedAsync("mda-too-long-ef");

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(site, db =>
            typeof(MediaAsset).GetProperty(column)!.SetValue(
                db.Set<MediaAsset>().Single(m => m.Id == asset.Id),
                new string('x', limit + 1))));

        Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, Truncation);
    }

    // A hash is exactly a SHA-256: a missing, short, or long one is refused, never padded or cut.
    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public async Task A_hash_of_any_other_length_is_refused(int length)
    {
        var world = await _harness.SeedAsync("mda-hash");
        var asset = new MediaAsset
        {
            Id = new MediaAssetId(Guid.NewGuid()),
            FileName = "IMG_0042.jpg",
            Type = MediaType.Jpeg,
            SizeBytes = 1,
            ContentHash = [.. Enumerable.Repeat((byte)7, length)],
            CreatedAt = MediaAssetRows.Created,
            UpdatedAt = MediaAssetRows.Created,
        };

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(world.A.Id, db => db.Add(asset)));

        var sql = Assert.IsType<SqlException>(error.InnerException);
        if (length < MediaAssetConfiguration.ContentHashLength)
        {
            Assert.Equal(CheckViolation, sql.Number);
            Assert.Contains($"\"{MediaAssetConfiguration.ContentHashConstraintName}\"", sql.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(sql.Number, Truncation);
        }
    }

    // What the original is never changes once the row is made: a save that names it is refused, whichever column it is.
    [Theory]
    [InlineData(nameof(MediaAsset.FileName), "other.jpg")]
    [InlineData(nameof(MediaAsset.Type), MediaType.Png)]
    [InlineData(nameof(MediaAsset.SizeBytes), 1L)]
    [InlineData(nameof(MediaAsset.ContentHash), new byte[] { 1, 2, 3 })]
    [InlineData(nameof(MediaAsset.CreatedAt), null)]
    public async Task What_the_original_is_never_changes(string column, object? value)
    {
        var (site, asset) = await SeedAsync("mda-settled");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _harness.ChangeAsync(site, db =>
            db.Entry(db.Set<MediaAsset>().Single(m => m.Id == asset.Id)).Property(column).CurrentValue =
                value ?? MediaAssetRows.Created.AddDays(-1)));
        Assert.Contains($"'{nameof(MediaAsset)}.{column}'", error.Message, StringComparison.Ordinal);

        var read = await ReadAsync(site, asset.Id);
        Assert.Equal(
            (asset.FileName, asset.Type, asset.SizeBytes, asset.CreatedAt),
            (read.FileName, read.Type, read.SizeBytes, read.CreatedAt));
        Assert.Equal(asset.ContentHash, read.ContentHash);
    }

    // The way a photo goes, through EF Core: each step saved and the table content at each, and a refusal at the end.
    [Fact]
    public async Task A_photo_goes_from_staged_to_ready_and_may_be_refused()
    {
        var world = await _harness.SeedAsync("mda-steps");
        var site = world.A.Id;
        var asset = MediaAssetRows.NewStaged();
        await _harness.ChangeAsync(site, db => db.Add(asset));

        await ChangeAsync(m => m.Accept());
        Assert.Equal((MediaStatus.Accepted, $"{site}/{asset.Id}", null, null), await StateAsync());

        await ChangeAsync(m => m.MakeReady(10, 20));
        Assert.Equal((MediaStatus.Ready, $"{site}/{asset.Id}", (int?)10, (int?)20), await StateAsync());

        await ChangeAsync(m => m.Reject(MediaProblem.Unreadable));
        Assert.Equal((MediaStatus.Rejected, null, null, null), await StateAsync());

        Task ChangeAsync(Action<MediaAsset> change) =>
            _harness.ChangeAsync(site, db => change(db.Set<MediaAsset>().Single(m => m.Id == asset.Id)));

        async Task<(MediaStatus, string?, int?, int?)> StateAsync()
        {
            var read = await ReadAsync(site, asset.Id);
            return (read.Status, read.OriginalBlob, read.Width, read.Height);
        }
    }

    // The row version refuses a save from a stale read, so two editors never silently overwrite each other.
    [Fact]
    public async Task A_stale_save_is_refused()
    {
        var (site, asset) = await SeedAsync("mda-stale");
        await using var first = _harness.In(site);
        var stale = await Db(first).Set<MediaAsset>().SingleAsync(m => m.Id == asset.Id);

        await _harness.ChangeAsync(site, db => db.Set<MediaAsset>().Single(m => m.Id == asset.Id).Caption = "Another caption");

        stale.Caption = "A stale caption";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Db(first).SaveChangesAsync());
    }

    // Rolling the migration back refuses while any photo exists, before it drops anything. Run inside a transaction that is
    // rolled back, so the shared database keeps its table.
    [Fact]
    public async Task Rolling_back_refuses_while_an_asset_exists()
    {
        var down = new PantryPress.MigrationService.Migrations.MediaAssets().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Equal("MediaAssets", Assert.IsType<DropTableOperation>(Assert.Single(down.Skip(1))).Name);

        // Held from the check to the drop, so no photo is added between them.
        Assert.Contains("[MediaAssets] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        await SeedAsync("mda-rollback");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(RollbackRefused, error.Number);
        await transaction.RollbackAsync();
    }

    // PP6.2: rolling back who uploaded each photo would forget it for good, so it is refused while any photo records one, and
    // goes through once none does. Run inside a transaction that is rolled back, so the shared database keeps its column.
    [Fact]
    public async Task Rolling_back_the_uploader_refuses_while_a_photo_records_one()
    {
        var down = new PantryPress.MigrationService.Migrations.MediaUploader().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        var dropped = Assert.IsType<DropColumnOperation>(Assert.Single(down.Skip(1)));
        Assert.Equal(("MediaAssets", nameof(MediaAsset.CreatedByAccountId)), (dropped.Table, dropped.Name));
        Assert.Contains("[MediaAssets] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        var (site, asset) = await SeedAsync("mda-uploader");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        // Every other photo's uploader is cleared inside the transaction first, so the guard answers for this one alone.
        await database.ExecuteSqlRawAsync("UPDATE [MediaAssets] SET [CreatedByAccountId] = NULL");
        await database.ExecuteSqlRawAsync(
            "UPDATE [MediaAssets] SET [CreatedByAccountId] = NEWID() WHERE [SiteId] = {0} AND [Id] = {1}",
            site.Value,
            asset.Id.Value);
        var error = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(UploaderRollbackRefused, error.Number);
        await transaction.RollbackAsync();

        await using var none = await database.BeginTransactionAsync();
        await database.ExecuteSqlRawAsync("UPDATE [MediaAssets] SET [CreatedByAccountId] = NULL");
        await database.ExecuteSqlRawAsync(guard.Sql);
        await none.RollbackAsync();
    }

    // The guard's other side: with no photo at all it lets the rollback through. Every photo in the shared database is
    // removed inside a transaction that is rolled back, so the other tests' photos come back.
    [Fact]
    public async Task Rolling_back_proceeds_when_no_asset_exists()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.MediaAssets().DownOperations[0]);

        await SeedAsync("mda-rollback-empty");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        await database.ExecuteSqlRawAsync("DELETE FROM [MediaAssets]");
        await database.ExecuteSqlRawAsync(guard.Sql);
        await transaction.RollbackAsync();
    }

    // The columns as the migration made them, not as the model says; a hand edit of the migration alone would show here.
    [Theory]
    [InlineData("OriginalBlob", "nvarchar", MediaAssetConfiguration.OriginalBlobLength * 2, MediaAssetConfiguration.BinaryCollation)]
    [InlineData("ContentHash", "varbinary", MediaAssetConfiguration.ContentHashLength, null)]
    [InlineData("FocalX", "smallint", 2, null)]
    [InlineData("FocalY", "smallint", 2, null)]
    public async Task The_migrated_columns_are_what_the_checks_rely_on(string name, string type, int length, string? collation)
    {
        await using var scope = _harness.Scope();
        var column = await Db(scope).Database.SqlQueryRaw<MigratedColumn>(
            "SELECT t.[name] AS [Type], c.[max_length] AS [MaxLength], c.[collation_name] AS [Collation] "
            + "FROM sys.columns c JOIN sys.types t ON t.[user_type_id] = c.[user_type_id] "
            + "WHERE c.[object_id] = OBJECT_ID(N'dbo.MediaAssets') AND c.[name] = @name",
            new SqlParameter("@name", name)).SingleAsync();

        Assert.Equal(new MigratedColumn(type, (short)length, collation), column);
    }

    // Nothing else of the table is optional. A missing value passes every check, so only the column can refuse it.
    [Theory]
    [InlineData("FileName")]
    [InlineData("Type")]
    [InlineData("SizeBytes")]
    [InlineData("ContentHash")]
    [InlineData("FocalX")]
    [InlineData("FocalY")]
    [InlineData("Status")]
    [InlineData("CreatedAt")]
    [InlineData("UpdatedAt")]
    public async Task A_missing_value_is_refused(string column)
    {
        var (site, asset) = await SeedAsync("mda-null");

        var error = await Assert.ThrowsAsync<SqlException>(() => SetAsync(site, asset.Id, $"[{column}] = NULL"));

        Assert.Equal(CannotInsertNull, error.Number);
    }

    // The key as the migration made it, led by the site, and no other index.
    [Fact]
    public async Task The_migrated_key_is_led_by_the_site()
    {
        await using var scope = _harness.Scope();

        var columns = await Db(scope).Database.SqlQueryRaw<string>(
            "SELECT i.[name] + N':' + c.[name] AS [Value] FROM sys.indexes i "
            + "JOIN sys.index_columns ic ON ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id] "
            + "JOIN sys.columns c ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id] "
            + "WHERE i.[object_id] = OBJECT_ID(N'dbo.MediaAssets') ORDER BY i.[name], ic.[key_ordinal]").ToListAsync();

        Assert.Equal(
            [
                "IX_MediaAssets_List:SiteId", "IX_MediaAssets_List:CreatedAt", "IX_MediaAssets_List:Id",
                "IX_MediaAssets_Storage:SiteId", "IX_MediaAssets_Storage:Status", "IX_MediaAssets_Storage:SizeBytes",
                "PK_MediaAssets:SiteId", "PK_MediaAssets:Id",
            ],
            columns);
    }

    // What the migrations do: one table, then its problem's column, check, and the list's index (PP6.6), with exactly the
    // model's checks between them, and nothing destructive. It also holds the clauses no row can tell apart from another
    // check to what the model says.
    [Fact]
    public void The_migration_adds_one_table_with_the_models_checks()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var model = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MediaAsset))!;

        var table = Assert.IsType<CreateTableOperation>(
            Assert.Single(new PantryPress.MigrationService.Migrations.MediaAssets().UpOperations));
        var library = new PantryPress.MigrationService.Migrations.MediaLibrary().UpOperations;
        var problem = Assert.IsType<AddColumnOperation>(library[0]);
        var index = Assert.IsType<CreateIndexOperation>(library[1]);
        var added = Assert.IsType<AddCheckConstraintOperation>(library[2]);
        Assert.Equal(3, library.Count);

        Assert.Equal(MediaAssetConfiguration.TableName, table.Name);
        Assert.Equal((MediaAssetConfiguration.TableName, nameof(MediaAsset.Problem), true), (problem.Table, problem.Name, problem.IsNullable));
        Assert.Equal((MediaAssetConfiguration.ListIndexName, false), (index.Name, index.IsUnique));
        Assert.Equal(["SiteId", "CreatedAt", "Id"], index.Columns);

        // PP6.8: the storage's index alone, led by the site, and nothing else - no row changes.
        var storage = Assert.IsType<CreateIndexOperation>(
            Assert.Single(new PantryPress.MigrationService.Migrations.MediaStorageQuota().UpOperations));
        Assert.Equal((MediaAssetConfiguration.StorageIndexName, MediaAssetConfiguration.TableName, false), (storage.Name, storage.Table, storage.IsUnique));
        Assert.Equal(["SiteId", "Status", "SizeBytes"], storage.Columns);
        var edit = new PantryPress.MigrationService.Migrations.MediaEditVersion().UpOperations;
        var editColumn = Assert.IsType<AddColumnOperation>(edit[0]);
        var editCheck = Assert.IsType<AddCheckConstraintOperation>(Assert.Single(edit.Skip(1)));
        Assert.Equal((nameof(MediaAsset.EditVersion), false, (object?)0), (editColumn.Name, editColumn.IsNullable, editColumn.DefaultValue));
        Assert.Equal(
            model.GetCheckConstraints().Select(c => (c.Name!, c.Sql)).Order(),
            table.CheckConstraints.Select(c => (c.Name, c.Sql)).Append((added.Name, added.Sql)).Append((editCheck.Name, editCheck.Sql)).Order());
    }

    // PP6.6: rolling back what went wrong with each photo would forget it for good, so it is refused while any photo records
    // one, and goes through once none does. Run inside a transaction that is rolled back, so the shared database keeps it.
    [Fact]
    public async Task Rolling_back_the_problem_refuses_while_a_photo_records_one()
    {
        var down = new PantryPress.MigrationService.Migrations.MediaLibrary().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Contains("[MediaAssets] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        var dropped = Assert.IsType<DropColumnOperation>(down[^1]);
        Assert.Equal(("MediaAssets", nameof(MediaAsset.Problem)), (dropped.Table, dropped.Name));

        var (site, asset) = await SeedAsync("mda-problem");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        // Every other photo's problem is cleared inside the transaction first, so the guard answers for this one alone.
        await database.ExecuteSqlRawAsync("UPDATE [MediaAssets] SET [Problem] = NULL");
        await database.ExecuteSqlRawAsync(
            "UPDATE [MediaAssets] SET [Problem] = 9 WHERE [SiteId] = {0} AND [Id] = {1}",
            site.Value,
            asset.Id.Value);
        var error = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(ProblemRollbackRefused, error.Number);
        await transaction.RollbackAsync();

        await using var none = await database.BeginTransactionAsync();
        await database.ExecuteSqlRawAsync("UPDATE [MediaAssets] SET [Problem] = NULL");
        await database.ExecuteSqlRawAsync(guard.Sql);
        await none.RollbackAsync();
    }

    // The list's index as the migration made it: led by the site (tenancy.md rule 1).
    [Fact]
    public async Task The_migrated_list_index_is_led_by_the_site()
    {
        await using var scope = _harness.Scope();

        var columns = await Db(scope).Database.SqlQueryRaw<string>(
            "SELECT c.[name] AS [Value] FROM sys.indexes i "
            + "JOIN sys.index_columns ic ON ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id] "
            + "JOIN sys.columns c ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id] "
            + "WHERE i.[object_id] = OBJECT_ID(N'dbo.MediaAssets') AND i.[name] = N'IX_MediaAssets_List' "
            + "ORDER BY ic.[key_ordinal]").ToListAsync();

        Assert.Equal(["SiteId", "CreatedAt", "Id"], columns);
    }

    // Every type is kept and read back, so none is missing from the table's list.
    [Theory]
    [InlineData(MediaType.Jpeg)]
    [InlineData(MediaType.Png)]
    [InlineData(MediaType.WebP)]
    [InlineData(MediaType.Heic)]
    public async Task Every_type_is_kept(MediaType type)
    {
        var world = await _harness.SeedAsync("mda-type");
        var asset = MediaAssetRows.NewStaged();
        MediaAssetRows.Plant(asset, nameof(MediaAsset.Type), type);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(asset));

        Assert.Equal(type, (await ReadAsync(world.A.Id, asset.Id)).Type);
    }

    // The row is NewReady's: ready, every field filled. Where one change breaks more than one check, each is named. @own is
    // the row's own site folder, @name its own id, and @other the folder of a site it is not.
    public static TheoryData<string, string[]> Refusals => new()
    {
        { "[FileName] = N''", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[FileName] = N'   '", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[FileName] = N'a/b.jpg'", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[FileName] = N'/a.jpg'", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[FileName] = N'a\\b.jpg'", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[FileName] = N'b.jpg\\'", [MediaAssetConfiguration.FileNameConstraintName] },
        { "[Type] = 0", [MediaAssetConfiguration.TypeConstraintName] },
        { "[Type] = 5", [MediaAssetConfiguration.TypeConstraintName] },
        { "[Type] = -1", [MediaAssetConfiguration.TypeConstraintName] },
        { "[SizeBytes] = 0", [MediaAssetConfiguration.SizeBytesConstraintName] },
        { "[SizeBytes] = -1", [MediaAssetConfiguration.SizeBytesConstraintName] },
        { "[ContentHash] = 0x", [MediaAssetConfiguration.ContentHashConstraintName] },
        { "[ContentHash] = 0x01", [MediaAssetConfiguration.ContentHashConstraintName] },
        { "[OriginalBlob] = N''", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @name", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @other + @name", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own + LOWER(CONVERT(nvarchar(36), NEWID()))", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = UPPER(@own) + @name", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own + UPPER(@name)", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own + N' ' + LEFT(@name, 35)", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = LEFT(@own, 36) + N'-' + @name", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own + LEFT(@name, 35)", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = @own + LEFT(@name, 35) + N'.'", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = N'../' + @own + LEFT(@name, 33)", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = N'/' + @own + LEFT(@name, 35)", [MediaAssetConfiguration.OriginalBlobConstraintName] },
        { "[OriginalBlob] = NULL", [MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[Status] = 1, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[Status] = 0, [Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[Status] = 3, [Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[Width] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Height] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Width] = 0", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Height] = 0", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Width] = -1", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Height] = -1", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Status] = 1", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Status] = 1, [Width] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Status] = 1, [Height] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Status] = 0, [OriginalBlob] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[Status] = 3, [OriginalBlob] = NULL", [MediaAssetConfiguration.DimensionsConstraintName] },
        { "[AltText] = N''", [MediaAssetConfiguration.TextConstraintName] },
        { "[AltText] = N'  '", [MediaAssetConfiguration.TextConstraintName] },
        { "[Caption] = N''", [MediaAssetConfiguration.TextConstraintName] },
        { "[Caption] = N'  '", [MediaAssetConfiguration.TextConstraintName] },
        { "[Credit] = N''", [MediaAssetConfiguration.TextConstraintName] },
        { "[Credit] = N'  '", [MediaAssetConfiguration.TextConstraintName] },
        { "[FocalX] = -1", [MediaAssetConfiguration.FocalPointConstraintName] },
        { "[FocalX] = 1001", [MediaAssetConfiguration.FocalPointConstraintName] },
        { "[FocalY] = -1", [MediaAssetConfiguration.FocalPointConstraintName] },
        { "[FocalY] = 1001", [MediaAssetConfiguration.FocalPointConstraintName] },
        { "[Status] = 4, [Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.StatusConstraintName, MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[Status] = -1, [Width] = NULL, [Height] = NULL", [MediaAssetConfiguration.StatusConstraintName, MediaAssetConfiguration.OriginalKeptConstraintName] },
        { "[UpdatedAt] = DATEADD(second, -1, [CreatedAt])", [MediaAssetConfiguration.UpdatedAtConstraintName] },
        { "[EditVersion] = -1", [MediaAssetConfiguration.EditVersionConstraintName] },
        { "[Problem] = 0", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Problem] = 11", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Problem] = 1", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Problem] = 8", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Status] = 1, [Width] = NULL, [Height] = NULL, [Problem] = 9", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Status] = 0, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = 1", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = 9", [MediaAssetConfiguration.ProblemConstraintName] },
        { "[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = 10", [MediaAssetConfiguration.ProblemConstraintName] },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task The_table_refuses_a_bad_row(string set, string[] constraints)
    {
        var (site, asset) = await SeedAsync("mda-refuse");

        var error = await Assert.ThrowsAsync<SqlException>(() => SetAsync(site, asset.Id, set));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(constraints, c => error.Message.Contains($"\"{c}\"", StringComparison.Ordinal));
    }

    // The same row's legal moves, so the refusals above are the checks' and not the row's.
    [Theory]
    [InlineData("[Status] = 1, [Width] = NULL, [Height] = NULL")]
    [InlineData("[Status] = 0, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL")]
    [InlineData("[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL")]
    [InlineData("[OriginalBlob] = @own + @name")]
    [InlineData("[Width] = 2147483647, [Height] = 1")]
    [InlineData("[FileName] = N'a'")]
    [InlineData("[FileName] = N'a' + NCHAR(65295) + N'b.jpg'")]
    [InlineData("[AltText] = NULL, [Caption] = NULL, [Credit] = NULL")]
    [InlineData("[FocalX] = 0, [FocalY] = 1000")]
    [InlineData("[Type] = 4, [SizeBytes] = 1, [UpdatedAt] = [CreatedAt]")]
    [InlineData("[FileName] = N'..jpg'")]
    [InlineData("[Problem] = 9")]
    [InlineData("[Problem] = 10")]
    [InlineData("[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = 1")]
    [InlineData("[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = 8")]
    [InlineData("[Status] = 3, [OriginalBlob] = NULL, [Width] = NULL, [Height] = NULL, [Problem] = NULL")]
    public async Task The_table_takes_a_good_row(string set)
    {
        var (site, asset) = await SeedAsync("mda-accept");

        Assert.Equal(1, await SetAsync(site, asset.Id, set));
    }

    // The clause is the case's own constant; everything else goes as parameters. Raw SQL, past every .NET rule, as a bug or
    // an operator's script would make it.
    private async Task<int> SetAsync(SiteId site, MediaAssetId id, string set)
    {
        await using var scope = _harness.Scope();
        return await Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [MediaAssets] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", id.Value),
            new SqlParameter("@own", $"{site}/"),
            new SqlParameter("@name", $"{id}"),
            new SqlParameter("@other", $"{Guid.NewGuid():D}/"));
    }

    private async Task<(SiteId Site, MediaAsset Asset)> SeedAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        var asset = MediaAssetRows.NewReady(world.A.Id);
        await _harness.ChangeAsync(world.A.Id, db => db.Add(asset));
        return (world.A.Id, asset);
    }

    private async Task<MediaAsset> ReadAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<MediaAsset>().AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private sealed record MigratedColumn(string Type, short MaxLength, string? Collation);
}
