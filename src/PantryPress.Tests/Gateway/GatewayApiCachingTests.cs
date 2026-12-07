using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Time.Testing;
using PantryPress.Gateway.Hosting;

namespace PantryPress.Tests.Gateway;

// PP6.9a (gateway.md, "Caching"): the API's one answer a browser may keep - a photo's preview, private and asked about again
// each time - passes through as the API wrote it, but an answer that renews or clears the session cookie is nobody else's
// and is kept by nothing.
public sealed class GatewayApiCachingTests
{
    private const string Preview = "/api/v1/sites/apple-pie/media/0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e/preview";

    [Fact]
    public async Task A_forwarded_answer_keeps_the_apis_caching_unless_it_sets_a_cookie()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        await using var gateway = new GatewayFactory(
            "Production",
            forward: Picture,
            sessions: _ => SessionFixtures.Accepted(),
            time: time);
        using var browser = await gateway.SignedInAsync();

        using (var kept = await browser.GetAsync(Preview))
        {
            Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
            Assert.Null(kept.SetCookie(SessionCookie.CompleteName));
            Assert.Equal((true, true, false), (kept.Headers.CacheControl!.Private, kept.Headers.CacheControl.NoCache, kept.Headers.CacheControl.NoStore));
        }

        // Past half the sliding window the session is renewed on this answer, which no cache may then keep.
        time.Advance(TimeSpan.FromHours(5));
        using var renewed = await browser.GetAsync(Preview);

        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        Assert.NotNull(renewed.SetCookie(SessionCookie.CompleteName));
        Assert.True(renewed.Headers.CacheControl?.NoStore, renewed.Headers.CacheControl?.ToString());
        Assert.False(renewed.Headers.CacheControl?.Private ?? false, renewed.Headers.CacheControl?.ToString());
    }

    private static HttpResponseMessage Picture()
    {
        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF]) };
        answer.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        answer.Headers.CacheControl = new CacheControlHeaderValue { Private = true, NoCache = true };
        answer.Headers.ETag = new EntityTagHeaderValue("\"preview\"");
        return answer;
    }
}
