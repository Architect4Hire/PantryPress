using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace PantryPress.Tests.Hosting;

// PP0.5: every long-running project reports readiness on /health and liveness on /alive; the one-shot migration
// service has no endpoints (aspire.md). PP7.2a: the public site's Node SSR server reports on its own route, which no
// blogger's address can take, and answers readers at {slug}.localhost.
[Collection(OneAppHostAtATime.Name)]
public sealed class ProjectHealthTests
{
    private static readonly string[] LongRunningProjects = ["apiservice", "site", "worker", "gateway"];

    [Fact]
    public async Task Long_running_projects_have_an_http_health_check()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        foreach (var name in LongRunningProjects)
        {
            var resource = appHost.Resources.Single(r => r.Name == name);
            Assert.Single(resource.Annotations.OfType<HealthCheckAnnotation>());
        }
    }

    [Fact]
    public async Task Migration_service_has_no_endpoints_or_health_check()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.PantryPress_AppHost>();

        var resource = appHost.Resources.Single(r => r.Name == "migrationservice");

        Assert.Empty(resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Empty(resource.Annotations.OfType<HealthCheckAnnotation>());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Long_running_projects_start_healthy_and_alive()
    {
        // Ten minutes, not five: the SSR server builds the whole site before it answers.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        await using var appHost = await EphemeralAppHost.CreateAsync(timeout.Token, runPublicSiteServer: true);
        await using var app = await appHost.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);

        foreach (var name in LongRunningProjects)
        {
            await app.ResourceNotifications.WaitForResourceHealthyAsync(name, timeout.Token);

            using var client = app.CreateHttpClient(name, "http");
            using var alive = await client.GetAsync(new Uri("/alive", UriKind.Relative), timeout.Token);
            Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        }

        await app.ResourceNotifications.WaitForResourceHealthyAsync(EphemeralAppHost.PublicSiteServer, timeout.Token);
        using var ssr = app.CreateHttpClient(EphemeralAppHost.PublicSiteServer, "http");
        var port = ssr.BaseAddress!.Port;

        // The probe: answered before the host check, so it needs none, and never kept.
        using var health = await ssr.GetAsync(new Uri("/_pp/health", UriKind.Relative), timeout.Token);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(timeout.Token));
        Assert.True(health.Headers.CacheControl?.NoStore, health.Headers.CacheControl?.ToString());

        // A reader at a site's own address gets the server-rendered page (SITE-009); the page is still PP7.2's fake.
        using var reader = new HttpRequestMessage(HttpMethod.Get, new Uri("/", UriKind.Relative));
        reader.Headers.Host = $"apple-pie.localhost:{port}";
        using var page = await ssr.SendAsync(reader, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(timeout.Token);
        Assert.Contains("ng-server-context=\"ssr\"", html, StringComparison.Ordinal);

        // The gateway's cookies reach every port on localhost (aspire.md), and a forwarding header is a client's word:
        // neither changes a byte of the page (tenancy.md rule 5; PP7.13 forwards neither).
        using var claimed = new HttpRequestMessage(HttpMethod.Get, new Uri("/", UriKind.Relative));
        claimed.Headers.Host = $"apple-pie.localhost:{port}";
        claimed.Headers.Add("Cookie", "__Host-pp-session=signed-in; __Host-pp-antiforgery=token");
        claimed.Headers.Add("X-Forwarded-Host", "plum-tart.example");
        claimed.Headers.Add("Forwarded", "host=plum-tart.example");
        using var same = await ssr.SendAsync(claimed, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(html, await same.Content.ReadAsStringAsync(timeout.Token));

        // A host outside localhost's own names is refused by Angular before anything renders.
        using var foreign = new HttpRequestMessage(HttpMethod.Get, new Uri("/", UriKind.Relative));
        foreign.Headers.Host = "example.com";
        using var refused = await ssr.SendAsync(foreign, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }
}
