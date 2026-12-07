using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.MigrationService;

namespace PantryPress.Tests.Persistence;

// PP0.6, PP1.1: PantryPressDbContext as the migration service registers it (backend.md). No database is needed.
public sealed class MigrationServiceRegistrationTests
{
    // Never connected to; only parsed.
    private const string UnusedConnectionString = "Server=127.0.0.1,1;Database=pantrypress;Integrated Security=false";

    [Fact]
    public void Design_time_model_matches_the_migrations()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        // PP1.4 adds the second one, which seeds the PlatformAdmin role row (ACCT-005); PP1.9 the idempotency keys; PP1.10
        // the transactional outbox; PP1.11 the append-only audit log; PP1.12 the signed-out sessions; PP2.2 the sites;
        // PP2.3 their members; PP2.8 the reserved slugs; PP2.9 the site hosts; PP2.11 the invitations; PP4.1 the recipe
        // vocabulary; PP4.3 the recipes; PP4.4 their revisions; PP4.11a the library's columns; PP5.3 the posts; PP5.4 their
        // revisions; PP5.5 the categories, tags, and how posts are filed under them; PP5.6 the day a post was deleted,
        // which releases its web address, and the list's own index; PP5.14 publishing; PP5.15 redirects; PP5.17 the review
        // workflow's columns on posts and the review policy on sites; PP5.19a an account's display name; PP6.1
        // the media assets; PP6.1b a post's featured and pinnable images; PP6.2 who uploaded a photo; PP6.8 the storage's index.
        Assert.Collection(
            db.Database.GetMigrations(),
            first => Assert.EndsWith("_InitialIdentity", first, StringComparison.Ordinal),
            second => Assert.EndsWith("_PlatformAdminRole", second, StringComparison.Ordinal),
            third => Assert.EndsWith("_IdempotencyRecords", third, StringComparison.Ordinal),
            fourth => Assert.EndsWith("_Outbox", fourth, StringComparison.Ordinal),
            fifth => Assert.EndsWith("_AuditLog", fifth, StringComparison.Ordinal),
            sixth => Assert.EndsWith("_SessionRevocations", sixth, StringComparison.Ordinal),
            seventh => Assert.EndsWith("_Sites", seventh, StringComparison.Ordinal),
            eighth => Assert.EndsWith("_SiteMembers", eighth, StringComparison.Ordinal),
            ninth => Assert.EndsWith("_ReservedSlugs", ninth, StringComparison.Ordinal),
            tenth => Assert.EndsWith("_SiteHosts", tenth, StringComparison.Ordinal),
            eleventh => Assert.EndsWith("_SiteInvitations", eleventh, StringComparison.Ordinal),
            twelfth => Assert.EndsWith("_RecipeVocabulary", twelfth, StringComparison.Ordinal),
            thirteenth => Assert.EndsWith("_Recipes", thirteenth, StringComparison.Ordinal),
            fourteenth => Assert.EndsWith("_RecipeRevisions", fourteenth, StringComparison.Ordinal),
            fifteenth => Assert.EndsWith("_RecipeLibrary", fifteenth, StringComparison.Ordinal),
            sixteenth => Assert.EndsWith("_Posts", sixteenth, StringComparison.Ordinal),
            seventeenth => Assert.EndsWith("_PostRevisions", seventeenth, StringComparison.Ordinal),
            eighteenth => Assert.EndsWith("_PostTaxonomy", eighteenth, StringComparison.Ordinal),
            nineteenth => Assert.EndsWith("_PostDeletion", nineteenth, StringComparison.Ordinal),
            twentieth => Assert.EndsWith("_PostPublishing", twentieth, StringComparison.Ordinal),
            twentyFirst => Assert.EndsWith("_PostRedirects", twentyFirst, StringComparison.Ordinal),
            twentySecond => Assert.EndsWith("_PostReview", twentySecond, StringComparison.Ordinal),
            twentyThird => Assert.EndsWith("_AccountDisplayName", twentyThird, StringComparison.Ordinal),
            twentyFourth => Assert.EndsWith("_MediaAssets", twentyFourth, StringComparison.Ordinal),
            twentyFifth => Assert.EndsWith("_PostImages", twentyFifth, StringComparison.Ordinal),
            twentySixth => Assert.EndsWith("_MediaUploader", twentySixth, StringComparison.Ordinal),
            twentySeventh => Assert.EndsWith("_MediaLibrary", twentySeventh, StringComparison.Ordinal),
            twentyEighth => Assert.EndsWith("_MediaEditVersion", twentyEighth, StringComparison.Ordinal),
            twentyNinth => Assert.EndsWith("_MediaUsageTracking", twentyNinth, StringComparison.Ordinal),
            thirtieth => Assert.EndsWith("_MediaStorageQuota", thirtieth, StringComparison.Ordinal));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    // PP1.1: Identity builds its tables from the host's IdentityOptions, so the host's model can drift from the
    // design-time one if the schema pin is missing.
    [Fact]
    public async Task Registered_context_model_matches_the_migrations()
    {
        using var host = BuildHost();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Context_uses_the_migration_service_assembly_and_a_retrying_execution_strategy()
    {
        using var host = BuildHost();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();

        Assert.Equal(typeof(MigrationWorker).Assembly, db.GetService<IMigrationsAssembly>().Assembly);
        Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    // PP2.5: one context per scope, bound to that scope's site context - here always none.
    [Fact]
    public async Task Context_is_made_per_scope_with_that_scopes_site_context()
    {
        using var host = BuildHost();
        await using var first = host.Services.CreateAsyncScope();
        await using var second = host.Services.CreateAsyncScope();
        var db = first.ServiceProvider.GetRequiredService<PantryPressDbContext>();

        Assert.Same(first.ServiceProvider.GetRequiredService<ISiteContext>(), ((ISiteScopedDbContext)db).Site);
        Assert.NotSame(db, second.ServiceProvider.GetRequiredService<PantryPressDbContext>());
        Assert.Null(((ISiteScopedDbContext)db).Site.Current);
    }

    [Fact]
    public void Design_time_factory_uses_the_migration_service_assembly()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);

        Assert.Equal(typeof(MigrationWorker).Assembly, db.GetService<IMigrationsAssembly>().Assembly);
    }

    [Fact]
    public void Context_registers_no_health_check()
    {
        using var host = BuildHost();

        var registrations = host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Empty(registrations);
    }

    private static IHost BuildHost()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration[$"ConnectionStrings:{MigrationServiceExtensions.ConnectionName}"] = UnusedConnectionString;
        builder.AddMigrationDbContext();
        return builder.Build();
    }
}
