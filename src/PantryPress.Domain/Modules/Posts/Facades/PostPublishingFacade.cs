using FluentValidation;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostPublishingFacade"/>
/// <remarks>
/// A publish now is <see cref="PostPublisher"/>'s, with the caller's reach (SITE-010), the caller's address (ACCT-001), the
/// version the caller read, and whether the blog asks for this caller's posts to be reviewed (POST-010, PP5.17); a schedule's
/// time come and a reviewer's approval take the same steps (PP5.16, PP5.17). Taking down is this facade's own, and leaves a
/// post's review as it stands.
/// </remarks>
internal sealed class PostPublishingFacade(
    IValidator<PostPublishingRequest> validator,
    PostsDataLayer data,
    PostPhotoUsesDataLayer photoUses,
    PostCaller caller,
    PostPublisher publisher,
    PostDetailReader details,
    ISiteReviewPolicy reviewPolicy,
    IOutbox outbox) : IPostPublishingFacade
{
    public async Task<Result<PostPublished>> PublishAsync(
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
        var published = await publisher.PublishAsync(
            new PostPublishCall(
                request.PostId,
                author => PostEditor.Reaches(role.Value, account, author),
                account,
                expected,
                Due: null,
                NeedsReview: PostReview.MayNeedReview(role.Value)
                    && PostReview.NeedsReview(role.Value, await reviewPolicy.RequiredForEnteredSiteAsync(cancellationToken))),
            cancellationToken);
        return published.IsSuccess
            ? await details.PublishedAsync(published.Value, cancellationToken)
            : published.Error;
    }

    public async Task<Result<PostUnpublished>> UnpublishAsync(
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

        // As a publish's: kept across the retry of an attempt whose commit landed, so that retry says the post was moved.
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

                // Already taken down: nothing is done, whatever version was sent. This is also what the retry of an attempt
                // whose commit landed meets, so the page is never removed twice, and that retry still says it moved the post.
                if (row.Status is PostStatus.Unpublished)
                {
                    return (row, staged);
                }

                if (!PostPublishing.CanUnpublish(row.Status))
                {
                    return PostErrors.PostNotPublished;
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                PostPublishing.Unpublish(row);
                data.StageChangedPost(row);

                // Readers are shown nothing of it now, so its published revision uses no photo (PP6.7's index).
                await photoUses.StageTakenDownAsync(post, token);
                outbox.Enqueue(new PostUnpublishedMessage(post.Value), SiteScope.Current);
                staged = true;
                return (row, true);
            },
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        return new PostUnpublished(
            await details.ReadAsync(outcome.Value.Post, revision: null, cancellationToken),
            outcome.Value.Changed);
    }
}
