using Aspire.Hosting.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.MigrationService;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Posts;

// PP5.5: what the save of a category or tag answers when the database has the last word - the paths a facade's own checks
// cannot reach, because another request got between a check and the save, or because a commit landed and its answer was
// lost. The database is asked again rather than read for error numbers, so these are the only places those answers are
// decided (the site-isolation audit asked for them).
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostTermSaveRecoveryTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // A commit that reached the server and lost its answer: the retry meets its own row rather than adding another, and the
    // word comes back with the version its row holds - so the next save can be read by it, which an empty one could not.
    [Fact]
    public async Task A_new_word_whose_commit_landed_is_answered_with_a_version_a_later_save_can_use()
    {
        var fault = new LandedSaveFault("INSERT INTO [PostTerms]");
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure);
        var site = (await retrying.SeedAsync("ptr-landed")).A.Id;

        PostTermDetail made;
        await using (var scope = retrying.In(site))
        {
            made = Succeeded(await Facade(scope).CreateAsync(
                PostTermKind.Category,
                new CreatePostTermRequest("Desserts", null, null),
                CancellationToken.None));
        }

        Assert.Equal(1, fault.LostAnswers);
        Assert.NotEmpty(made.Version);

        await using (var scope = retrying.In(site))
        {
            var rows = await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync();
            Assert.Equal(made.Version, PostVersion.Write(Assert.Single(rows).Version));
        }

        // The proof that the version is usable: a change read by it is saved rather than refused.
        await using (var scope = retrying.In(site))
        {
            var changed = await Facade(scope).UpdateAsync(
                PostTermKind.Category,
                new PostTermId(made.Id),
                new UpdatePostTermRequest(made.Version, "Puddings", null, null),
                CancellationToken.None);
            Assert.True(changed.IsSuccess, changed.IsSuccess ? string.Empty : changed.Error!.Code);
        }
    }

    // The address another request took between the facade's check and its save: the unique index refuses the row, and the
    // answer is the same friendly one the check gives, never the database's message.
    [Fact]
    public async Task A_clash_no_check_could_have_seen_is_answered_as_a_taken_address()
    {
        var site = await SiteAsync("ptr-clash");
        await _harness.ChangeAsync(site, db => db.Add(Term("Desserts", "desserts")));

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var term = PostTermRules.New(
            new PostTermId(Guid.NewGuid()),
            PostTermKind.Category,
            "Puddings",
            "desserts",
            null,
            PostRows.Created);
        data.StageNew(term);

        Assert.Equal(
            PostTermSaveOutcome.SlugTaken,
            await data.SaveNewAsync(PostTermKind.Category, [term], CancellationToken.None));
        Assert.Single(await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync());
    }

    // The same, for a change moving a word onto an address taken underneath it.
    [Fact]
    public async Task A_change_onto_an_address_taken_underneath_is_answered_as_taken()
    {
        var site = await SiteAsync("ptr-clash-change");
        var mine = Term("Breads", "breads");
        await _harness.ChangeAsync(site, db =>
        {
            db.Add(Term("Desserts", "desserts"));
            db.Add(mine);
        });

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var row = await data.FindTrackedAsync(PostTermKind.Category, mine.Id, CancellationToken.None);
        row!.Slug = "desserts";

        Assert.Equal(
            PostTermSaveOutcome.SlugTaken,
            await data.SaveChangeAsync(PostTermKind.Category, row, removal: false, CancellationToken.None));
        Assert.Equal("breads", (await ReadAsync(site, mine.Id))!.Slug);
    }

    // A word renamed underneath the change: its version has moved, so nothing is saved and the caller reads it again.
    [Fact]
    public async Task A_change_to_a_word_moved_underneath_is_answered_as_changed()
    {
        var site = await SiteAsync("ptr-moved");
        var mine = Term("Desserts", "desserts");
        await _harness.ChangeAsync(site, db => db.Add(mine));

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var row = await data.FindTrackedAsync(PostTermKind.Category, mine.Id, CancellationToken.None);
        await RenameUnderneathAsync(site, mine.Id, "Someone else's");
        row!.Name = "Mine";

        Assert.Equal(
            PostTermSaveOutcome.Changed,
            await data.SaveChangeAsync(PostTermKind.Category, row, removal: false, CancellationToken.None));
        Assert.Equal("Someone else's", (await ReadAsync(site, mine.Id))!.Name);
    }

    // And a word removed underneath it: there is nothing to change, so the route answers as for an id nobody holds.
    [Fact]
    public async Task A_change_to_a_word_removed_underneath_is_answered_as_gone()
    {
        var site = await SiteAsync("ptr-gone");
        var mine = Term("Desserts", "desserts");
        await _harness.ChangeAsync(site, db => db.Add(mine));

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var row = await data.FindTrackedAsync(PostTermKind.Category, mine.Id, CancellationToken.None);
        await _harness.ChangeAsync(site, db => db.Set<PostTerm>().Where(t => t.Id == mine.Id).ExecuteDelete());
        row!.Name = "Mine";

        Assert.Equal(
            PostTermSaveOutcome.Gone,
            await data.SaveChangeAsync(PostTermKind.Category, row, removal: false, CancellationToken.None));
        Assert.Null(await ReadAsync(site, mine.Id));
    }

    // The starter add's own recovery: a request that took one of the offered addresses between this one's read and its save
    // makes the save fail, and the attempt after it sees that word as one the site holds - which is what the caller asked
    // for. Nothing is added twice, and the answer says so.
    [Fact]
    public async Task An_add_from_the_offer_whose_address_was_taken_mid_save_answers_with_it_already_held()
    {
        var plant = new ClashPlanter("dessert");
        await using var planting = await TwoSiteHarness.CreateAsync(database, configure: plant.Configure);
        var site = (await planting.SeedAsync("ptr-add-clash")).A.Id;
        plant.Site = site;
        plant.Connection = await ConnectionAsync();

        await using var scope = planting.In(site);
        var added = Succeeded(await Facade(scope).AddSuggestedCategoriesAsync(
            new AddSuggestedCategoriesRequest(["dessert", "spring"]),
            CancellationToken.None));

        Assert.Equal(1, plant.Plants);
        Assert.Equal(["spring"], added.Added.Select(a => a.Slug));
        Assert.Equal(["dessert"], added.AlreadyHeld);

        var rows = await Db(scope).Set<PostTerm>().AsNoTracking().OrderBy(t => t.Slug).ToListAsync();
        Assert.Equal(["dessert", "spring"], rows.Select(t => t.Slug));
        Assert.All(added.Added, a => Assert.NotEmpty(a.Version));
    }

    // A change whose commit landed and then lost its answer: the retry's statement moves no row, and the word already
    // stands as the change asked, so it is a save - never a conflict reported to the caller for their own change - and the
    // version comes back moved, so the next change is read by the right one. (The bug this pins answered 409.)
    [Fact]
    public async Task A_change_whose_commit_landed_is_not_reported_as_a_conflict()
    {
        var fault = new LandedSaveFault("UPDATE [PostTerms]");
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure);
        var site = (await retrying.SeedAsync("ptr-landed-change")).A.Id;
        PostTermDetail made;
        await using (var scope = retrying.In(site))
        {
            made = Succeeded(await Facade(scope).CreateAsync(
                PostTermKind.Category,
                new CreatePostTermRequest("Deserts", null, null),
                CancellationToken.None));
        }

        PostTermDetail changed;
        await using (var scope = retrying.In(site))
        {
            changed = Succeeded(await Facade(scope).UpdateAsync(
                PostTermKind.Category,
                new PostTermId(made.Id),
                new UpdatePostTermRequest(made.Version, "Desserts", null, null),
                CancellationToken.None));
        }

        Assert.Equal(1, fault.LostAnswers);
        Assert.Equal("Desserts", changed.Name);
        Assert.NotEqual(made.Version, changed.Version);

        await using (var scope = retrying.In(site))
        {
            var row = Assert.Single(await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync());
            Assert.Equal(("Desserts", changed.Version), (row.Name, PostVersion.Write(row.Version)));
        }
    }

    // And a removal whose commit landed: the word is gone, which is what the caller asked, so the answer still says how
    // many posts it came off rather than claiming the word was never there. (The bug this pins answered 404.)
    [Fact]
    public async Task A_removal_whose_commit_landed_still_says_how_many_posts_it_came_off()
    {
        var fault = new LandedSaveFault("DELETE FROM [PostTerms]");
        await using var retrying = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure);
        var site = (await retrying.SeedAsync("ptr-landed-remove")).A.Id;
        var term = Term("Desserts", "desserts");
        var post = PostRows.NewDraft("filed");
        await retrying.ChangeAsync(site, db =>
        {
            db.Add(term);
            db.Add(post);
            db.Add(new PostTermLink { PostId = post.Id, PostTermId = term.Id, Position = 0 });
        });

        await using (var scope = retrying.In(site))
        {
            var removed = Succeeded(await Facade(scope).DeleteAsync(PostTermKind.Category, term.Id, CancellationToken.None));
            Assert.Equal(1, removed.PostsAffected);
        }

        Assert.Equal(1, fault.LostAnswers);
        await using (var scope = retrying.In(site))
        {
            Assert.Empty(await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync());
            Assert.Empty(await Db(scope).Set<PostTermLink>().AsNoTracking().ToListAsync());
            Assert.Equal(1, await Db(scope).Set<Post>().CountAsync());
        }
    }

    // A change someone else made to the very same words is a save too: the word stands as this one asked, so nothing is
    // reported as a conflict the caller could do anything about.
    [Fact]
    public async Task A_change_someone_else_made_to_the_same_words_is_a_save()
    {
        var site = await SiteAsync("ptr-same-words");
        var mine = Term("Deserts", "deserts");
        await _harness.ChangeAsync(site, db => db.Add(mine));

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var row = await data.FindTrackedAsync(PostTermKind.Category, mine.Id, CancellationToken.None);
        await RenameUnderneathAsync(site, mine.Id, "Desserts");
        row!.Name = "Desserts";

        Assert.Equal(
            PostTermSaveOutcome.Saved,
            await data.SaveChangeAsync(PostTermKind.Category, row, removal: false, CancellationToken.None));

        // And the version it answers with is the row's, not the stale one it was read by.
        var stored = await ReadAsync(site, mine.Id);
        Assert.Equal(Convert.ToHexString(stored!.Version), Convert.ToHexString(row.Version));
    }

    // An add that keeps losing an address answers the conflict rather than looping: each attempt reads what the site holds
    // and stages the rest, so three refusals in a row end it.
    [Fact]
    public async Task An_add_that_keeps_losing_an_address_is_refused_after_three_attempts()
    {
        var plant = new ClashPlanter("dessert", "spring", "summer", "winter");
        await using var planting = await TwoSiteHarness.CreateAsync(database, configure: plant.Configure);
        var site = (await planting.SeedAsync("ptr-add-exhausted")).A.Id;
        plant.Site = site;
        plant.Connection = await ConnectionAsync();

        await using var scope = planting.In(site);
        var refused = await Facade(scope).AddSuggestedCategoriesAsync(
            new AddSuggestedCategoriesRequest(["dessert", "spring", "summer", "winter"]),
            CancellationToken.None);

        Assert.Equal(PostErrors.CategorySlugTaken, refused.Error);
        Assert.Equal(3, plant.Plants);

        // Nothing of this call's was saved, and nothing it staged is left behind.
        var rows = await Db(scope).Set<PostTerm>().AsNoTracking().OrderBy(t => t.Slug).ToListAsync();
        Assert.Equal(["dessert", "spring", "summer"], rows.Select(t => t.Slug));
        Assert.All(rows, row => Assert.Equal("Someone else's", row.Name));
        Assert.DoesNotContain(Db(scope).ChangeTracker.Entries<PostTerm>(), e => e.State == EntityState.Added);
    }

    // Two creates racing for one address: the index lets exactly one through, and the other is told the address is taken
    // rather than meeting the database's own message.
    [Fact]
    public async Task Creates_racing_for_one_address_leave_one_word()
    {
        var site = await SiteAsync("ptr-race-create");

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var scope = _harness.In(site);
            return await Facade(scope).CreateAsync(
                PostTermKind.Category,
                new CreatePostTermRequest("Desserts", null, null),
                CancellationToken.None);
        }));

        Assert.Single(answers, a => a.IsSuccess);
        Assert.All(
            answers.Where(a => !a.IsSuccess),
            a => Assert.Equal(PostErrors.CategorySlugTaken, a.Error));

        await using var read = _harness.In(site);
        Assert.Single(await Db(read).Set<PostTerm>().AsNoTracking().ToListAsync());
    }

    // Changes at once, all read by the same version: one is saved and the rest are told the word changed, so no edit is
    // quietly saved over another.
    [Fact]
    public async Task Changes_at_once_leave_one_change_and_refuse_the_rest()
    {
        var site = await SiteAsync("ptr-race-change");
        var term = Term("Deserts", "deserts");
        await _harness.ChangeAsync(site, db => db.Add(term));
        var version = PostVersion.Write((await ReadAsync(site, term.Id))!.Version);

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            await using var scope = _harness.In(site);
            return await Facade(scope).UpdateAsync(
                PostTermKind.Category,
                term.Id,
                new UpdatePostTermRequest(version, $"Desserts {i}", null, null),
                CancellationToken.None);
        }));

        Assert.Single(answers, a => a.IsSuccess);
        Assert.All(answers.Where(a => !a.IsSuccess), a => Assert.Equal(PostErrors.CategoryChanged, a.Error));

        var row = await ReadAsync(site, term.Id);
        Assert.Equal(answers.Single(a => a.IsSuccess).Value!.Name, row!.Name);
    }

    // A save that breaks something other than the address is a bug, not an answer: it is thrown rather than reported as a
    // taken address, so a broken row can never be mistaken for a clash.
    [Fact]
    public async Task A_save_that_breaks_anything_else_is_thrown()
    {
        var site = await SiteAsync("ptr-bug");

        await using var scope = _harness.In(site);
        var data = Data(scope);
        var term = PostTermRules.New(
            new PostTermId(Guid.NewGuid()),
            PostTermKind.Category,
            "   ",
            "blank-name",
            null,
            PostRows.Created);
        data.StageNew(term);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => data.SaveNewAsync(PostTermKind.Category, [term], CancellationToken.None));
        Assert.Empty(await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync());
    }

    // The recovery's own reads are the entered site's: with B holding the very same address, A's second word at it is still
    // refused as A's own clash, and B's row is left exactly as it was.
    [Fact]
    public async Task The_recovery_reads_only_the_entered_sites_words()
    {
        var world = await _harness.SeedAsync("ptr-two-site");
        var onB = Term("B's desserts", "desserts");
        await _harness.ChangeAsync(world.B.Id, db => db.Add(onB));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(Term("Desserts", "desserts")));

        await using var scope = _harness.In(world.A.Id);
        var data = Data(scope);
        var term = PostTermRules.New(
            new PostTermId(Guid.NewGuid()),
            PostTermKind.Category,
            "Puddings",
            "desserts",
            null,
            PostRows.Created);
        data.StageNew(term);

        Assert.Equal(
            PostTermSaveOutcome.SlugTaken,
            await data.SaveNewAsync(PostTermKind.Category, [term], CancellationToken.None));

        var still = await ReadAsync(world.B.Id, onB.Id);
        Assert.Equal(("B's desserts", "desserts"), (still!.Name, still.Slug));
        Assert.Single(await Db(scope).Set<PostTerm>().AsNoTracking().ToListAsync());
    }

    private async Task<string> ConnectionAsync() =>
        await database.App.GetConnectionStringAsync(MigrationServiceExtensions.ConnectionName, CancellationToken.None)
        ?? throw new InvalidOperationException("The test AppHost has no pantrypress connection string.");

    private async Task<SiteId> SiteAsync(string prefix) => (await _harness.SeedAsync(prefix)).A.Id;

    private async Task<PostTerm?> ReadAsync(SiteId site, PostTermId term)
    {
        await using var scope = _harness.In(site);
        return await Db(scope).Set<PostTerm>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == term);
    }

    // A rename by another request, which moves the row's version.
    private async Task RenameUnderneathAsync(SiteId site, PostTermId term, string name) =>
        await _harness.ChangeAsync(
            site,
            db => db.Set<PostTerm>().Where(t => t.Id == term).ExecuteUpdate(set => set.SetProperty(t => t.Name, name)));

    private static PostTerm Term(string name, string slug, PostTermKind kind = PostTermKind.Category) =>
        new()
        {
            Id = new PostTermId(Guid.NewGuid()),
            Kind = kind,
            Name = name,
            Slug = slug,
            CreatedAt = PostRows.Created,
            UpdatedAt = PostRows.Created,
        };

    private static IPostTermsFacade Facade(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPostTermsFacade>();

    private static PostTermsDataLayer Data(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PostTermsDataLayer>();

    private static PantryPressDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

    private static T Succeeded<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? string.Empty : $"{result.Error!.Code}: {result.Error.Title}");
        return result.Value;
    }

    // Another request taking an address in the moment between a save's read and the save itself: it commits on its own
    // connection, so the save that follows it meets a row the facade's check could not have seen.
    private sealed class ClashPlanter(params string[] slugs) : SaveChangesInterceptor
    {
        public SiteId? Site { get; set; }

        public string? Connection { get; set; }

        public int Plants { get; private set; }

        public void Configure(DbContextOptionsBuilder options) => options.AddInterceptors(this);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Site is { } site && Connection is { } connection && Plants < slugs.Length)
            {
                var slug = slugs[Plants++];
                await using var planted = new SqlConnection(connection);
                await planted.OpenAsync(cancellationToken);
                var insert = planted.CreateCommand();
                insert.CommandText =
                    "INSERT INTO [PostTerms] ([SiteId], [Id], [Kind], [Name], [Slug], [Description], [CreatedAt], [UpdatedAt]) "
                    + "VALUES (@site, @id, 1, N'Someone else''s', @slug, NULL, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())";
                insert.Parameters.AddWithValue("@site", site.Value);
                insert.Parameters.AddWithValue("@id", Guid.NewGuid());
                insert.Parameters.AddWithValue("@slug", slug);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
