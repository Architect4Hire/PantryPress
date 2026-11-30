using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// Setting a post to publish later, in the site's own time zone, and cancelling that (POST-005; PP5.16). Every route names
/// its site, and the Author policy decides and enters it (tenancy.md rule 4); who may reach the post is the facade's, as for
/// publishing (SITE-010). The Worker publishes the post when its time comes.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostScheduleController(IPostScheduleFacade schedule) : ApiControllerBase
{
    private const string Post = "sites/{" + SiteAuthorization.SlugRouteValue + "}/posts/{postId:guid}";

    private const string PostIdDescription = "The post's id, as id in the post or the list gives it.";

    private const string PostMissing =
        "post-not-found: no post on this site has that id - unknown, another site's, or, for an author, someone else's - "
        + "one answer.";

    private const string KeyInvalid = "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string Changed =
        "post-changed: the post was saved by someone since it was read; nothing was done - read it again and try again "
        + "with a new Idempotency-Key, since every refusal is replayed for the key it was given. post-deleted: the post is "
        + "in the trash; put it back first. idempotency-key-in-use: the first request with this key is still running.";

    private const string Live =
        "post-already-live: readers see the post, or soon will; only a post they don't see yet - a draft, or one taken "
        + "down - is set for later, and an update to a live post is published now.";

    /// <summary>Sets the post to publish at a local date and time in the site's time zone.</summary>
    [HttpPost(Post + "/schedule")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "date (yyyy-MM-dd) and time (HH:mm, 24-hour) are read in the site's own time zone, never the browser's; timeZone in "
        + "the answer names it. A time that a daylight saving change skips moves forward by the gap (02:30 becomes 03:30), "
        + "and one it repeats is its first occurrence: localDate and localTime say when it will publish, and scheduledAt is "
        + "that instant in UTC. The post becomes scheduled and stays so until its time, when it is published as a publish "
        + "now is - from the post as it then stands, so it can still be edited - and the readiness check is asked again "
        + "then. A post already set for a time is moved to this one, and a post waiting for review is taken out of it: an "
        + "editor's or owner's schedule approves it for that time. If something stops it then, or whoever set it is no "
        + "longer a member of the blog with a confirmed address, or is an author who no longer writes the post or whose "
        + "blog now asks for review, nothing is published and it stays scheduled for its passed time, to publish now or set "
        + "again. A post already set for exactly this time changes nothing and answers "
        + "200 with changed false, whatever version was sent. If this answer is lost, a retry with the same Idempotency-Key "
        + "gets it again; one without a key is checked again first, as a new schedule is - so it may hear that the time has "
        + "come, or that the post was published meanwhile - and then gets changed false. current is the post as it now "
        + "stands, with the version its next save sends. date, time, localDate, and localTime are wall-clock values in "
        + "timeZone, never instants; scheduledAt is the one instant. Schedule and cancel share the publish routes' allowance.")]
    [ProducesResponseType<PostScheduled>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a post gave; date is not yyyy-MM-dd; time is not "
            + "HH:mm; the time has already come (at time); or it is more than two years ahead (at date). errors names "
            + "each. " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status403Forbidden,
        ApiProblems.ContentType,
        Description = "email-not-verified: the caller's email address is not confirmed yet; nothing was set. Once it is, "
            + "schedule with a new Idempotency-Key, since this answer is replayed for the old one. review-required: the "
            + "blog asks for authors' posts to be reviewed before they go live, and the caller is an author; nothing was "
            + "set - submit the post for review instead. A cancel is never refused for it.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = Live + " post-not-ready: the readiness check found something that stops the post being published; "
            + "read the readiness route for what. " + Changed)]
    public Task<IActionResult> Schedule(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        SchedulePostBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => schedule.ScheduleAsync(
            account,
            siteSlug,
            new SchedulePostRequest(new PostId(postId), body.Version, body.Date, body.Time),
            cancellationToken));

    /// <summary>Cancels the post's time: it goes back to a draft, or to taken down if it was published before.</summary>
    [HttpPost(Post + "/unschedule")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostPublish)]
    [EndpointDescription(
        "The post is no longer set for later: a draft again, or taken down again if it was published before. A post set "
        + "for no time changes nothing and answers 200 with changed false, whatever version was sent, so a cancel with or "
        + "without its key is safe to send again.")]
    [ProducesResponseType<PostUnscheduled>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a post gave. errors names it. " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ApiProblems.ContentType, Description = Live + " " + Changed)]
    public Task<IActionResult> Unschedule(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        PostPublishingBody body,
        CancellationToken cancellationToken) =>
        ForAccount(account => schedule.UnscheduleAsync(
            account,
            siteSlug,
            new PostPublishingRequest(new PostId(postId), body.Version),
            cancellationToken));

    private async Task<IActionResult> ForAccount<TValue>(
        Func<AccountId, Task<Domain.Managers.Results.Result<TValue>>> call) =>
        User.TryGetAccountId(out var account) ? OkOr(await call(account)) : Challenge();
}
