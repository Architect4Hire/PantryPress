using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Testing;

namespace PantryPress.Tests.Hosting;

// PP7.2a: the public site's Node SSR server runs under Aspire in local Development as site-ssr, the name the Terraform
// gives it. Node is a presentation tier only (PP-D08): it references the public API and nothing else, and holds no
// connection string or secret - the internal service token arrives with PP7.13, the edge secret with PP9.3.
public sealed class PublicSiteServerTests
{
    private const string Name = "site-ssr";

    [Fact]
    public async Task It_has_an_assigned_port_and_one_health_check()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = appHost.Resources.Single(r => r.Name == Name);

        Assert.Single(resource.Annotations.OfType<HealthCheckAnnotation>());
        var endpoint = Assert.Single(resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal("http", endpoint.Name);
        Assert.Null(endpoint.Port);
    }

    [Fact]
    public async Task It_references_the_public_api_alone_and_waits_for_the_migrations_but_not_the_site()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = appHost.Resources.Single(r => r.Name == Name);

        var references = resource.Annotations.OfType<ResourceRelationshipAnnotation>()
            .Where(r => r.Type == "Reference")
            .Select(r => r.Resource.Name)
            .ToList();
        Assert.Equal(["site"], references);

        Assert.Contains(
            resource.Annotations.OfType<WaitAnnotation>(),
            w => w.WaitType == WaitType.WaitForCompletion && w.Resource.Name == "migrationservice" && w.ExitCode == 0);

        // A Site restart must not keep readers' pages from starting; PP7.13a answers the Site being away.
        Assert.DoesNotContain(resource.Annotations.OfType<WaitAnnotation>(), w => w.Resource.Name == "site");
    }

    [Fact]
    public async Task One_install_runs_on_its_own_and_the_server_starts_after_it()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = appHost.Resources.Single(r => r.Name == Name);

        // Both apps live in ../web, so one install serves both: two at once would race over one node_modules. Aspire still
        // declares site-ssr an installer of its own, but one that starts only when someone starts it from the dashboard.
        var automatic = appHost.Resources.OfType<JavaScriptInstallerResource>()
            .Where(r => !r.Annotations.OfType<ExplicitStartupAnnotation>().Any())
            .ToList();
        var installer = Assert.Single(automatic);
        Assert.Equal("admin-installer", installer.Name);

        var waits = resource.Annotations.OfType<WaitAnnotation>().ToList();
        Assert.Contains(waits, w => w.WaitType == WaitType.WaitForCompletion && w.Resource == installer);
        Assert.DoesNotContain(waits, w => w.Resource is JavaScriptInstallerResource && w.Resource != installer);
    }

    // Every variable it gets is one of these, so anything new fails here until someone has decided Node may hold it.
    private static readonly string[] AllowedVariables = ["PORT", "HOST", "NODE_ENV", "NG_CLI_ANALYTICS"];

    // The public API's address by service discovery (both spellings Aspire writes), and Aspire's telemetry settings -
    // among them the local dashboard's own key, which every resource gets and which is no PantryPress secret.
    private static readonly string[] AllowedPrefixes = ["services__site__", "SITE_", "OTEL_"];

    [Fact]
    public async Task Its_environment_is_only_what_it_needs_and_holds_no_connection_string_or_secret()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = (IResourceWithEnvironment)appHost.Resources.Single(r => r.Name == Name);
        var variables = await GetEnvironmentAsync(resource, appHost.ExecutionContext);

        foreach (var (key, value) in variables)
        {
            Assert.True(
                AllowedVariables.Contains(key, StringComparer.Ordinal)
                || AllowedPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)),
                $"{key} is not a variable the SSR server has been allowed.");
            AssertHoldsNoSecret(key, value);
        }

        // Its port and its address, which server.ts reads - loopback, so a developer's blogs stay on their machine - the
        // environment that maps the health probe, and the public API's address, the variable the Terraform sets too.
        Assert.Contains("PORT", variables.Keys);
        Assert.Equal("127.0.0.1", variables["HOST"]);
        Assert.Equal("development", variables["NODE_ENV"]);
        Assert.Contains("services__site__http__0", variables.Keys);
    }

    // A secret or a connection, whether given directly or inside an expression built from one.
    private static void AssertHoldsNoSecret(string key, object value)
    {
        Assert.False(value is ParameterResource { Secret: true }, $"{key} carries a secret parameter.");
        Assert.False(value is ConnectionStringReference or IResourceWithConnectionString, $"{key} carries a connection.");
        if (value is ReferenceExpression expression)
        {
            foreach (var provider in expression.ValueProviders)
            {
                AssertHoldsNoSecret(key, provider);
            }
        }
    }

    [Fact]
    public async Task Publishing_has_no_site_ssr()
    {
        var outputPath = Directory.CreateTempSubdirectory("pantrypress-publish-").FullName;
        try
        {
            await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>(
                ["--operation", "publish", "--output-path", outputPath]);

            Assert.True(appHost.ExecutionContext.IsPublishMode);
            Assert.DoesNotContain(appHost.Resources, r => r.Name.StartsWith(Name, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(outputPath, recursive: true);
        }
    }

    private static async Task<Dictionary<string, object>> GetEnvironmentAsync(
        IResourceWithEnvironment resource,
        DistributedApplicationExecutionContext executionContext)
    {
        var context = new EnvironmentCallbackContext(executionContext, resource);
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        return context.EnvironmentVariables;
    }
}
