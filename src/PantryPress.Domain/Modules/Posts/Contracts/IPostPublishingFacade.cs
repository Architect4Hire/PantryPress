using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// Publishing a post, taking it down, and publishing it again (POST-005, PP-D04; PP5.14). Works on the request's site, which
/// the route's site policy entered (tenancy.md rule 4), and decides who reaches the post exactly as the post's own routes
/// do (SITE-010): an Author publishes their own posts, and anyone else's is <see cref="PostErrors.PostNotFound"/>.
/// <para>
/// Publishing freezes what readers will see into a <see cref="PostRevisionKind.Published"/> revision - the post's words, the
/// categories and tags it is filed under, the photos its body names, and a published revision of every recipe its cards
/// name - which is never changed or removed. It never makes a post live by itself: it stages a message for the page build
/// (<see cref="PostPublishedMessage"/>), and a post first published, or published again after being taken down, is
/// <see cref="PostStatus.Publishing"/> until the build confirms (PP7.12). A live post being updated stays
/// <see cref="PostStatus.Published"/>, because its readers still see the version before.
/// </para>
/// <para>
/// A publish that moves the post from the address readers were last shown leaves a redirect there, which leads to the post
/// wherever it is live (POST-007; PP5.15); one that changes what readers read on its page - its title, summary, body, or a
/// card's recipe - sets <see cref="PostDetail.UpdatedOn"/>. A first publish does neither.
/// </para>
/// <para>
/// Both calls are safe to repeat: one that would change nothing changes nothing - no revision, no message - and answers
/// <c>changed: false</c> whatever version it sent.
/// </para>
/// </summary>
public interface IPostPublishingFacade
{
    /// <summary>
    /// Publishes the post as its working copy stands, if it is still the version the caller read, and takes it out of review
    /// if it was waiting for one (PP5.17). Asks, in order: <see cref="PostErrors.PostNotFound"/>;
    /// <see cref="PostErrors.PostDeleted"/>; <see cref="PostErrors.ReviewRequired"/> for an Author on a blog that asks for
    /// review (POST-010), who submits instead (<see cref="IPostReviewFacade"/>);
    /// <see cref="AccountErrors.EmailNotVerified"/> when the caller's address is not confirmed (ACCT-001);
    /// <see cref="PostErrors.PostNotReady"/> when the readiness check finds anything blocking (POST-006);
    /// <see cref="PostErrors.PostChanged"/>; or a validation error at a recipe card naming a recipe that is not the blog's.
    /// Nothing is published on any of them.
    /// </summary>
    Task<Result<PostPublished>> PublishAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Takes the post down, if it is still the version the caller read: it becomes <see cref="PostStatus.Unpublished"/>, and
    /// its page is removed by the page build (<see cref="PostUnpublishedMessage"/>). Its published revisions are kept, so it
    /// can be published again. Otherwise <see cref="PostErrors.PostNotFound"/>, <see cref="PostErrors.PostDeleted"/>,
    /// <see cref="PostErrors.PostNotPublished"/> for a post readers were never shown, or <see cref="PostErrors.PostChanged"/>.
    /// </summary>
    Task<Result<PostUnpublished>> UnpublishAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Publish or take down one post.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="Version">
/// The post's version exactly as it was read (<see cref="PostDetail.Version"/>); a post changed since is refused, never
/// published with words the caller has not seen.
/// </param>
public sealed record PostPublishingRequest(PostId PostId, string? Version);

/// <summary>What a publish route reads from its body: the post comes from its address (PP5.14).</summary>
/// <param name="Version">Required: the post's version exactly as it was read.</param>
public sealed record PostPublishingBody(string? Version);

/// <summary>What a publish did.</summary>
/// <param name="Current">The post as it now stands, whole, with the version its next save or publish sends.</param>
/// <param name="Changed">
/// False when the post was already published with exactly these words, filing, recipes, and images, and nothing was done. True on
/// the retry of an attempt whose commit landed, which moved the post itself.
/// </param>
/// <param name="Revision">The published revision readers will see: the new one, or, when nothing changed, the one already published.</param>
/// <param name="Number">That revision's number in the post's history.</param>
/// <param name="At">When that revision was made (UTC).</param>
public sealed record PostPublished(PostDetail Current, bool Changed, Guid Revision, int Number, DateTimeOffset At);

/// <summary>What taking a post down did.</summary>
/// <param name="Current">The post as it now stands, whole.</param>
/// <param name="Changed">False when it was already taken down, and nothing was done.</param>
public sealed record PostUnpublished(PostDetail Current, bool Changed);

/// <summary>
/// A post was published, and its page owes a build (PP5.14; ARCH-004, ARCH-006): the published revision named is what the
/// build reads, never the working copy. Staged with the revision, under the request's site (<c>SiteScope.Current</c>), so
/// the build is owed if and only if the revision was saved. It carries ids alone. Its handler is the page-data build job
/// (PP7.11); until it exists the message waits in the outbox, since the Worker claims only the types it handles.
/// <para>
/// Delivery is at least once and in no order (PP1.10): a publish, a take-down, and a publish again can arrive in any order,
/// and so can two publishes. So the handler decides from the post as it now stands - its status and its latest published
/// revision - and treats <see cref="RevisionId"/> as a hint: a message naming a revision older than the latest published
/// one, or arriving for a post that is no longer published or on its way, builds nothing.
/// </para>
/// </summary>
/// <param name="PostId">The post.</param>
/// <param name="RevisionId">The published revision to build its page from.</param>
public sealed record PostPublishedMessage(Guid PostId, Guid RevisionId) : IOutboxMessage
{
    public static string OutboxType => "posts.published";
}

/// <summary>
/// A post was taken down, and its page owes removing (PP5.14; PP-D06: published data is removable on unpublish). Staged with
/// the post's change, under the request's site. Its handler is the page-data build job (PP7.11), which removes the page only
/// if the post is still taken down when the message arrives: delivery is in no order, as for <see cref="PostPublishedMessage"/>.
/// </summary>
/// <param name="PostId">The post.</param>
public sealed record PostUnpublishedMessage(Guid PostId) : IOutboxMessage
{
    public static string OutboxType => "posts.unpublished";
}
