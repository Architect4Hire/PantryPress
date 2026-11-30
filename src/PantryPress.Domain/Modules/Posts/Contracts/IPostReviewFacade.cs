using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// The review workflow (POST-010, SITE-010; PP5.17): an author submits a post for review, and an Editor or Owner approves it -
/// which publishes it now - or returns it with a note. Works on the request's site, which the route's site policy entered
/// (tenancy.md rule 4), and decides who reaches the post exactly as the post's own routes do: an Author submits only their
/// own posts, and anyone else's is <see cref="PostErrors.PostNotFound"/>.
/// <para>
/// Submitting is open to anyone who reaches the post, whether or not the blog asks for review; while it does, it is the only
/// way an Author's post goes live (<see cref="PostErrors.ReviewRequired"/> answers their publish and schedule). A post being
/// reviewed is still edited: approving and returning each send the version the reviewer read, so an approval never
/// publishes words its reviewer has not seen.
/// </para>
/// <para>
/// Each call is safe to repeat where repeating means the same thing: a submit of a post already waiting changes nothing and
/// answers <c>changed: false</c> whatever version it sent. An approval or a return of a post no longer waiting answers
/// <see cref="PostErrors.PostNotSubmitted"/>; the retry of one whose answer was lost gets its first answer back only with the
/// same <c>Idempotency-Key</c>. Nothing here is audited: like publishing, review is a blogger's content, not a security or
/// operator action (backend.md); turning the policy on or off is, and is audited by Sites.
/// </para>
/// </summary>
public interface IPostReviewFacade
{
    /// <summary>
    /// Asks for the post to be reviewed, if it is still the version the caller read; any note a reviewer sent back before
    /// goes. A post already waiting answers <c>changed: false</c> right after the post is found and not deleted, whatever
    /// version was sent and whatever was edited since. Asks, in order: <see cref="PostErrors.PostNotFound"/>;
    /// <see cref="PostErrors.PostDeleted"/>; <see cref="PostErrors.PostScheduled"/> for a post set to publish later; <see cref="AccountErrors.EmailNotVerified"/>
    /// when the caller's address is not confirmed (ACCT-001); <see cref="PostErrors.PostNotReady"/> when the readiness check
    /// finds anything blocking (POST-006), so no reviewer is asked to approve a post that cannot be published;
    /// <see cref="PostErrors.PostChanged"/>.
    /// </summary>
    Task<Result<PostReviewed>> SubmitAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// An Editor's or Owner's approval: publishes the post now, as a publish now would (<see cref="IPostPublishingFacade"/>),
    /// with the approver's own address (ACCT-001), and takes it out of review in the same commit - even when it is an update
    /// that shows readers nothing new. Asks, in order: <see cref="SiteErrors.SiteRoleRequired"/> for an Author;
    /// <see cref="PostErrors.PostNotFound"/>; <see cref="PostErrors.PostDeleted"/>; <see cref="PostErrors.PostNotSubmitted"/>
    /// for a post not waiting for review; then a publish's own refusals from <see cref="AccountErrors.EmailNotVerified"/> on.
    /// To approve a post for later, an Editor or Owner sets its time instead, which also takes it out of review.
    /// </summary>
    Task<Result<PostPublished>> ApproveAsync(
        AccountId account,
        string siteSlug,
        PostPublishingRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// An Editor's or Owner's return: sends the post back to its author, with the note exactly as written (none when it is
    /// empty or only white space),
    /// if it is still the version the reviewer read. Asks, in order: <see cref="SiteErrors.SiteRoleRequired"/> for an Author;
    /// <see cref="PostErrors.PostNotFound"/>; <see cref="PostErrors.PostDeleted"/>; <see cref="PostErrors.PostNotSubmitted"/>;
    /// <see cref="PostErrors.PostChanged"/>. A note too long, or holding a character that cannot be kept, is a field error at
    /// <c>note</c>.
    /// </summary>
    Task<Result<PostReviewed>> ReturnAsync(
        AccountId account,
        string siteSlug,
        ReturnPostRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Return one post to its author.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="Version">The post's version exactly as the reviewer read it.</param>
/// <param name="Note">What to change, as the reviewer writes it: up to 1,000 characters, line breaks kept. Optional.</param>
public sealed record ReturnPostRequest(PostId PostId, string? Version, string? Note);

/// <summary>What the return route reads from its body: the post comes from its address (PP5.17).</summary>
/// <param name="Version">Required: the post's version exactly as it was read.</param>
/// <param name="Note">Optional: what to change, up to 1,000 characters.</param>
public sealed record ReturnPostBody(string? Version, string? Note);

/// <summary>What a submit or a return did.</summary>
/// <param name="Current">The post as it now stands, whole, with the version its next save sends.</param>
/// <param name="Changed">
/// True when this request - or the answer replayed for its <c>Idempotency-Key</c> - moved the post; false when a submit
/// found it already waiting for review, and nothing was done.
/// </param>
public sealed record PostReviewed(PostDetail Current, bool Changed);
