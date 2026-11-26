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

// PP5.5: the categories, tags, and filing tables against the schema the migration service applies. A word comes back
// exactly as written, and beneath the .NET rules the table refuses what its checks and keys rule out: a word at an address
// its kind already holds, a filing under another site's post or word, and a slug a code page would have bent. Each refusal
// case breaks one check alone, so the constraint that answers is the one under test.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostTermSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int DuplicateIndexKey = 2601;
    private const int ForeignKeyViolation = 547;
    private const int TermsRollbackRefused = 51020;
    private const int LinksRollbackRefused = 51019;

    // String or binary data would be truncated: 2628 names the column (SQL Server 2019 on), 8152 is the older message.
    private static readonly int[] Truncation = [2628, 8152];

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_word_comes_back_exactly_as_written()
    {
        var world = await _harness.SeedAsync("pts-whole");
        var term = Term("Crème brûlée  ", "creme-brulee", "Sweet things, in order.");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(term));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Id == term.Id);

        Assert.Equal(
            (world.A.Id, PostTermKind.Category, "Crème brûlée  ", "creme-brulee", "Sweet things, in order."),
            (read.SiteId, read.Kind, read.Name, read.Slug, read.Description));
        Assert.NotEmpty(read.Version);
    }

    // The blogger's wording in the shapes a careless store would bend, as the recipe corpus holds them: whatever fits is
    // stored exactly, never trimmed or folded.
    [Fact]
    public async Task The_wording_corpus_is_stored_exactly()
    {
        var world = await _harness.SeedAsync("pts-wording");
        var names = RecipeSchemaTests.Wording.Where(w => w.Length <= PostTermLimits.MaxNameLength).ToList();
        var terms = names.Select((name, i) => Term(name, $"word-{i}")).ToList();
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(terms));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<PostTerm>().AsNoTracking().OrderBy(t => t.Slug).ToListAsync();

        Assert.Equal(
            terms.OrderBy(t => t.Slug, StringComparer.Ordinal).Select(t => t.Name),
            read.OrderBy(t => t.Slug, StringComparer.Ordinal).Select(t => t.Name));
    }

    [Fact]
    public async Task Two_words_of_one_kind_cannot_hold_one_address()
    {
        var world = await _harness.SeedAsync("pts-unique");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Term("Desserts", "desserts")));

        var clash = await Assert.ThrowsAsync<DbUpdateException>(
            () => _harness.ChangeAsync(world.A.Id, db => db.Add(Term("Puddings", "desserts"))));

        Assert.Equal(DuplicateIndexKey, Assert.IsType<SqlException>(clash.InnerException).Number);
    }

    // A category and a tag may hold one address, because the unique index is keyed by kind: their archives sit under
    // different prefixes, since posts own /{slug}/.
    [Fact]
    public async Task A_category_and_a_tag_may_hold_one_address()
    {
        var world = await _harness.SeedAsync("pts-kinds");

        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(Term("Desserts", "desserts"));
            db.Add(Term("Desserts", "desserts", kind: PostTermKind.Tag));
        });

        await using var scope = _harness.In(world.A.Id);
        Assert.Equal(2, await Db(scope).Set<PostTerm>().CountAsync(t => t.Slug == "desserts"));
    }

    // The row is Term's. Where one change breaks more than one check, each is named.
    public static TheoryData<string, string[]> Refusals => new()
    {
        { "[Kind] = 0", [PostTermConfiguration.KindConstraintName] },
        { "[Kind] = 3", [PostTermConfiguration.KindConstraintName] },
        { "[Kind] = -1", [PostTermConfiguration.KindConstraintName] },
        { "[Name] = N''", [PostTermConfiguration.NameConstraintName] },
        { "[Name] = N'   '", [PostTermConfiguration.NameConstraintName] },
        { "[Description] = N''", [PostTermConfiguration.DescriptionConstraintName] },
        { "[Description] = N'  '", [PostTermConfiguration.DescriptionConstraintName] },
        { "[Slug] = N''", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'Desserts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'des serts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'des_serts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'-desserts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'desserts-'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'des--serts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'crème'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'ｄesserts'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'dessertſ'", [PostTermConfiguration.SlugShapeConstraintName] },
        { "[UpdatedAt] = DATEADD(second, -1, [CreatedAt])", [PostTermConfiguration.UpdatedAtConstraintName] },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task The_terms_table_refuses_a_bad_row(string set, string[] constraints)
    {
        var (site, term) = await SeedTermAsync("pts-refuse");
        await using var scope = _harness.Scope();

        // The clause is the case's own constant; the row's key goes as parameters. Raw SQL, past every .NET rule, as a bug
        // or an operator's script would make it.
        var error = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [PostTerms] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", term.Id.Value)));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(constraints, c => error.Message.Contains($"\"{c}\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("[Kind] = 2")]
    [InlineData("[Description] = NULL")]
    [InlineData("[Slug] = N'0-a-9'")]
    [InlineData("[Name] = N' leading and trailing  '")]
    [InlineData("[UpdatedAt] = DATEADD(day, 1, [CreatedAt])")]
    public async Task The_terms_table_takes_a_good_row(string set)
    {
        var (site, term) = await SeedTermAsync("pts-accept");
        await using var scope = _harness.Scope();

        Assert.Equal(1, await Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [PostTerms] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", term.Id.Value)));
    }

    // Unicode and binary, as the migration made it: the shape check sees the character sent, and the unique index compares
    // bytes - a hand edit of the migration alone would show here. The name's collation is the one the list is ordered and
    // paged under.
    [Fact]
    public async Task The_migrated_columns_are_unicode_with_the_collations_they_are_read_under()
    {
        await using var scope = _harness.Scope();
        var columns = await Db(scope).Database.SqlQueryRaw<TermColumn>(
            "SELECT c.[name] AS [Name], t.[name] AS [Type], c.[max_length] AS [MaxLength], c.[collation_name] AS [Collation] "
            + "FROM sys.columns c JOIN sys.types t ON t.[user_type_id] = c.[user_type_id] "
            + "WHERE c.[object_id] = OBJECT_ID(N'dbo.PostTerms') AND c.[name] IN (N'Slug', N'Name')").ToListAsync();

        Assert.Equal(
            [
                new TermColumn("Name", "nvarchar", (short)(PostTermLimits.MaxNameLength * 2), PostTermConfiguration.NameCollation),
                new TermColumn("Slug", "nvarchar", (short)(PostTermLimits.MaxSlugLength * 2), PostTermConfiguration.BinaryCollation),
            ],
            columns.OrderBy(c => c.Name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Text_past_a_column_is_refused_and_never_cut_short()
    {
        var world = await _harness.SeedAsync("pts-long");

        var tooLong = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(Term(new string('x', PostTermLimits.MaxNameLength + 1), "long-name"))));
        Assert.Contains(Assert.IsType<SqlException>(tooLong.InnerException).Number, Truncation);

        var longDescription = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(Term("Desserts", "long-description", new string('x', PostTermLimits.MaxDescriptionLength + 1)))));
        Assert.Contains(Assert.IsType<SqlException>(longDescription.InnerException).Number, Truncation);

        // Raw SQL, past every .NET rule, is refused by the table the same way rather than storing a cut-short name.
        await using var scope = _harness.Scope();
        var raw = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
            "INSERT INTO [PostTerms] ([SiteId], [Id], [Kind], [Name], [Slug], [Description], [CreatedAt], [UpdatedAt]) "
            + "VALUES (@site, @id, 1, @name, N'raw-long', NULL, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())",
            new SqlParameter("@site", world.A.Id.Value),
            new SqlParameter("@id", Guid.NewGuid()),
            new SqlParameter("@name", new string('x', PostTermLimits.MaxNameLength + 1))));
        Assert.Contains(raw.Number, Truncation);

        await using var read = _harness.In(world.A.Id);
        Assert.Empty(await Db(read).Set<PostTerm>().AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task The_longest_name_address_and_description_are_stored_whole()
    {
        var world = await _harness.SeedAsync("pts-longest");
        var term = Term(
            new string('x', PostTermLimits.MaxNameLength),
            new string('a', PostTermLimits.MaxSlugLength),
            new string('y', PostTermLimits.MaxDescriptionLength));

        await _harness.ChangeAsync(world.A.Id, db => db.Add(term));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<PostTerm>().AsNoTracking().SingleAsync(t => t.Id == term.Id);
        Assert.Equal((term.Name, term.Slug, term.Description), (read.Name, read.Slug, read.Description));
    }

    [Fact]
    public async Task A_filing_names_a_post_and_a_word_of_the_same_site()
    {
        var world = await _harness.SeedAsync("pts-link");
        var (post, term) = (PostRows.NewDraft("filed"), Term("Desserts", "desserts"));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(term);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id, Position = 0 });
        });

        await using var scope = _harness.In(world.A.Id);
        var link = await Db(scope).Set<PostTermLink>().AsNoTracking().SingleAsync();
        Assert.Equal((world.A.Id, post.Id, term.Id, 0), (link.SiteId, link.PostId, link.PostTermId, link.Position));
    }

    [Fact]
    public async Task A_filing_under_no_post_or_no_word_is_refused()
    {
        var world = await _harness.SeedAsync("pts-link-nothing");
        var (post, term) = (PostRows.NewDraft("filed"), Term("Desserts", "desserts"));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(term);
        });

        var noPost = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(new PostTermLink { PostId = new PostId(Guid.NewGuid()), PostTermId = term.Id })));
        Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(noPost.InnerException).Number);

        var noTerm = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(new PostTermLink { PostId = post.Id, PostTermId = new PostTermId(Guid.NewGuid()) })));
        Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(noTerm.InnerException).Number);
    }

    [Fact]
    public async Task A_filing_at_a_negative_position_is_refused()
    {
        var world = await _harness.SeedAsync("pts-link-position");
        var (post, term) = (PostRows.NewDraft("filed"), Term("Desserts", "desserts"));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(term);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id, Position = 0 });
        });

        await using var scope = _harness.Scope();
        var error = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
            "UPDATE [PostTermLinks] SET [Position] = -1 WHERE [SiteId] = @site AND [PostId] = @post",
            new SqlParameter("@site", world.A.Id.Value),
            new SqlParameter("@post", post.Id.Value)));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(PostTermLinkConfiguration.PositionConstraintName, error.Message, StringComparison.Ordinal);
    }

    // A filing goes with whichever of the two is removed, in the database itself: a post deleted takes its filing with it,
    // and a word removed comes off its posts, so no post is left filed under a word that is gone.
    [Fact]
    public async Task A_filing_goes_with_the_post_or_the_word_it_names()
    {
        var world = await _harness.SeedAsync("pts-cascade");
        var (post, other, term) = (PostRows.NewDraft("filed"), PostRows.NewDraft("other"), Term("Desserts", "desserts"));
        var second = Term("Quick", "quick", kind: PostTermKind.Tag);
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.AddRange(post, other);
            db.AddRange(term, second);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id });
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = second.Id });
            db.Add(new PostTermLink { PostId = other.Id, PostTermId = term.Id });
        });

        // Through EF Core: the word's removal takes the two filings that named it.
        await using (var scope = _harness.In(world.A.Id))
        {
            Db(scope).Remove(await Db(scope).Set<PostTerm>().SingleAsync(t => t.Id == term.Id));
            await Db(scope).SaveChangesAsync();
            Assert.Equal([second.Id], await Db(scope).Set<PostTermLink>().Select(l => l.PostTermId).Distinct().ToListAsync());
        }

        // And through raw SQL, past EF Core entirely: the post's deletion takes the filing that named it.
        await using (var scope = _harness.Scope())
        {
            Assert.Equal(1, await Db(scope).Database.ExecuteSqlRawAsync(
                "DELETE FROM [Posts] WHERE [SiteId] = @site AND [Id] = @post",
                new SqlParameter("@site", world.A.Id.Value),
                new SqlParameter("@post", post.Id.Value)));
        }

        await using (var scope = _harness.In(world.A.Id))
        {
            Assert.Empty(await Db(scope).Set<PostTermLink>().ToListAsync());
            Assert.Equal([second.Id], await Db(scope).Set<PostTerm>().Select(t => t.Id).ToListAsync());
        }
    }

    // The migration is two tables, their three indexes, and nothing else: no change to a table that was already there, no
    // backfill, and nothing destructive (Template K).
    [Fact]
    public void The_migration_adds_two_tables_and_three_indexes_and_changes_nothing_else()
    {
        var up = new PantryPress.MigrationService.Migrations.PostTaxonomy().UpOperations;

        Assert.Equal(
            [PostTermConfiguration.TableName, PostTermLinkConfiguration.TableName],
            up.OfType<CreateTableOperation>().Select(o => o.Name));
        Assert.Equal(
            new[]
            {
                PostTermLinkConfiguration.TermIndexName, PostTermConfiguration.NameIndexName,
                PostTermConfiguration.SlugIndexName,
            }.Order(StringComparer.Ordinal),
            up.OfType<CreateIndexOperation>().Select(o => o.Name!).Order(StringComparer.Ordinal));
        Assert.Equal(up.Count, up.OfType<CreateTableOperation>().Count() + up.OfType<CreateIndexOperation>().Count());
    }

    // Rolling the migration back refuses while any filing or word exists, before it drops anything. Run inside a
    // transaction that is rolled back, so the shared database keeps its tables.
    [Fact]
    public async Task Rolling_back_refuses_while_a_word_or_a_filing_exists()
    {
        var down = new PantryPress.MigrationService.Migrations.PostTaxonomy().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Equal(
            [PostTermLinkConfiguration.TableName, PostTermConfiguration.TableName],
            down.Skip(1).Cast<DropTableOperation>().Select(o => o.Name));

        // Held from the check to the drop, so nothing is added between them.
        Assert.Contains("[PostTermLinks] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[PostTerms] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        var world = await _harness.SeedAsync("pts-rollback");
        var (post, term) = (PostRows.NewDraft("filed"), Term("Desserts", "desserts"));
        await _harness.ChangeAsync(world.A.Id, db =>
        {
            db.Add(post);
            db.Add(term);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id });
        });

        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        var filed = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(LinksRollbackRefused, filed.Number);

        // With the filings gone, the words themselves still hold it back.
        await database.ExecuteSqlRawAsync("DELETE FROM [PostTermLinks]");
        var worded = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(TermsRollbackRefused, worded.Number);
        await transaction.RollbackAsync();
    }

    // The guard's other side: with no word and no filing at all it lets the rollback through. Every row in the shared
    // database is removed inside a transaction that is rolled back, so the other tests' rows come back.
    [Fact]
    public async Task Rolling_back_proceeds_when_no_word_exists()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.PostTaxonomy().DownOperations[0]);
        var world = await _harness.SeedAsync("pts-rollback-empty");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Term("Desserts", "desserts")));

        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        await database.ExecuteSqlRawAsync("DELETE FROM [PostTermLinks]");
        await database.ExecuteSqlRawAsync("DELETE FROM [PostTerms]");
        await database.ExecuteSqlRawAsync(guard.Sql);
        await transaction.RollbackAsync();
    }

    private async Task<(SiteId Site, PostTerm Term)> SeedTermAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        var term = Term("Desserts", "desserts", "Sweet things.");
        await _harness.ChangeAsync(world.A.Id, db => db.Add(term));
        return (world.A.Id, term);
    }

    private static PostTerm Term(
        string name,
        string slug,
        string? description = null,
        PostTermKind kind = PostTermKind.Category) =>
        new()
        {
            Id = new PostTermId(Guid.NewGuid()),
            Kind = kind,
            Name = name,
            Slug = slug,
            Description = description,
            CreatedAt = PostRows.Created,
            UpdatedAt = PostRows.Created,
        };

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private sealed record TermColumn(string Name, string Type, short MaxLength, string Collation);
}
