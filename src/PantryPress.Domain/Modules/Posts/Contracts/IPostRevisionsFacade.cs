using System.Text.Json;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// A post's draft history (POST-003; PP-D04; PP5.4): saving the working copy as a revision, listing what has been saved,
/// comparing two of them, and putting one back. The posts table is the working copy, the draft a blogger edits; a revision
/// is a copy of it at one moment, written once and never changed or removed, so history is never rewritten and publishing
/// (PP5.14) adds its own kind beside these. Works on the request's site: the caller has entered it, and a post of any other
/// site is no post here.
/// </summary>
/// <remarks>
/// The save path writes history itself (PP5.6), so <see cref="SaveDraftRevisionAsync"/> has no route. The history, compare,
/// and restore routes (PP5.12) call the other three, which decide who may reach the post as a save does (SITE-010): an
/// Owner or Editor any of the site's posts, an Author only a post they are the author of - and for an Author anyone else's
/// post is <see cref="PostErrors.PostNotFound"/>, the answer a post that never existed gets.
/// </remarks>
public interface IPostRevisionsFacade
{
    /// <summary>
    /// Saves the post's working copy as a draft revision, if it is still the version the caller read. Saves close together
    /// coalesce into the revision already there (<see cref="PostRevisionSaveOutcome.Coalesced"/>), and content a revision
    /// already holds is never written twice (<see cref="PostRevisionSaveOutcome.Unchanged"/>). Otherwise
    /// <see cref="PostErrors.PostNotFound"/>, <see cref="PostErrors.PostChanged"/> (nothing saved), or a validation error.
    /// No route calls it: the post's own save keeps its history (PP5.6), and who may reach the post is that caller's.
    /// </summary>
    Task<Result<PostRevisionSaved>> SaveDraftRevisionAsync(SaveDraftRevisionRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The post's revisions, newest first. An empty page for a post that has none; <see cref="PostErrors.PostNotFound"/>
    /// for a post this site does not have or the caller may not reach, so the list says nothing a reader of the post could
    /// not already know.
    /// </summary>
    Task<Result<PostRevisionPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostRevisionsRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// What changed between two versions of the post, field by field and block by block. Either side may be the working
    /// copy as it stands (a null id), which is how history compares a saved version with the post being edited. Comparing
    /// a version with itself is an empty comparison, not an error. Otherwise
    /// <see cref="PostErrors.PostNotFound"/>, <see cref="PostErrors.RevisionNotFound"/>, or a validation error.
    /// </summary>
    Task<Result<PostRevisionComparison>> CompareAsync(
        AccountId account,
        string siteSlug,
        ComparePostRevisionsRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Puts a revision's words back into the working copy and saves the result as a new draft revision, if the post is
    /// still the version the caller read. The post's address, status, byline, and filing never move with it (PP5.15 owns a
    /// published post's slug). The words as they stand are saved first, so a restore can be undone from history alone, and
    /// the answer names that revision (<see cref="PostRevisionRestored.Kept"/>). A revision whose words the post already
    /// holds changes nothing (<see cref="PostRevisionRestored.Changed"/> false). A restore is a save: a post in the trash
    /// is <see cref="PostErrors.PostDeleted"/>, and a recipe card the revision shows is checked as the site's own, at that
    /// card's place in the body (RCP-009), and so is every photo it shows that the post does not name already, as one the
    /// blog may use (MED-001; PP6.1a). So a version holding a photo refused since is not put back, the one a restore kept
    /// included. Otherwise <see cref="PostErrors.PostNotFound"/>,
    /// <see cref="PostErrors.RevisionNotFound"/>, <see cref="PostErrors.PostChanged"/> (nothing saved), or a validation
    /// error.
    /// <para>
    /// This is the one call here that moves the post, so it is not safe to repeat by itself: a retry whose first attempt
    /// landed meets a version that has moved and is answered <see cref="PostErrors.PostChanged"/>, with the restore already
    /// done. Its route takes <c>Idempotency-Key</c> so a lost answer can be asked for again (api-contract.md), and says so.
    /// A retry inside one call - a commit that landed and lost its answer - finds its own revisions and adds nothing.
    /// </para>
    /// </summary>
    Task<Result<PostRevisionRestored>> RestoreAsync(
        AccountId account,
        string siteSlug,
        RestorePostRevisionRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Save the post's working copy as a draft revision.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="ExpectedVersion">
/// The post's version as the caller read it (its row version, 8 bytes). A post changed since is refused, never frozen with
/// edits the caller has not seen.
/// </param>
public sealed record SaveDraftRevisionRequest(PostId PostId, byte[]? ExpectedVersion);

/// <summary>Ask for a page of the post's history.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="Limit">
/// How many revisions to answer with: 1 to <see cref="PostLimits.MaxRevisionPageSize"/>, and
/// <see cref="PostLimits.DefaultRevisionPageSize"/> when none is given.
/// </param>
/// <param name="Cursor">Where the last page ended, opaque to the client.</param>
public sealed record ListPostRevisionsRequest(PostId PostId, int? Limit = null, string? Cursor = null);

/// <summary>Compare two versions of one post.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="From">The older side, or null for the working copy as it stands.</param>
/// <param name="To">The newer side, or null for the working copy as it stands.</param>
public sealed record ComparePostRevisionsRequest(PostId PostId, PostRevisionId? From, PostRevisionId? To);

/// <summary>Put a revision's words back into the working copy.</summary>
/// <param name="PostId">The post, on the request's site.</param>
/// <param name="Revision">The revision to put back, one of this post's.</param>
/// <param name="Version">
/// The post's version exactly as it was read (<see cref="PostDetail.Version"/>); a post changed since is refused.
/// </param>
public sealed record RestorePostRevisionRequest(PostId PostId, PostRevisionId Revision, string? Version);

/// <summary>What a restore's route reads from its body: the post and the version come from its address (PP5.12).</summary>
/// <param name="Version">Required: the post's version exactly as it was read.</param>
public sealed record RestorePostRevisionBody(string? Version);

/// <summary>
/// What a save of the working copy ended with. Kebab-case wire names, a wire contract, never renamed: the editor reads them
/// to tell a save that was kept from one that belongs with the last (PP5.11).
/// </summary>
public enum PostRevisionSaveOutcome
{
    /// <summary>A revision was written.</summary>
    Created,

    /// <summary>
    /// Nothing was written: the latest draft revision is recent enough that this save belongs with it (POST-003's
    /// coalescing). The answer names that revision. The working copy still holds every word; only history is spared a row.
    /// </summary>
    Coalesced,

    /// <summary>
    /// Nothing was written: the latest draft revision already holds exactly these words, however long ago it was made. The
    /// answer names that revision, so a retried save is safe.
    /// </summary>
    Unchanged,
}

/// <summary>The revision a save of the working copy ended with.</summary>
/// <param name="Id">The revision's id: a new one, or the one the save belongs with.</param>
/// <param name="Number">Its number among the post's revisions of either kind, from 1.</param>
/// <param name="At">When that revision was made (UTC).</param>
/// <param name="Outcome">Whether a revision was written, and if not, why not.</param>
public sealed record PostRevisionSaved(Guid Id, int Number, DateTimeOffset At, PostRevisionSaveOutcome Outcome);

/// <summary>A page of a post's history, newest first.</summary>
/// <param name="Items">The revisions.</param>
/// <param name="NextCursor">The cursor of the next page; none on the last.</param>
public sealed record PostRevisionPage(IReadOnlyList<PostRevisionSummary> Items, string? NextCursor);

/// <summary>One revision in the history list. No person is named: a revision freezes no account data (PP5.3).</summary>
/// <param name="Id">The revision's id.</param>
/// <param name="Number">Its number among the post's revisions, from 1.</param>
/// <param name="Kind">A draft save point, or what readers were shown.</param>
/// <param name="At">When it was made (UTC).</param>
public sealed record PostRevisionSummary(Guid Id, int Number, PostRevisionKind Kind, DateTimeOffset At);

/// <summary>What a restore ended with: the post as it now stands, and what the restore did to its history.</summary>
/// <param name="Current">
/// The post's working copy after the restore, whole, with the version its next save has to send (PP5.6's hand-off): the
/// editor carries on from this, never from what it held before. Its <see cref="PostDetail.Revision"/> is the new revision,
/// or none when nothing changed.
/// </param>
/// <param name="Changed">
/// Whether the working copy moved. False when the post already held exactly the revision's words, and nothing was saved.
/// </param>
/// <param name="Revision">
/// The new draft revision holding the restored words, or - when nothing changed - the revision that was asked for. Both
/// revisions a restore writes - the words it overwrote and the restored words - are dated at the restore, not at the time
/// those words were first written, so numbers and times stay in step (history is ordered by number, and coalescing reads
/// the latest revision's time).
/// </param>
/// <param name="Number">That revision's number.</param>
/// <param name="At">When that revision was made (UTC).</param>
/// <param name="Kept">
/// The revision that holds the words the restore replaced - the one it kept first, or the latest draft revision when that
/// already held them - so restoring it undoes this restore, unless it shows a photo the blog may no longer use. None when
/// nothing changed.
/// </param>
public sealed record PostRevisionRestored(
    PostDetail Current,
    bool Changed,
    Guid Revision,
    int Number,
    DateTimeOffset At,
    Guid? Kept);

/// <summary>
/// One side of a comparison: a revision, or the working copy as it stands. Kebab-case names are a wire contract.
/// </summary>
/// <param name="Revision">The revision's id, or null for the working copy.</param>
/// <param name="Number">The revision's number, or null for the working copy.</param>
/// <param name="At">When the revision was made, or when the working copy was last saved (UTC).</param>
public sealed record PostRevisionSide(Guid? Revision, int? Number, DateTimeOffset At);

/// <summary>
/// What changed between two versions of a post (POST-003): the fields, each with both values, and the body as a list of
/// blocks that stayed, arrived, or went. Deterministic: the same two versions always compare the same way.
/// </summary>
/// <param name="From">The older side.</param>
/// <param name="To">The newer side.</param>
/// <param name="Fields">Every compared field, changed or not, in a fixed order.</param>
/// <param name="Blocks">The body, in the order a reader of the newer side would meet it, with what went interleaved.</param>
public sealed record PostRevisionComparison(
    PostRevisionSide From,
    PostRevisionSide To,
    IReadOnlyList<PostFieldComparison> Fields,
    IReadOnlyList<PostBlockChange> Blocks);

/// <summary>One of a post's fields on both sides of a comparison.</summary>
/// <param name="Field">Which field.</param>
/// <param name="From">Its value on the older side, as the blogger wrote it.</param>
/// <param name="To">Its value on the newer side.</param>
/// <param name="Changed">Whether the two differ, compared exactly: no trimming, no case folding.</param>
public sealed record PostFieldComparison(PostField Field, string? From, string? To, bool Changed);

/// <summary>
/// The post fields a revision freezes and a comparison reports. Not the body, which is compared block by block; not the
/// author, status, or times, which a revision never freezes. Kebab-case wire names, a wire contract, never renamed.
/// </summary>
public enum PostField
{
    Title,

    /// <summary>
    /// The post's address. Reported like any other field, and the one field a restore never puts back (POST-007, PP5.15):
    /// a screen offering to restore says so.
    /// </summary>
    Slug,
    Excerpt,
    SeoTitle,
    MetaDescription,
    CanonicalUrl,
}

/// <summary>One block of the body in a comparison.</summary>
/// <param name="Kind">Whether the block stayed, arrived, or went.</param>
/// <param name="Block">
/// The block as the editor writes it: one node of the block document's JSON (<c>type</c>, <c>attrs</c>, <c>content</c>,
/// <c>marks</c>, <c>text</c>), in the canonical form the server stores (PP5.2), so a screen renders it with the same
/// component that renders a body and no second spelling of a block exists. The typed records are not used here: they are
/// read from this JSON, not sent as it.
/// </param>
/// <param name="FromIndex">Where it was on the older side, from 0; null for a block that arrived.</param>
/// <param name="ToIndex">Where it is on the newer side; null for a block that went.</param>
public sealed record PostBlockChange(PostBlockChangeKind Kind, JsonElement Block, int? FromIndex, int? ToIndex);

/// <summary>
/// What became of one block between two versions. A block edited in place arrives as a <see cref="Removed"/> and an
/// <see cref="Added"/> at the same place: the screen pairs them if it wants to (PP5.12). Kebab-case wire names.
/// </summary>
public enum PostBlockChangeKind
{
    Unchanged,
    Added,
    Removed,
}
