using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostReviewFacade"/>
/// <remarks>
/// <para>
/// A submit's cheap refusals and the readiness check run first, with nothing locked, because readiness asks Recipes in its
/// own unit of work; then, under the post's lock, who reaches it, the trash, its status, a repeat, and its version are
/// decided again, and the post's move commits alone. A return decides everything under the lock. An approval is
/// <see cref="PostPublisher"/>'s, with the approver's address and the version they read, and asks under the publish's own
/// lock that the post is still waiting.
/// </para>
/// <para>
/// No message is staged: nothing is owed outside the database until a publish, which stages its own. Telling an Editor that
/// a post is waiting is the list's (<c>review=submitted</c>), not an email (PP5.17's recorded default).
/// </para>
/// </remarks>
internal sealed class PostReviewFacade(
    IValidator<PostPublishingRequest> validator,
    IValidator<ReturnPostRequest> returnValidator,
    PostsDataLayer data,
    PostCaller caller,
    PostChecklist checklist,
    PostPublisher publisher,
    PostDetailReader details,
    IClock clock) : IPostReviewFacade
{
    public async Task<Result<PostReviewed>> SubmitAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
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

        // Already waiting: nothing to do, and nothing to judge again, so a submit whose answer was lost hears the same
        // whatever was edited since. The lock asks again.
        if (PostReview.IsWaiting(read))
        {
            return new PostReviewed(await details.ReadAsync(read, revision: null, cancellationToken), Changed: false);
        }

        if (!PostReview.CanSubmit(read.Status))
        {
            return PostErrors.PostScheduled;
        }

        if (!await checklist.ConfirmedAsync(account, cancellationToken))
        {
            return AccountErrors.EmailNotVerified;
        }

        // Judged now, as a schedule judges it, so no reviewer is asked to approve what cannot be published; the approval
        // judges it again, on the approver's own address.
        var body = BlockDocumentJson.Read(read.Body);
        if (!PostReadinessCheck.IsReady(await checklist.ItemsAsync(read, body, confirmed: true, cancellationToken)))
        {
            return PostErrors.PostNotReady;
        }

        var now = clock.UtcNow;

        // As a publish's: kept across the retry of an attempt whose commit landed, so that retry says it moved the post.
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

                if (!PostReview.CanSubmit(row.Status))
                {
                    return PostErrors.PostScheduled;
                }

                // Already waiting: nothing is done, whatever version was sent, so a submit whose answer was lost is safe to
                // send again, and the time it was first submitted stands.
                if (PostReview.IsWaiting(row))
                {
                    return (row, staged);
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                PostReview.Submit(row, now);
                data.StageChangedPost(row);
                staged = true;
                return (row, true);
            },
            cancellationToken);

        return outcome.IsSuccess
            ? new PostReviewed(
                await details.ReadAsync(outcome.Value.Post, revision: null, cancellationToken),
                outcome.Value.Changed)
            : outcome.Error;
    }

    public async Task<Result<PostPublished>> ApproveAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await ReviewerAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        PostVersion.TryRead(request.Version, out var expected);
        var published = await publisher.PublishAsync(
            new PostPublishCall(
                request.PostId,
                author => PostEditor.Reaches(role.Value, account, author),
                account,
                expected,
                Due: null,
                Approving: true),
            cancellationToken);
        return published.IsSuccess
            ? await details.PublishedAsync(published.Value, cancellationToken)
            : published.Error;
    }

    public async Task<Result<PostReviewed>> ReturnAsync(
        AccountId account,
        string siteSlug,
        ReturnPostRequest request,
        CancellationToken cancellationToken)
    {
        if (await returnValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await ReviewerAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        PostVersion.TryRead(request.Version, out var expected);
        var post = request.PostId;
        var now = clock.UtcNow;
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

                if (!PostReview.IsWaiting(row))
                {
                    // Not waiting - unless this very call sent it back, in an attempt whose commit landed.
                    return staged && row.ReviewState == PostReviewState.Returned
                        ? (row, true)
                        : PostErrors.PostNotSubmitted;
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                PostReview.Return(row, request.Note, now);
                data.StageChangedPost(row);
                staged = true;
                return (row, true);
            },
            cancellationToken);

        return outcome.IsSuccess
            ? new PostReviewed(
                await details.ReadAsync(outcome.Value.Post, revision: null, cancellationToken),
                outcome.Value.Changed)
            : outcome.Error;
    }

    /// <summary>
    /// The caller's role, when it lets them review: an Editor or an Owner. The route's Editor policy already refused anyone
    /// else; the facade asks again, as facades re-check (auth.md), so no other caller can approve.
    /// </summary>
    private async Task<Result<SiteRole>> ReviewerAsync(AccountId account, string siteSlug, CancellationToken cancellationToken)
    {
        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        return PostReview.CanReview(role.Value) ? role.Value : SiteErrors.SiteRoleRequired;
    }
}
