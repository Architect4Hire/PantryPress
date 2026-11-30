using FluentValidation;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostScheduleFacade"/>
/// <remarks>
/// <para>
/// The time zone is the site's, asked of Sites through its contract; the instant is the time service's, which resolves a
/// daylight saving gap or overlap the one way the decision log records (PP0.5). The cheap refusals and the readiness check
/// run first, with nothing locked, because readiness asks Recipes in its own unit of work; then, under the post's lock, who
/// reaches it, the trash, its status, a repeat, and its version are decided again, and the post's move and the message the
/// outbox holds for its time commit together.
/// </para>
/// <para>
/// A schedule moved or cancelled leaves its earlier message waiting: when it comes due it finds the post set for another
/// time, or none, and does nothing. So nothing here ever reaches into the outbox to take a message back.
/// </para>
/// </remarks>
internal sealed class PostScheduleFacade(
    IValidator<SchedulePostRequest> validator,
    IValidator<PostPublishingRequest> unscheduleValidator,
    PostsDataLayer data,
    PostCaller caller,
    PostChecklist checklist,
    PostDetailReader details,
    ISiteTimeZone siteZone,
    ISiteReviewPolicy reviewPolicy,
    ITimeZoneService zones,
    IOutbox outbox,
    IClock clock) : IPostScheduleFacade
{
    public async Task<Result<PostScheduled>> ScheduleAsync(
        AccountId account,
        string siteSlug,
        SchedulePostRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        PostVersion.TryRead(request.Version, out var expected);
        PostScheduling.TryReadDate(request.Date, out var date);
        PostScheduling.TryReadTime(request.Time, out var time);
        var post = request.PostId;

        // The cheap refusals first, nothing locked, in the order the contract names them.
        if (await data.FindAsync(post, cancellationToken) is not { } read
            || !PostEditor.Reaches(role.Value, account, read.AuthorAccountId))
        {
            return PostErrors.PostNotFound;
        }

        if (read.DeletedAt is not null)
        {
            return PostErrors.PostDeleted;
        }

        // An Author on a blog that asks for review submits instead (POST-010; PP5.17). Cancelling stays theirs. Read before
        // the lock, as the publish reads it: a policy turned on in that moment lets this one through, and the Worker asks
        // again when the time comes.
        if (PostReview.MayNeedReview(role.Value)
            && PostReview.NeedsReview(role.Value, await reviewPolicy.RequiredForEnteredSiteAsync(cancellationToken)))
        {
            return PostErrors.ReviewRequired;
        }

        if (!await checklist.ConfirmedAsync(account, cancellationToken))
        {
            return AccountErrors.EmailNotVerified;
        }

        if (!PostScheduling.CanSchedule(read.Status))
        {
            return PostErrors.PostAlreadyLive;
        }

        // Judged now, so a blogger hears today what would stop it tomorrow; the publish judges it again when it is due.
        var body = BlockDocumentJson.Read(read.Body);
        if (!PostReadinessCheck.IsReady(await checklist.ItemsAsync(read, body, confirmed: true, cancellationToken)))
        {
            return PostErrors.PostNotReady;
        }

        // The site's own zone, never the browser's, asked of Sites for the site the route's policy entered.
        var zone = await siteZone.ForEnteredSiteAsync(cancellationToken);
        var at = zones.ToUtc(date, time, zone);
        if (PostScheduling.Refusal(at, clock.UtcNow) is { } refused)
        {
            return Error.Validation(refused);
        }

        // As a publish's: kept across the retry of an attempt whose commit landed, so that retry says it set the post.
        var staged = false;

        var outcome = await data.RunLockedAsync<Result<(Post Post, bool Changed)>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row
                    || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                if (row.DeletedAt is not null)
                {
                    return PostErrors.PostDeleted;
                }

                if (!PostScheduling.CanSchedule(row.Status))
                {
                    return PostErrors.PostAlreadyLive;
                }

                // Already set for exactly this time: nothing is done, whatever version was sent, so a schedule whose
                // answer was lost is safe to send again.
                if (PostScheduling.IsSetFor(row, at))
                {
                    return (row, staged);
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                PostScheduling.Schedule(row, at);
                data.StageChangedPost(row);
                outbox.Enqueue(new PostScheduleDueMessage(post.Value, at, account.Value), SiteScope.Current, availableAt: at);
                staged = true;
                return (row, true);
            },
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        var local = zones.ToLocal(at, zone);
        return new PostScheduled(
            await details.ReadAsync(outcome.Value.Post, revision: null, cancellationToken),
            outcome.Value.Changed,
            at,
            zone,
            PostScheduling.WriteDate(DateOnly.FromDateTime(local.DateTime)),
            PostScheduling.WriteTime(TimeOnly.FromDateTime(local.DateTime)));
    }

    public async Task<Result<PostUnscheduled>> UnscheduleAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken)
    {
        if (await unscheduleValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        PostVersion.TryRead(request.Version, out var expected);
        var post = request.PostId;
        var staged = false;

        var outcome = await data.RunLockedAsync<Result<(Post Post, bool Changed)>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row
                    || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                if (row.DeletedAt is not null)
                {
                    return PostErrors.PostDeleted;
                }

                if (row.Status != PostStatus.Scheduled)
                {
                    // Set for no time: nothing to cancel, whatever version was sent, so a cancel is safe to send again.
                    // A post readers are shown has never been set for later, and says so.
                    return PostScheduling.CanSchedule(row.Status) ? (row, staged) : PostErrors.PostAlreadyLive;
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                PostScheduling.Unschedule(row);
                data.StageChangedPost(row);
                staged = true;
                return (row, true);
            },
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        return new PostUnscheduled(
            await details.ReadAsync(outcome.Value.Post, revision: null, cancellationToken),
            outcome.Value.Changed);
    }
}
