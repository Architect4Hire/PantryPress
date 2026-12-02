using System.Net;
using System.Net.Http.Headers;
using PantryPress.Gateway.Hosting;
using PantryPress.ServiceDefaults.EdgeHardening;

namespace PantryPress.Tests.Gateway;

// PP6.2: the gateway forwards a photo upload's bytes to ApiService through its one API route, so the upload's larger body
// ceiling is named by method and path. Only that method on that path carries more than a mebibyte; a declared size over the
// upload's own ceiling is refused before anything is forwarded; and the rest of the browser boundary - same origin and
// antiforgery - still guards the upload like every other write.
public sealed class PhotoUploadGatewayTests
{
    private const string Upload = "/api/v1/sites/lemon-tart/media";

    [Theory]
    [InlineData(Upload)]
    [InlineData("/API/V1/Sites/Lemon-Tart/Media")]
    [InlineData(Upload + "?fileName=IMG_0042.jpg")]
    public async Task An_upload_larger_than_a_mebibyte_is_forwarded(string path)
    {
        await using var gateway = new GatewayFactory("Development");

        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Body(2 * 1024 * 1024) };
        using var response = await gateway.CreateBrowser().SendAsync(request);

        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Single(gateway.Forwarded);
    }

    [Fact]
    public async Task An_upload_at_its_ceiling_is_forwarded_and_one_byte_more_is_not()
    {
        await using var gateway = new GatewayFactory("Development");

        using (var atCeiling = new HttpRequestMessage(HttpMethod.Post, Upload) { Content = Body(RequestLimits.PhotoUploadBodyBytes) })
        {
            using var response = await gateway.CreateBrowser().SendAsync(atCeiling);
            Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        using var over = new HttpRequestMessage(HttpMethod.Post, Upload) { Content = Body(RequestLimits.PhotoUploadBodyBytes + 1) };
        using var refused = await gateway.CreateBrowser().SendAsync(over);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        Assert.Equal(GatewayApi.TooLargeCode, await refused.CodeAsync());
        Assert.Single(gateway.Forwarded);
    }

    // Another method on the path, a path beside it, and every other route keep the mebibyte.
    [Theory]
    [InlineData("PUT", Upload)]
    [InlineData("PATCH", Upload)]
    [InlineData("POST", Upload + "/0b7d1c55-35a8-4a7d-9a3b-9b2f0b1c2d3e")]
    [InlineData("POST", "/api/v1/sites/lemon-tart/media-library")]
    [InlineData("POST", "/api/v1/sites/lemon-tart/recipes")]
    [InlineData("POST", "/api/v1/sites/media")]
    [InlineData("POST", "/api/v1/account/two-factor")]
    public async Task Nothing_else_carries_more_than_a_mebibyte(string method, string path)
    {
        await using var gateway = new GatewayFactory("Development");

        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = Body(RequestLimits.AdminDefault + 1) };
        using var response = await gateway.CreateBrowser().SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(gateway.Forwarded);
    }

    // The larger ceiling is no way around the browser boundary: an upload without the antiforgery token, or from another
    // origin, is refused like any write, before anything is forwarded.
    [Fact]
    public async Task An_upload_is_still_a_write_the_browser_boundary_guards()
    {
        await using var gateway = new GatewayFactory("Development");

        using (var noToken = new HttpRequestMessage(HttpMethod.Post, Upload) { Content = Body(2 * 1024 * 1024) })
        {
            using var response = await gateway.CreateBare().SendAsync(noToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(GatewayAntiforgery.FailedCode, await response.CodeAsync());
        }

        using (var crossOrigin = new HttpRequestMessage(HttpMethod.Post, Upload) { Content = Body(2 * 1024 * 1024) })
        {
            crossOrigin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
            using var response = await gateway.CreateBare().SendAsync(crossOrigin);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Empty(gateway.Forwarded);
    }

    // The gateway and ApiService hold an upload to one number, the Media module's limit and a mebibyte more, so the module's
    // own refusal is what a body larger than it said hears.
    [Fact]
    public void The_ceiling_is_a_mebibyte_over_the_media_modules_limit()
    {
        Assert.Equal(
            PantryPress.Domain.Modules.Media.Contracts.MediaLimits.MaxUploadBytes + RequestLimits.AdminDefault,
            RequestLimits.PhotoUploadBodyBytes);
        Assert.Equal(RequestLimits.PhotoUploadBodyBytes, GatewayRoutes.PhotoUpload.MaxBodyBytes);
        Assert.Equal("POST", GatewayRoutes.PhotoUpload.Method);
        Assert.Equal("/api/v1/sites/{siteSlug}/media", GatewayRoutes.PhotoUpload.PathTemplate);
    }

    private static ByteArrayContent Body(long bytes)
    {
        var content = new ByteArrayContent(new byte[bytes]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }
}
