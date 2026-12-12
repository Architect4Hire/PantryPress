using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Platform.Business;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Hosting;

// Inside the namespace, so the Sites module's types win over the PantryPress.Tests.Site namespace.
using PantryPress.Domain.Modules.Sites;

// PP0.6: the migration service runs once against the pantrypress database and everything else waits for it to
// finish cleanly (aspire.md, OPS-003).
[Collection(OneAppHostAtATime.Name)]
public sealed class MigrationServiceTests
{
    private const string DevelopmentSeedPassword = "Not-a-real-password-PP39a-job";

    [Fact]
    public async Task Migration_service_references_and_waits_for_the_database()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = appHost.Resources.Single(r => r.Name == "migrationservice");

        Assert.Contains(
            resource.Annotations.OfType<ResourceRelationshipAnnotation>(),
            r => r.Type == "Reference" && r.Resource.Name == "pantrypress");
        Assert.Contains(
            resource.Annotations.OfType<WaitAnnotation>(),
            w => w.WaitType == WaitType.WaitUntilHealthy && w.Resource.Name == "pantrypress");
    }

    // A rule rather than a list (PP0.8's note, settled at PP7.2a): every project and every app the AppHost runs waits for
    // the job, so a resource added later cannot skip the wait unnoticed. The job itself is not a dependent, and neither is
    // the tooling Aspire hangs beneath an application - the installer that runs npm, the rebuilder beside each project.
    [Fact]
    public async Task Every_project_and_app_waits_for_migrations_to_complete_successfully()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var dependents = appHost.Resources
            .Where(r => r is ProjectResource or ExecutableResource)
            .Where(r => r.Name != "migrationservice")
            .Where(r => !IsTooling(r))
            .ToList();

        // Not vacuous: the rule reaches the projects and both Node apps.
        Assert.Superset(
            new HashSet<string>(["apiservice", "site", "worker", "gateway", "admin", "site-ssr"], StringComparer.Ordinal),
            dependents.Select(r => r.Name).ToHashSet(StringComparer.Ordinal));

        foreach (var resource in dependents)
        {
            Assert.True(
                resource.Annotations.OfType<WaitAnnotation>().Any(
                    w => w.WaitType == WaitType.WaitForCompletion && w.Resource.Name == "migrationservice" && w.ExitCode == 0),
                $"{resource.Name} does not wait for the migrations to finish cleanly.");
        }
    }

    private static bool IsTooling(IResource resource) =>
        resource is JavaScriptInstallerResource or IResourceWithParent
        || resource.Annotations.OfType<ResourceRelationshipAnnotation>().Any(r => r.Type == "Parent");

    // The development seed runs here too (PP3.9a), rather than in a class of its own: it needs the job to have run in a
    // real AppHost, and starting a second one beside this and the shared fixture's outruns a developer machine. What the
    // seed writes is DevelopmentSeedTests'; this proves the job runs it and still exits cleanly.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Run_applies_every_migration_seeds_development_exits_cleanly_and_dependents_start_after_it()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using var appHost = await EphemeralAppHost.CreateAsync(
            timeout.Token,
            developmentSeedPassword: DevelopmentSeedPassword);
        await using var app = await appHost.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);

        var finished = await app.ResourceNotifications.WaitForResourceAsync(
            "migrationservice",
            e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text),
            timeout.Token);

        Assert.Equal(KnownResourceStates.Finished, finished.Snapshot.State?.Text);
        Assert.Equal(0, finished.Snapshot.ExitCode);

        await using (var services = await TestDatabase.CreateServicesAsync(app, timeout.Token))
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
            Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(timeout.Token));

            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var email in DevelopmentSeedData.Emails)
            {
                var account = await users.FindByEmailAsync(email);
                Assert.NotNull(account);
                Assert.True(account.EmailConfirmed);
                Assert.True(await users.CheckPasswordAsync(account, DevelopmentSeedPassword));
            }

            // PP5.19a: each is named when it is made, so a local byline has a name to show.
            Assert.Equal(DevelopmentSeedData.OwnerName, (await users.FindByEmailAsync(DevelopmentSeedData.OwnerEmail))!.DisplayName);
            Assert.Equal(DevelopmentSeedData.EditorName, (await users.FindByEmailAsync(DevelopmentSeedData.EditorEmail))!.DisplayName);

            var hosts = await db.Set<SiteHost>().AsNoTracking().Select(h => h.Host).ToListAsync(timeout.Token);
            foreach (var request in DevelopmentSeedData.SiteRequests)
            {
                Assert.Contains($"{request.Slug}.{TestDatabase.SubdomainZone}", hosts);
            }
        }

        await app.ResourceNotifications.WaitForResourceHealthyAsync("apiservice", timeout.Token);
    }
}
