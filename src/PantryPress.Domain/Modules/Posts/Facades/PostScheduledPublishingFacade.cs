using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostScheduledPublishing"/>
/// <remarks>
/// Runs in the Worker, on the site the outbox delivery entered (tenancy.md rule 10). The schedule stands only while the post
/// is set for exactly its time, which the publish asks before anything else and again under the post's lock, so a duplicate
/// delivery, a cancel, a move, or a publish now each make the message do nothing. Who set it is asked about again, as they
/// stand now, of Sites for the entered site alone (PP5.17): still an active member; if an Author, still the post's author;
/// and not an Author on a blog that now asks for review. A schedule failing any of them is missed, never turned into
/// something else: a schedule set before the policy was turned on is not made a submission.
/// </remarks>
internal sealed class PostScheduledPublishingFacade(
    PostsDataLayer data,
    PostPublisher publisher,
    ISiteMembershipFacade memberships,
    ISiteReviewPolicy reviewPolicy) : IPostScheduledPublishing
{
    public async Task<ScheduledPublishOutcome> PublishDueAsync(PostScheduleDueMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var post = new PostId(message.PostId);
        var scheduler = new AccountId(message.AccountId);

        // Stale before missed: a schedule cancelled or moved is no one's to miss.
        if (await data.FindAsync(post, cancellationToken) is not { } read || !PostScheduling.IsSetFor(read, message.ScheduledAt))
        {
            return ScheduledPublishOutcome.Stale;
        }

        if (await memberships.ActiveRoleAsync(scheduler, cancellationToken) is not { } role)
        {
            return ScheduledPublishOutcome.MissedSchedulerGone;
        }

        // Reach as a publish now decides it (SITE-010): an Author whose post's byline moved since no longer publishes it.
        if (!PostEditor.Reaches(role, scheduler, read.AuthorAccountId))
        {
            return ScheduledPublishOutcome.MissedNotTheirs;
        }

        if (PostReview.MayNeedReview(role)
            && PostReview.NeedsReview(role, await reviewPolicy.RequiredForEnteredSiteAsync(cancellationToken)))
        {
            return ScheduledPublishOutcome.MissedReviewRequired;
        }

        // Asked again under the lock with the same rule; a byline moved in that moment answers not found, which reads as
        // stale - the schedule is not this scheduler's to keep.
        var published = await publisher.PublishAsync(
            new PostPublishCall(
                post,
                Reaches: author => PostEditor.Reaches(role, scheduler, author),
                scheduler,
                Expected: null,
                Due: message.ScheduledAt),
            cancellationToken);
        return published.IsSuccess ? ScheduledPublishOutcome.Published : Outcome(published.Error);
    }

    /// <summary>
    /// What a refused publish means for the schedule. Anything a publish with no version can answer has a place here; an
    /// error with none is a bug, and throws, so the outbox retries it and an operator sees it.
    /// </summary>
    private static ScheduledPublishOutcome Outcome(Error error)
    {
        if (error == PostPublisher.NotDue || error == PostErrors.PostNotFound || error == PostErrors.PostDeleted)
        {
            return ScheduledPublishOutcome.Stale;
        }

        if (error == AccountErrors.EmailNotVerified)
        {
            return ScheduledPublishOutcome.MissedEmailNotVerified;
        }

        // A card naming a recipe the blog no longer has is refused at the card, as validation: it blocks the post as surely
        // as anything the checklist names.
        if (error == PostErrors.PostNotReady || error.Kind == ErrorKind.Validation)
        {
            return ScheduledPublishOutcome.MissedNotReady;
        }

        throw new InvalidOperationException($"A scheduled publish was refused for a reason it has no answer for: {error.Code}.");
    }
}
