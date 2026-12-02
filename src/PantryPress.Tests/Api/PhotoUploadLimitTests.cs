using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.ServiceDefaults.EdgeHardening;

namespace PantryPress.Tests.Api;

// PP6.2: one route on ApiService carries more than a mebibyte, the photo upload, by its own [RequestSizeLimit]; everything
// else keeps the host's ceiling. The shared middleware takes a route's own ceiling from its endpoint, else from an allowance
// its method and path match, else the host's - and never none.
public sealed class PhotoUploadLimitTests
{
    private const string Upload = "/api/v1/sites/lemon-tart/media?fileName=IMG_0042.jpg";

    // Past the edge on its declared size: a caller who is not signed in is told so, not that the body is too large.
    [Fact]
    public async Task ApiService_lets_an_upload_past_a_mebibyte_reach_the_route()
    {
        using var api = ApiServiceFactory.WithoutDatabase();

        using var response = await api.CreateClient().PostAsync(Upload, Body(2 * 1024 * 1024));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ApiService_refuses_an_upload_declared_past_its_ceiling_before_reading_it()
    {
        using var api = ApiServiceFactory.WithoutDatabase();

        using var response = await api.CreateClient().PostAsync(Upload, Body(RequestLimits.PhotoUploadBodyBytes + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(RequestLimits.TooLargeCode, await response.CodeAsync());
    }

    [Theory]
    [InlineData("/api/v1/sites/lemon-tart/recipes")]
    [InlineData("/api/v1/sites/lemon-tart/posts")]
    [InlineData("/api/v1/account/register")]
    public async Task ApiService_keeps_a_mebibyte_everywhere_else(string path)
    {
        using var api = ApiServiceFactory.WithoutDatabase();

        using var response = await api.CreateClient().PostAsync(path, Body(RequestLimits.AdminDefault + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("/own", 100, HttpStatusCode.OK)]
    [InlineData("/own", 101, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("/allowed/anything", 50, HttpStatusCode.OK)]
    [InlineData("/allowed/anything", 51, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("/allowed/anything/more", 11, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("/unlimited", 11, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("/plain", 10, HttpStatusCode.OK)]
    [InlineData("/plain", 11, HttpStatusCode.RequestEntityTooLarge)]
    public async Task A_routes_ceiling_is_its_endpoints_else_an_allowances_else_the_hosts(string path, int bytes, HttpStatusCode expected)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRequestLimits(10, new RequestBodyAllowance(HttpMethods.Post, "/allowed/{name}", 50));
        await using var app = builder.Build();
        app.UseRequestLimits();
        app.MapPost("/own", () => Results.Ok()).WithMetadata(new RequestSizeLimitAttribute(100));
        app.MapPost("/allowed/{name}", () => Results.Ok());
        app.MapPost("/allowed/{name}/more", () => Results.Ok());
        app.MapPost("/unlimited", () => Results.Ok()).WithMetadata(new DisableRequestSizeLimitAttribute());
        app.MapPost("/plain", () => Results.Ok());
        await app.StartAsync();

        using var response = await app.GetTestClient().PostAsync(path, Body(bytes));

        Assert.Equal(expected, response.StatusCode);
    }

    // On the real server, not the test host: Kestrel's own ceiling is the host's mebibyte, so a route's larger one must reach
    // it per request, and a chunked body - which declares nothing - is held to each route's own.
    [Fact]
    public async Task On_kestrel_a_routes_raised_ceiling_holds_for_a_chunked_body()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRequestLimits(RequestLimits.AdminDefault);
        await using var app = builder.Build();
        app.UseRequestLimits();
        app.MapPost("/own", ReadAllAsync).WithMetadata(new RequestSizeLimitAttribute(RequestLimits.PhotoUploadBodyBytes));
        app.MapPost("/plain", ReadAllAsync);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var own = await client.PostAsync("/own", Chunked(2 * 1024 * 1024));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal((2 * 1024 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture), await own.Content.ReadAsStringAsync());

        using var plain = await client.PostAsync("/plain", Chunked(2 * 1024 * 1024));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, plain.StatusCode);
    }

    // Storage being away fails an upload, never every route's readiness: ApiService registers no health check for it.
    [Fact]
    public void ApiService_readiness_never_waits_on_the_photo_store()
    {
        using var api = ApiServiceFactory.WithoutDatabase();

        var checks = api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckServiceOptions>>()
            .Value.Registrations.Select(r => r.Name).ToList();

        Assert.NotEmpty(checks);
        Assert.DoesNotContain(checks, name => name.Contains("blob", StringComparison.OrdinalIgnoreCase)
            || name.Contains("storage", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IResult> ReadAllAsync(HttpRequest request)
    {
        long total = 0;
        var buffer = new byte[81_920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer)) > 0)
        {
            total += read;
        }

        return Results.Text(total.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static StreamContent Chunked(int bytes) => new(new NoLength(new byte[bytes]));

    private sealed class NoLength(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }

    private static ByteArrayContent Body(long bytes)
    {
        var content = new ByteArrayContent(new byte[bytes]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }
}
