using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;

namespace PantryPress.Tests.TwoSite;

// PP5.17: a schedule's time come asks its scheduler's standing again - role, reach, and the review policy - and every one
// of those is the standing on the site the delivery entered, never another (tenancy.md rule 10). The shared account is an
// Author on A and an Owner on B, so a role or policy read from the wrong site changes the answer.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class PostReviewDueTwoSiteTests(MigratedDatabase database) : IAsyncLifetime
{
    private static readonly DateTimeOffset December1 = new(2026, 12, 1, 13, 0, 0, TimeSpan.Zero);

    private readonly PostReadinessFacadeTests.ConfirmedAccounts _confirmed = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() =>
        _harness = await TwoSiteHarness.CreateAsync(database, domainServices: services =>
        {
            services.AddSingleton<IAccountPublishingEligibility>(_confirmed);
            services.AddSingleton<IClock>(new FixedClock(December1));
            services.AddPostsWorker();
        });

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // A's policy and A's role decide: the shared account owns B, but on A it is an Author on a blog that asks for review.
    [Fact]
    public async Task The_entered_sites_role_and_policy_decide_not_the_other_sites()
    {
        var world = await SeedAsync("prd-role");
        await SetPolicyAsync(world.A, true);
        var post = await ScheduledAsync(world.A, world.Shared, "shared-on-a");

        Assert.Equal(ScheduledPublishOutcome.MissedReviewRequired, await DueAsync(world.A, post.Id, world.Shared));
        Assert.Equal(PostStatus.Scheduled, (await RowAsync(world.A, post.Id)).Status);
    }

    // B asking for review binds B alone: A's Author's schedule on A, which asks nothing, publishes.
    [Fact]
    public async Task The_other_sites_policy_binds_nothing_here()
    {
        var world = await SeedAsync("prd-policy");
        await SetPolicyAsync(world.B, true);
        var post = await ScheduledAsync(world.A, world.A.Author, "by-the-author");

        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, post.Id, world.A.Author));
    }

    // A message delivered in A that names B's post finds nothing to publish, and B's row never moves.
    [Fact]
    public async Task A_message_naming_the_other_sites_post_is_stale_here()
    {
        var world = await SeedAsync("prd-other");
        var onB = await ScheduledAsync(world.B, world.B.Owner, "on-b");

        Assert.Equal(ScheduledPublishOutcome.Stale, await DueAsync(world.A, onB.Id, world.B.Owner));

        var after = await RowAsync(world.B, onB.Id);
        Assert.Equal(onB.Version, after.Version);
        Assert.Equal(PostStatus.Scheduled, after.Status);
    }

    // The scheduler's standing on B changing - the shared account lowered to Editor there - changes nothing on A.
    [Fact]
    public async Task A_change_of_role_on_the_other_site_changes_nothing_here()
    {
        var world = await SeedAsync("prd-demoted");
        var post = await ScheduledAsync(world.A, world.Shared, "shared-on-a");
        await SetRoleAsync(world.B, world.Shared, SiteRole.Editor);
        await SetPolicyAsync(world.B, true);

        Assert.Equal(ScheduledPublishOutcome.Published, await DueAsync(world.A, post.Id, world.Shared));
    }

    private async Task<TwoSiteWorld> SeedAsync(string name)
    {
        var world = await _harness.SeedAsync(name);
        foreach (var account in new[] { world.A.Author, world.B.Owner, world.Shared })
        {
            _confirmed.Add(account);
        }

        return world;
    }

    private async Task<Post> ScheduledAsync(SeededSite site, AccountId author, string slug)
    {
        var post = PostRows.NewPost(slug: slug);
        post.Status = PostStatus.Scheduled;
        post.ScheduledAt = December1;
        post.FirstPublishedAt = null;
        post.AuthorAccountId = author;
        await _harness.ChangeAsync(site.Id, db => db.Add(post));
        return await RowAsync(site, post.Id);
    }

    private async Task<ScheduledPublishOutcome> DueAsync(SeededSite site, PostId post, AccountId scheduler)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IPostScheduledPublishing>()
            .PublishDueAsync(new PostScheduleDueMessage(post.Value, December1, scheduler.Value), default);
    }

    private async Task SetPolicyAsync(SeededSite site, bool required)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [Sites] SET [ReviewRequired] = @required WHERE [Id] = @id",
            new SqlParameter("@required", required),
            new SqlParameter("@id", site.Id.Value));
    }

    private async Task SetRoleAsync(SeededSite site, AccountId member, SiteRole role)
    {
        await using var scope = _harness.Scope();
        await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Database.ExecuteSqlRawAsync(
            "UPDATE [SiteMembers] SET [Role] = @role WHERE [SiteId] = @site AND [AccountId] = @account",
            new SqlParameter("@role", (int)role),
            new SqlParameter("@site", site.Id.Value),
            new SqlParameter("@account", member.Value));
    }

    private async Task<Post> RowAsync(SeededSite site, PostId post)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<Post>()
            .AsNoTracking().SingleAsync(p => p.Id == post);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
