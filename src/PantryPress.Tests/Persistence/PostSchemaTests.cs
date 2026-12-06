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

// PP5.3: the posts table against the schema the migration service applies. A post comes back exactly as written - the
// blogger's words byte for byte, the body as the canonical writer wrote it - and, beneath the .NET rules, the table refuses
// what its checks and keys rule out. Each refusal case breaks one check alone, so the constraint that answers is the one
// under test.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int DuplicateIndexKey = 2601;
    private const int RollbackRefused = 51016;

    // String or binary data would be truncated: 2628 names the column (SQL Server 2019 on), 8152 is the older message.
    private static readonly int[] Truncation = [2628, 8152];

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_post_comes_back_exactly()
    {
        var (site, post) = await SeedPostAsync("pst-whole");

        await using var scope = _harness.In(site);
        var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);

        Assert.Equal(site, read.SiteId);
        Assert.Equal(
            (post.Title, post.Slug, post.Excerpt, post.Body, post.AuthorAccountId, post.SeoTitle, post.MetaDescription, post.CanonicalUrl),
            (read.Title, read.Slug, read.Excerpt, read.Body, read.AuthorAccountId, read.SeoTitle, read.MetaDescription, read.CanonicalUrl));
        Assert.Equal((PostStatus.Published, null, PostRows.Published), (read.Status, read.ScheduledAt, read.FirstPublishedAt));
        Assert.Equal((PostRows.Created, PostRows.Published), (read.CreatedAt, read.UpdatedAt));
        Assert.NotEmpty(read.Version);
    }

    // The title, excerpt, SEO title, and meta description are the blogger's words, never trimmed, normalized, or re-encoded:
    // the recipe tables' wording corpus, as far as the narrowest of them (the SEO title) holds, and a title at its limit.
    [Fact]
    public async Task The_bloggers_wording_comes_back_byte_for_byte()
    {
        var world = await _harness.SeedAsync("pst-words");
        var wording = RecipeSchemaTests.Wording.Where(w => w.Length <= PostLimits.MaxSeoTitleLength).ToList();
        var posts = wording.Select((words, i) =>
        {
            var post = PostRows.NewPost(slug: $"words-{i}");
            (post.Title, post.Excerpt, post.SeoTitle, post.MetaDescription) = (words, words, words, words);
            return post;
        }).ToList();
        var longest = PostRows.NewPost(slug: "words-longest");
        longest.Title = new string('x', PostLimits.MaxTitleLength);
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange([.. posts, longest]));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().ToDictionaryAsync(p => p.Id);

        Assert.Contains("  two spaces before", wording);
        Assert.Contains("three spaces after   ", wording);
        Assert.Contains("crème fraîche", wording);
        Assert.Equal(wording, posts.Select(p => read[p.Id].Title), StringComparer.Ordinal);
        Assert.Equal(wording, posts.Select(p => read[p.Id].Excerpt), StringComparer.Ordinal);
        Assert.Equal(wording, posts.Select(p => read[p.Id].SeoTitle), StringComparer.Ordinal);
        Assert.Equal(wording, posts.Select(p => read[p.Id].MetaDescription), StringComparer.Ordinal);
        Assert.Equal(longest.Title, read[longest.Id].Title, StringComparer.Ordinal);
    }

    // The body is stored as the canonical writer's text and read back as the very same text, every block and mark included,
    // so a revision's hash of it (PP5.4) never moves by a round trip.
    [Fact]
    public async Task The_body_comes_back_byte_for_byte()
    {
        var world = await _harness.SeedAsync("pst-body");
        var full = PostRows.NewPost(slug: "full");
        full.SetBody(PostRows.EveryBlock());
        var empty = PostRows.NewDraft("empty");
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(full, empty));

        await using var scope = _harness.In(world.A.Id);
        var db = Db(scope);
        Assert.Equal(BlockDocumentJson.Write(PostRows.EveryBlock()), (await db.Set<Post>().AsNoTracking().SingleAsync(p => p.Id == full.Id)).Body, StringComparer.Ordinal);
        Assert.Equal(Post.EmptyBody, (await db.Set<Post>().AsNoTracking().SingleAsync(p => p.Id == empty.Id)).Body, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Rows_at_every_limit_are_accepted_and_read_back()
    {
        var world = await _harness.SeedAsync("pst-limits");
        var bare = PostRows.NewDraft("a");
        var longest = PostRows.NewPost(slug: "0" + string.Concat(Enumerable.Repeat("-9z", (PostLimits.MaxSlugLength - 1) / 3)));
        (longest.Title, longest.Excerpt) = (new string('t', PostLimits.MaxTitleLength), new string('e', PostLimits.MaxExcerptLength));
        (longest.SeoTitle, longest.MetaDescription) = (new string('s', PostLimits.MaxSeoTitleLength), new string('m', PostLimits.MaxMetaDescriptionLength));
        longest.CanonicalUrl = "https://" + new string('c', PostLimits.MaxCanonicalUrlLength - "https://".Length);
        var https = PostRows.NewPost(slug: "https");
        https.CanonicalUrl = "https://a";
        var http = PostRows.NewPost(slug: "http");
        http.CanonicalUrl = "http://a";

        // A first publish to come; an unpublished post set to come back; one taken down; and an import that went live
        // before it came here.
        var scheduled = PostRows.NewDraft("scheduled");
        (scheduled.Status, scheduled.ScheduledAt) = (PostStatus.Scheduled, PostRows.Published);
        var rescheduled = PostRows.NewPost(slug: "rescheduled");
        (rescheduled.Status, rescheduled.ScheduledAt) = (PostStatus.Scheduled, PostRows.Published.AddDays(1));
        var unpublished = PostRows.NewPost(slug: "unpublished");
        unpublished.Status = PostStatus.Unpublished;
        var imported = PostRows.NewPost(slug: "imported");
        (imported.FirstPublishedAt, imported.AuthorAccountId) = (PostRows.Created.AddYears(-6), null);

        Post[] posts = [bare, longest, https, http, scheduled, rescheduled, unpublished, imported];
        await _harness.ChangeAsync(world.A.Id, db => db.AddRange(posts));

        await using var scope = _harness.In(world.A.Id);
        var read = await Db(scope).Set<Post>().AsNoTracking().ToDictionaryAsync(p => p.Id);

        var readBare = read[bare.Id];
        Assert.Equal(("a", PostStatus.Draft), (readBare.Slug, readBare.Status));
        Assert.All(
            new object?[] { readBare.Excerpt, readBare.AuthorAccountId, readBare.SeoTitle, readBare.MetaDescription, readBare.CanonicalUrl, readBare.ScheduledAt, readBare.FirstPublishedAt },
            Assert.Null);

        var readLongest = read[longest.Id];
        Assert.Equal(PostLimits.MaxSlugLength, readLongest.Slug.Length);
        Assert.Equal(
            (longest.Slug, longest.Title, longest.Excerpt, longest.SeoTitle, longest.MetaDescription, longest.CanonicalUrl),
            (readLongest.Slug, readLongest.Title, readLongest.Excerpt, readLongest.SeoTitle, readLongest.MetaDescription, readLongest.CanonicalUrl));

        Assert.Equal(("https://a", "http://a"), (read[https.Id].CanonicalUrl, read[http.Id].CanonicalUrl));
        Assert.Equal((PostStatus.Scheduled, PostRows.Published, null), (read[scheduled.Id].Status, read[scheduled.Id].ScheduledAt, read[scheduled.Id].FirstPublishedAt));
        Assert.Equal((PostStatus.Scheduled, PostRows.Published), (read[rescheduled.Id].Status, read[rescheduled.Id].FirstPublishedAt));
        Assert.Equal((PostStatus.Unpublished, PostRows.Published), (read[unpublished.Id].Status, read[unpublished.Id].FirstPublishedAt));
        Assert.Equal(PostRows.Created.AddYears(-6), read[imported.Id].FirstPublishedAt);
        Assert.Null(read[imported.Id].AuthorAccountId);
    }

    // Words past a column's size are refused, never cut short - through EF Core and through raw SQL alike - and the row that
    // was there is unchanged.
    [Theory]
    [InlineData(nameof(Post.Title), PostLimits.MaxTitleLength)]
    [InlineData(nameof(Post.Slug), PostLimits.MaxSlugLength)]
    [InlineData(nameof(Post.Excerpt), PostLimits.MaxExcerptLength)]
    [InlineData(nameof(Post.SeoTitle), PostLimits.MaxSeoTitleLength)]
    [InlineData(nameof(Post.MetaDescription), PostLimits.MaxMetaDescriptionLength)]
    [InlineData(nameof(Post.CanonicalUrl), PostLimits.MaxCanonicalUrlLength)]
    public async Task Text_one_past_its_limit_is_refused_not_cut(string column, int limit)
    {
        var (site, post) = await SeedPostAsync("pst-too-long");
        var tooLong = column switch
        {
            nameof(Post.Slug) => new string('s', limit + 1),
            nameof(Post.CanonicalUrl) => "https://" + new string('c', limit + 1 - "https://".Length),
            _ => new string('x', limit + 1),
        };

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(site, db =>
        {
            var row = db.Set<Post>().Single(p => p.Id == post.Id);
            typeof(Post).GetProperty(column)!.SetValue(row, tooLong);
        }));
        Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, Truncation);

        await using (var scope = _harness.Scope())
        {
            var raw = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
                string.Concat("UPDATE [Posts] SET [", column, "] = @text WHERE [SiteId] = @site AND [Id] = @id"),
                new SqlParameter("@text", System.Data.SqlDbType.NVarChar, -1) { Value = tooLong },
                new SqlParameter("@site", site.Value),
                new SqlParameter("@id", post.Id.Value)));
            Assert.Contains(raw.Number, Truncation);
        }

        await using (var scope = _harness.In(site))
        {
            var read = await Db(scope).Set<Post>().AsNoTracking().SingleAsync(p => p.Id == post.Id);
            Assert.Equal(typeof(Post).GetProperty(column)!.GetValue(post), typeof(Post).GetProperty(column)!.GetValue(read));
        }
    }

    // One address per post on a site, drafts included (POST-007): a second post at a slug the site already has is refused by
    // the unique index, whatever either post's status.
    [Fact]
    public async Task A_site_holds_a_slug_once()
    {
        var (site, post) = await SeedPostAsync("pst-slug-twice");

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(site, db => db.Add(PostRows.NewDraft(post.Slug))));

        var sql = Assert.IsType<SqlException>(error.InnerException);
        Assert.Equal(DuplicateIndexKey, sql.Number);
        Assert.Contains($"'{PostConfiguration.SlugIndexName}'", sql.Message, StringComparison.Ordinal);
    }

    // A slug arrives through EF Core as the save sends it. Letters outside ASCII - a look-alike of a real one included - are
    // refused, never turned into the letter they resemble. Against a varchar column the full-width "a", "ā", and "ı" were
    // stored as ASCII letters, through EF Core and raw SQL alike, which is why the column is nvarchar (PP5.3).
    [Theory]
    [InlineData(0xFF41)] // FULLWIDTH LATIN SMALL LETTER A
    [InlineData(0x0430)] // CYRILLIC SMALL LETTER A
    [InlineData(0x00E9)] // LATIN SMALL LETTER E WITH ACUTE
    [InlineData(0x0101)] // LATIN SMALL LETTER A WITH MACRON
    [InlineData(0x0131)] // LATIN SMALL LETTER DOTLESS I
    [InlineData(0x212A)] // KELVIN SIGN, which lower-cases to k
    public async Task A_slug_outside_ascii_is_refused_through_ef_core(int codePoint)
    {
        var world = await _harness.SeedAsync("pst-slug-ascii");

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => _harness.ChangeAsync(
            world.A.Id,
            db => db.Add(PostRows.NewDraft("tart" + char.ConvertFromUtf32(codePoint)))));

        var sql = Assert.IsType<SqlException>(error.InnerException);
        Assert.Equal(CheckViolation, sql.Number);
        Assert.Contains($"\"{PostConfiguration.SlugShapeConstraintName}\"", sql.Message, StringComparison.Ordinal);
    }

    // The row version refuses a save from a stale read, so two editors never silently overwrite each other.
    [Fact]
    public async Task A_stale_post_save_is_refused()
    {
        var (site, post) = await SeedPostAsync("pst-stale");
        await using var first = _harness.In(site);
        var stale = await Db(first).Set<Post>().SingleAsync(p => p.Id == post.Id);

        await _harness.ChangeAsync(site, db => db.Set<Post>().Single(p => p.Id == post.Id).Title = "Lemon tart, again");

        stale.Title = "Lemon tart, stale";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Db(first).SaveChangesAsync());
    }

    // Rolling the migration back refuses while any post exists, before it drops anything. Run inside a transaction that is
    // rolled back, so the shared database keeps its table.
    [Fact]
    public async Task Rolling_back_refuses_while_a_post_exists()
    {
        var down = new PantryPress.MigrationService.Migrations.Posts().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Equal("Posts", Assert.IsType<DropTableOperation>(Assert.Single(down.Skip(1))).Name);

        // Held from the check to the drop, so no post is added between them.
        Assert.Contains("[Posts] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);

        await SeedPostAsync("pst-rollback");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal(RollbackRefused, error.Number);
        await transaction.RollbackAsync();
    }

    // The guard's other side: with no post at all it lets the rollback through. Every post in the shared database is
    // removed inside a transaction that is rolled back, so the other tests' posts come back. A post's revisions, filing, and
    // redirects cannot go first - revisions are append-only - so the keys that point at posts are set aside inside the same
    // transaction, whichever other tests have run before this one (PP6.6 found it hanging on that order).
    [Fact]
    public async Task Rolling_back_proceeds_when_no_post_exists()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.Posts().DownOperations[0]);

        await SeedPostAsync("pst-rollback-empty");
        await using var scope = _harness.Scope();
        var database = Db(scope).Database;
        await using var transaction = await database.BeginTransactionAsync();

        await database.ExecuteSqlRawAsync(
            """
            DECLARE @sql nvarchar(max) = N'';
            SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME([parent_object_id])) + N'.'
                + QUOTENAME(OBJECT_NAME([parent_object_id])) + N' NOCHECK CONSTRAINT ' + QUOTENAME([name]) + N';'
            FROM sys.foreign_keys WHERE [referenced_object_id] = OBJECT_ID(N'dbo.Posts');
            EXEC sp_executesql @sql;
            """);
        await database.ExecuteSqlRawAsync("DELETE FROM [Posts]");
        await database.ExecuteSqlRawAsync(guard.Sql);
        await transaction.RollbackAsync();
    }

    // The table as the migration made it, not as the model says: the slug is Unicode and binary, so the shape check sees
    // the character sent and the unique index compares bytes; a hand edit of the migration alone would show here.
    [Fact]
    public async Task The_migrated_slug_column_is_binary_unicode()
    {
        await using var scope = _harness.Scope();
        var column = await Db(scope).Database.SqlQueryRaw<SlugColumn>(
            "SELECT t.[name] AS [Type], c.[max_length] AS [MaxLength], c.[collation_name] AS [Collation] "
            + "FROM sys.columns c JOIN sys.types t ON t.[user_type_id] = c.[user_type_id] "
            + "WHERE c.[object_id] = OBJECT_ID(N'dbo.Posts') AND c.[name] = N'Slug'").SingleAsync();

        Assert.Equal(new SlugColumn("nvarchar", (short)(PostLimits.MaxSlugLength * 2), PostConfiguration.BinaryCollation), column);
    }

    // The row is NewPost's: published, every field filled. Where one change breaks more than one check, each is named.
    public static TheoryData<string, string[]> Refusals => new()
    {
        { "[Title] = N''", [PostConfiguration.TitleConstraintName] },
        { "[Title] = N'   '", [PostConfiguration.TitleConstraintName] },
        { "[Slug] = ''", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = ' '", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'Lemon-tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon_tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon/tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon.tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon-tart '", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = '-lemon'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon-'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = '-'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'lemon--tart'", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'tart' + NCHAR(65345)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'tart' + NCHAR(1072)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'tart' + NCHAR(233)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'tart' + NCHAR(257)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = N'tart' + NCHAR(8490)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Slug] = 'tart' + CHAR(9)", [PostConfiguration.SlugShapeConstraintName] },
        { "[Excerpt] = N''", [PostConfiguration.TextConstraintName] },
        { "[Excerpt] = N'  '", [PostConfiguration.TextConstraintName] },
        { "[SeoTitle] = N''", [PostConfiguration.TextConstraintName] },
        { "[SeoTitle] = N' '", [PostConfiguration.TextConstraintName] },
        { "[MetaDescription] = N''", [PostConfiguration.TextConstraintName] },
        { "[MetaDescription] = N'   '", [PostConfiguration.TextConstraintName] },
        { "[Body] = N''", [PostConfiguration.BodyConstraintName] },
        { "[Body] = N'not json'", [PostConfiguration.BodyConstraintName] },
        { "[Body] = N'[1,'", [PostConfiguration.BodyConstraintName] },
        { "[Body] = N'\"version\":1'", [PostConfiguration.BodyConstraintName] },
        { "[CanonicalUrl] = N''", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'https://'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'http://'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'https://   '", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'http://   '", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'HTTPS://example.com/'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'Http://example.com/'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'ftp://example.com/'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'//example.com/'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'example.com'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N'javascript:alert(1)'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[CanonicalUrl] = N' https://example.com/'", [PostConfiguration.CanonicalUrlConstraintName] },
        { "[Status] = 5", [PostConfiguration.StatusConstraintName, PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = 4, [FirstPublishedAt] = NULL", [PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = -1", [PostConfiguration.StatusConstraintName, PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = 1", [PostConfiguration.ScheduledAtConstraintName] },
        { "[ScheduledAt] = [CreatedAt]", [PostConfiguration.ScheduledAtConstraintName] },
        { "[Status] = 3, [ScheduledAt] = [CreatedAt]", [PostConfiguration.ScheduledAtConstraintName] },
        { "[Status] = 0", [PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = 0, [ScheduledAt] = [CreatedAt]", [PostConfiguration.ScheduledAtConstraintName, PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = 0, [FirstPublishedAt] = NULL, [ScheduledAt] = [CreatedAt]", [PostConfiguration.ScheduledAtConstraintName] },
        { "[FirstPublishedAt] = NULL", [PostConfiguration.FirstPublishedAtConstraintName] },
        { "[Status] = 3, [FirstPublishedAt] = NULL", [PostConfiguration.FirstPublishedAtConstraintName] },
        { "[UpdatedAt] = DATEADD(second, -1, [CreatedAt])", [PostConfiguration.UpdatedAtConstraintName] },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task The_posts_table_refuses_a_bad_row(string set, string[] constraints)
    {
        var (site, post) = await SeedPostAsync("pst-refuse");
        await using var scope = _harness.Scope();

        // The clause is the case's own constant; the row's key goes as parameters. Raw SQL, past every .NET rule, as a bug or
        // an operator's script would make it.
        var error = await Assert.ThrowsAsync<SqlException>(() => Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [Posts] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", post.Id.Value)));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(constraints, c => error.Message.Contains($"\"{c}\"", StringComparison.Ordinal));
    }

    // The same row's legal moves, so the refusals above are the checks' and not the row's: a published post scheduled to
    // come back is never a draft again, and a scheduled draft may have no first publish.
    [Theory]
    [InlineData("[Status] = 3")]
    [InlineData("[Status] = 1, [ScheduledAt] = [UpdatedAt]")]
    [InlineData("[Status] = 1, [ScheduledAt] = [UpdatedAt], [FirstPublishedAt] = NULL")]
    [InlineData("[Status] = 0, [FirstPublishedAt] = NULL")]
    [InlineData("[Excerpt] = NULL, [SeoTitle] = NULL, [MetaDescription] = NULL, [CanonicalUrl] = NULL, [AuthorAccountId] = NULL")]
    [InlineData("[Slug] = '0-a-9'")]
    public async Task The_posts_table_takes_a_good_row(string set)
    {
        var (site, post) = await SeedPostAsync("pst-accept");
        await using var scope = _harness.Scope();

        Assert.Equal(1, await Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [Posts] SET ", set, " WHERE [SiteId] = @site AND [Id] = @id"),
            new SqlParameter("@site", site.Value),
            new SqlParameter("@id", post.Id.Value)));
    }

    private async Task<(SiteId Site, Post Post)> SeedPostAsync(string prefix)
    {
        var world = await _harness.SeedAsync(prefix);
        var post = PostRows.NewPost();
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));
        return (world.A.Id, post);
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private sealed record SlugColumn(string Type, short MaxLength, string Collation);
}
