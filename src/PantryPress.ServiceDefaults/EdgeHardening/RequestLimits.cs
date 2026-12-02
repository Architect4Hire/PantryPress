using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace PantryPress.ServiceDefaults.EdgeHardening;

/// <summary>
/// How much body a service will read before refusing (PP1.8). Kestrel's own default is 30 MB, which is a great deal
/// of parsing to hand an anonymous caller on routes that only ever carry small JSON.
/// </summary>
public sealed class RequestLimitOptions
{
    /// <summary>Bytes. Applies to every route in the host but the few named below; see <see cref="RequestLimits"/>.</summary>
    public long MaxBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>
    /// The routes a proxy forwards that may carry more (PP6.2), each by method and path, because a proxy's one catch-all
    /// route has no endpoint of its own to say so. A host that serves its routes itself says it on the endpoint instead.
    /// </summary>
    public IList<RequestBodyAllowance> Allowances { get; } = [];
}

/// <summary>
/// One route that may carry a larger body than its host's ceiling (PP6.2): a method, a path template in routing's own
/// syntax (<c>{name}</c> is one path segment), and how many bytes.
/// </summary>
public sealed record RequestBodyAllowance(string Method, string PathTemplate, long MaxBodyBytes);

/// <summary>
/// One ceiling per host, and a larger one for the few routes that carry files (PP6.2).
/// </summary>
/// <remarks>
/// A route's own ceiling is either its endpoint's <c>[RequestSizeLimit]</c> (<see cref="IRequestSizeLimitMetadata"/>), for a
/// host that serves the route itself, or an <see cref="RequestBodyAllowance"/>, for a proxy whose one catch-all route
/// forwards it. Nothing is ever unlimited: an endpoint that disables the limit gets the host's. PP18 (the publishing API's
/// uploads and its larger publish payloads) hangs its own on the same two.
/// </remarks>
public static class RequestLimits
{
    /// <summary>One mebibyte: a long post's block document with room to spare.</summary>
    public const long AdminDefault = 1024 * 1024;

    /// <summary>
    /// The 413's problem vocabulary, set here rather than left to a host's customizer, so the refusal is a document with
    /// a stable code and words a person can read whatever the caller accepts (api-contract.md). <c>ApiProblems</c>,
    /// <c>SiteProblems</c>, and <c>GatewayApi</c> all map 413 to these constants (PP2.14), and a customizer that finds a
    /// code already set leaves it and the title alone.
    /// </summary>
    public const string TooLargeCode = "request-too-large";

    public const string TooLargeTitle = "That request is too large.";

    /// <summary>
    /// Sixty-four kibibytes. Everything a reader sends is small by rule - a rating, a comment, a signup, a contact
    /// message (public-endpoints.md) - and nothing anonymous should be able to make the public tier read more.
    /// </summary>
    public const long PublicDefault = 64 * 1024;

    /// <summary>
    /// A photo upload's body (MED-001; PP6.2): the Media module's twenty-mebibyte limit and a mebibyte more. The module reads
    /// no further than one byte past its limit and answers that in plain words; the server reads a little ahead of what it
    /// hands on, so the margin keeps its own ceiling from being what answers. A test holds this to
    /// <c>MediaLimits.MaxUploadBytes</c>, since this project names no module.
    /// </summary>
    public const long PhotoUploadBodyBytes = (20 * 1024 * 1024) + AdminDefault;

    public static IServiceCollection AddRequestLimits(
        this IServiceCollection services,
        long maxBodyBytes,
        params RequestBodyAllowance[] allowances)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);
        ArgumentNullException.ThrowIfNull(allowances);
        foreach (var allowance in allowances)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(allowance.MaxBodyBytes);
        }

        services.Configure<RequestLimitOptions>(options =>
        {
            options.MaxBodyBytes = maxBodyBytes;
            foreach (var allowance in allowances)
            {
                options.Allowances.Add(allowance);
            }
        });

        // The backstop, for a chunked body that never declares a length.
        services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = maxBodyBytes);
        return services;
    }

    /// <summary>
    /// Refuses an over-sized request on its declared length, before anything reads a byte of it, and lowers the
    /// server's own ceiling for the rest. Early on purpose: the gateway would otherwise start streaming a body to
    /// ApiService and turn the refusal into a 502, and an antiforgery or authorization check that parses a body is
    /// work an anonymous caller should not be able to ask for.
    /// </summary>
    /// <remarks>
    /// The declared length is what is checked here. A chunked body that declares none is left to the server's
    /// ceiling, which applies when something reads it - inside YARP, for a forwarded request, so an over-sized
    /// chunked write surfaces as a 502 rather than a 413. Real clients send a length. A photo upload is the exception
    /// (PP6.2): its ceiling is a mebibyte over the Media module's limit, and the module reads no further than one byte past
    /// its limit, so a body larger than it said is answered by the module's own 413 before this ceiling is reached.
    /// </remarks>
    public static IApplicationBuilder UseRequestLimits(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.ApplicationServices.GetRequiredService<IOptions<RequestLimitOptions>>().Value;
        var allowances = options.Allowances
            .Select(a => (a.Method, Matcher: new TemplateMatcher(TemplateParser.Parse(a.PathTemplate), new RouteValueDictionary()), a.MaxBodyBytes))
            .ToList();

        return app.Use(async (context, next) =>
        {
            var limit = LimitFor(context, options.MaxBodyBytes, allowances);
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            {
                size.MaxRequestBodySize = limit;
            }

            if (context.Request.ContentLength > limit)
            {
                await WriteTooLargeAsync(context);
                return;
            }

            await next(context);
        });
    }

    /// <summary>
    /// This request's ceiling: its endpoint's own, when it has one (routing has already matched it, as every host here maps
    /// its endpoints), else a configured allowance its method and path match, else the host's.
    /// </summary>
    private static long LimitFor(
        HttpContext context,
        long host,
        List<(string Method, TemplateMatcher Matcher, long MaxBodyBytes)> allowances)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is { MaxRequestBodySize: { } own })
        {
            return own;
        }

        foreach (var allowance in allowances)
        {
            if (HttpMethods.Equals(context.Request.Method, allowance.Method)
                && allowance.Matcher.TryMatch(context.Request.Path, new RouteValueDictionary()))
            {
                return allowance.MaxBodyBytes;
            }
        }

        return host;
    }

    /// <summary>
    /// The refusal, as the one error shape every PantryPress surface answers with (api-contract.md). Written through
    /// <see cref="Results.Problem(string?, string?, int?, string?, string?, IDictionary{string, object?})"/> rather
    /// than straight to <see cref="IProblemDetailsService"/>, because that service declines to write at all when the
    /// caller's <c>Accept</c> names neither JSON nor <c>*/*</c> - a browser form post, which is exactly the shape of
    /// an over-sized upload - and the caller would get a bodiless 413. This way the host's customizer still runs
    /// when it can, and the document is serialized here when it cannot.
    /// </summary>
    private static Task WriteTooLargeAsync(HttpContext context)
    {
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";
        return Results.Problem(
            statusCode: StatusCodes.Status413PayloadTooLarge,
            title: TooLargeTitle,
            extensions: new Dictionary<string, object?> { ["code"] = TooLargeCode })
            .ExecuteAsync(context);
    }
}
