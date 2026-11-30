using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// Setting a post to publish later, in the site's own time zone, and cancelling that (POST-005; PP5.16). Works on the
/// request's site, which the route's site policy entered (tenancy.md rule 4), and decides who reaches the post exactly as
/// publishing does (SITE-010): an Author schedules their own posts, and anyone else's is <see cref="PostErrors.PostNotFound"/>.
/// <para>
/// The time is a local date and time read in the zone the site holds - never the browser's, never a guess. A local time a
/// daylight saving change skips moves forward by the gap (02:30 becomes 03:30), and one it repeats is its first occurrence;
/// the answer says which instant and which local time were used. Only a post no reader sees is scheduled - a draft, or one
/// taken down - and it is <see cref="PostStatus.Scheduled"/> until its time, when the Worker publishes it as a publish now
/// would, from its working copy as it then stands (<see cref="PostScheduleDueMessage"/>).
/// </para>
/// <para>
/// Both calls are safe to repeat: setting the same time again, or cancelling a post set for no time, changes nothing and
/// answers <c>changed: false</c> whatever version it sent.
/// </para>
/// </summary>
public interface IPostScheduleFacade
{
    /// <summary>
    /// Sets the post to publish at <see cref="SchedulePostRequest.Date"/> and <see cref="SchedulePostRequest.Time"/> in the
    /// site's time zone, if it is still the version the caller read; a post already set for a time is moved to this one.
    /// Asks, in order: <see cref="PostErrors.PostNotFound"/>; <see cref="PostErrors.PostDeleted"/>;
    /// <see cref="PostErrors.ReviewRequired"/> for an Author on a blog that asks for review (POST-010; PP5.17), who submits
    /// instead; <see cref="AccountErrors.EmailNotVerified"/> (ACCT-001); <see cref="PostErrors.PostAlreadyLive"/>;
    /// <see cref="PostErrors.PostNotReady"/> (POST-006, judged now, and again when it is due); a validation error for a time
    /// that has passed or is too far ahead; then <see cref="PostErrors.PostChanged"/>. Nothing is set on any of them. A post
    /// set for later is out of review (PP5.17): an Editor's or Owner's schedule of a post waiting for one approves it for
    /// that time.
    /// </summary>
    Task<Result<PostScheduled>> ScheduleAsync(
        AccountId account,
        string siteSlug,
        SchedulePostRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Cancels the post's time, if it is still the version the caller read: it goes back to a draft, or to taken down if it
    /// was published before. A post set for no time changes nothing (<c>changed: false</c>), whatever version was sent.
    /// Otherwise <see cref="PostErrors.PostNotFound"/>, <see cref="PostErrors.PostDeleted"/>,
    /// <see cref="PostErrors.PostAlreadyLive"/> for a post readers are shown, or <see cref="PostErrors.PostChanged"/>.
    /// </summary>
    Task<Result<PostUnscheduled>> UnscheduleAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Publishing a post whose time has come (PP5.16), for the Worker's handler of <see cref="PostScheduleDueMessage"/>, on the
/// site the delivery entered. Never a route's: it takes no caller, because the schedule is the blogger's instruction, given
/// when they set it.
/// </summary>
public interface IPostScheduledPublishing
{
    /// <summary>
    /// Publishes the post the message names if it is still set for exactly that time, through the same rules a publish now
    /// takes - readiness, the recipes' freeze, the published revision, its redirect and "Updated on", the build's message -
    /// with no version check: the blogger asked for the post as it will stand then. A schedule cancelled, moved, or
    /// overtaken by a publish now is stale and does nothing; one whose scheduler is no longer an active member with a
    /// confirmed address, or, being an Author, is no longer the post's author or is on a blog that now asks for review
    /// (PP5.17), or whose post something now blocks, is missed: nothing is published and the post stays set for its passed
    /// time, for the blogger to publish or set again. Neither is retried. A failure of the database throws, and the outbox
    /// retries it.
    /// </summary>
    Task<ScheduledPublishOutcome> PublishDueAsync(PostScheduleDueMessage message, CancellationToken cancellationToken);
}

/// <summary>Set one post for later.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="Version">The post's version exactly as it was read.</param>
/// <param name="Date">The local date, <c>yyyy-MM-dd</c>, in the site's time zone.</param>
/// <param name="Time">The local time of day, <c>HH:mm</c> on a 24-hour clock, in the site's time zone.</param>
public sealed record SchedulePostRequest(PostId PostId, string? Version, string? Date, string? Time);

/// <summary>What the schedule route reads from its body: the post comes from its address (PP5.16).</summary>
/// <param name="Version">Required: the post's version exactly as it was read.</param>
/// <param name="Date">Required: the local date, <c>yyyy-MM-dd</c>, in the site's time zone.</param>
/// <param name="Time">Required: the local time of day, <c>HH:mm</c> on a 24-hour clock, in the site's time zone.</param>
public sealed record SchedulePostBody(string? Version, string? Date, string? Time);

/// <summary>What setting a post for later did.</summary>
/// <param name="Current">The post as it now stands, whole, with the version its next save sends.</param>
/// <param name="Changed">False when it was already set for exactly this time, and nothing was done.</param>
/// <param name="ScheduledAt">The instant it will publish (UTC).</param>
/// <param name="TimeZone">The site's IANA time zone the date and time were read in, such as <c>America/Chicago</c>.</param>
/// <param name="LocalDate">The local date it will publish, <c>yyyy-MM-dd</c>.</param>
/// <param name="LocalTime">
/// The local time it will publish, <c>HH:mm</c>: the time asked for, or the time a daylight saving change moved it to.
/// </param>
public sealed record PostScheduled(
    PostDetail Current,
    bool Changed,
    DateTimeOffset ScheduledAt,
    string TimeZone,
    string LocalDate,
    string LocalTime);

/// <summary>What cancelling a post's time did.</summary>
/// <param name="Current">The post as it now stands, whole.</param>
/// <param name="Changed">False when it was set for no time, and nothing was done.</param>
public sealed record PostUnscheduled(PostDetail Current, bool Changed);

/// <summary>How a due schedule ended (PP5.16), for the handler's log.</summary>
public enum ScheduledPublishOutcome
{
    /// <summary>The post was published.</summary>
    Published = 0,

    /// <summary>The schedule no longer stands: cancelled, moved, published already, or the post is not this site's.</summary>
    Stale = 1,

    /// <summary>The scheduler is no longer an active member of the site, or the site is deleted; nothing was published.</summary>
    MissedSchedulerGone = 2,

    /// <summary>The scheduler's address is not confirmed (ACCT-001); nothing was published.</summary>
    MissedEmailNotVerified = 3,

    /// <summary>Something now blocks the post (POST-006); nothing was published.</summary>
    MissedNotReady = 4,

    /// <summary>
    /// The blog now asks for review and the scheduler is an Author (POST-010; PP5.17): a schedule set before the policy was
    /// turned on, or before the scheduler's role was lowered. Nothing was published; the post is for an Editor or Owner to
    /// publish, or for its author to submit.
    /// </summary>
    MissedReviewRequired = 5,

    /// <summary>
    /// The scheduler, an Author, is no longer the post's author (SITE-010; PP5.17): its byline moved since. Nothing was
    /// published.
    /// </summary>
    MissedNotTheirs = 6,
}

/// <summary>
/// A post's time to publish has come (PP5.16). Staged with the schedule, under the request's site (<c>SiteScope.Current</c>),
/// and held by the outbox until <see cref="ScheduledAt"/>, so the outbox is the schedule: claimed by one Worker, retried, and
/// poisoned as any message is. It carries ids and the instant alone. A schedule moved or cancelled leaves its message to
/// arrive and find the post no longer set for this instant, which does nothing, as does a second delivery.
/// </summary>
/// <param name="PostId">The post.</param>
/// <param name="ScheduledAt">The instant it was set for, which the post must still hold for anything to be done.</param>
/// <param name="AccountId">
/// Who set it: still an active member with a confirmed address when it is due, or the schedule is missed. An id, never an
/// address; erasing the account (PP19.11a) reaches a pending message too.
/// </param>
public sealed record PostScheduleDueMessage(Guid PostId, DateTimeOffset ScheduledAt, Guid AccountId) : IOutboxMessage
{
    public static string OutboxType => "posts.schedule-due";
}
