using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace PantryPress.Tests.Hosting;

// The AppHost for integration tests with the data containers made ephemeral: never attach to the developer's
// persistent containers or volumes, and leave nothing behind. The caller owns the builder, which must outlive the app.
// Its SQL Server is held to a modest buffer pool, and the classes that start one of these are serialized against each other
// (OneAppHostAtATime), because several at once is more memory than Docker is given.
internal static class EphemeralAppHost
{
    public static readonly string[] DataContainers = ["sql", "redis", "storage"];

    // Each developer explorer and the data resource it browses. No test reads through them, so the ephemeral AppHost
    // drops them rather than pull and start two more containers for every integration test.
    public static readonly (string Name, string Parent)[] DataExplorers = [("dbgate", "sql"), ("redisinsight", "redis")];

    /// <summary>The public site's Node SSR server (PP7.2a), which builds the site before it starts.</summary>
    public const string PublicSiteServer = "site-ssr";

    /// <summary>The development seed's password as the migration job reads it (PP3.9a).</summary>
    public const string DevelopmentSeedVariable = "DevSeed__Password";

    /// <summary>
    /// How much memory the test SQL Server may give its buffer pool, in mebibytes. SQL Server on Linux otherwise sizes itself
    /// from the machine it finds and settles at about a gibibyte for a database holding a few thousand test rows. Several test
    /// AppHosts can be up at once (<see cref="OneAppHostAtATime"/> keeps it to a few rather than one per class), and Docker's
    /// whole budget is a handful of gibibytes with the developer's own <c>aspire run</c> stack already in it - so a test's
    /// database is held to what a test's database needs.
    /// </summary>
    public const string SqlMemoryLimitMegabytes = "512";

    private const string SqlMemoryLimitVariable = "MSSQL_MEMORY_LIMIT_MB";

    /// <param name="runWorker">
    /// False for a fixture whose tests move a fake clock over the shared database. The Worker sweeps expired rows on the
    /// real clock (PP1.10), so it would purge idempotency keys a test is still using, its fake hours already behind.
    /// </param>
    /// <param name="developmentSeedPassword">
    /// What the migration job seeds its development accounts with (PP3.9a), or null - the default - for no seed at all.
    /// The password is always decided here, never left to the developer's own user-secrets, which the AppHost's
    /// configuration would otherwise supply: an integration test's database must be the same on every machine.
    /// </param>
    /// <param name="runPublicSiteServer">
    /// True to keep the public site's SSR server (PP7.2a). Off by default: it builds the whole site before it answers, and
    /// only the tests that read through it should pay for that beside every other test's AppHost.
    /// </param>
    public static async Task<IDistributedApplicationTestingBuilder> CreateAsync(
        CancellationToken cancellationToken,
        bool runWorker = true,
        string? developmentSeedPassword = null,
        bool runPublicSiteServer = false)
    {
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>(
            cancellationToken);

        // Last callback wins, so this decides the value whatever the AppHost's parameter resolved to.
        appHost.Resources.Single(r => r.Name == "migrationservice").Annotations.Add(
            new EnvironmentCallbackAnnotation(context =>
                context.EnvironmentVariables[DevelopmentSeedVariable] = developmentSeedPassword ?? string.Empty));

        foreach (var explorer in appHost.Resources.Where(r => DataExplorers.Any(e => e.Name == r.Name)).ToList())
        {
            appHost.Resources.Remove(explorer);
        }

        if (!runPublicSiteServer)
        {
            // With the installer Aspire hangs beneath it, which only starts when asked.
            var server = appHost.Resources.Single(r => r.Name == PublicSiteServer);
            foreach (var child in appHost.Resources.Where(r => r.Annotations.OfType<ResourceRelationshipAnnotation>()
                .Any(a => a.Type == "Parent" && a.Resource == server)).ToList())
            {
                appHost.Resources.Remove(child);
            }

            appHost.Resources.Remove(server);
        }

        if (!runWorker)
        {
            appHost.Resources.Remove(appHost.Resources.Single(r => r.Name == "worker"));
        }

        // Held to what a test's database needs, rather than what the machine would let it take.
        appHost.Resources.Single(r => r.Name == "sql").Annotations.Add(
            new EnvironmentCallbackAnnotation(context =>
                context.EnvironmentVariables[SqlMemoryLimitVariable] = SqlMemoryLimitMegabytes));

        foreach (var resource in appHost.Resources.Where(r => DataContainers.Contains(r.Name)))
        {
            // WithLifetime(Persistent) also adds PersistenceAnnotation, which DCP reads; removing only the
            // lifetime annotation still leaks a persistent container.
#pragma warning disable ASPIREPERSISTENCE001 // Evaluation API; a rename should break this build, not leak containers.
            RemoveAll(resource.Annotations, a => a is ContainerLifetimeAnnotation or PersistenceAnnotation);
#pragma warning restore ASPIREPERSISTENCE001
            RemoveAll(resource.Annotations, a => a is ContainerMountAnnotation { Type: ContainerMountType.Volume });
        }

        return appHost;
    }

    private static void RemoveAll(ResourceAnnotationCollection annotations, Func<IResourceAnnotation, bool> match)
    {
        foreach (var annotation in annotations.Where(match).ToList())
        {
            annotations.Remove(annotation);
        }
    }
}
