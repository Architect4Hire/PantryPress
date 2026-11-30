using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The review workflow's rules (POST-010, SITE-010; PP5.17). Pure: the site's policy and the caller's role are read by the
/// facade and handed in, and "now" is given, never read.
/// <para>
/// An Owner may ask that Authors' posts be reviewed before they go live. While that is on, an Author never publishes or
/// schedules: they submit the post, and an Editor or Owner approves it - which publishes it now - or returns it, with a note
/// when they write one. Anyone who reaches a post may submit it, policy or none, so an Author can ask for a second look on a
/// blog that does not require one. A post being reviewed is still edited: the version a reviewer sends decides whether they
/// approve the words they read.
/// </para>
/// <para>
/// Whatever takes a post out of review clears it: a publish of any kind (it is live, or on its way), a schedule (an Editor
/// or Owner chose when it goes), and deleting it. Taking a live post down does not: an update waiting for review still waits.
/// </para>
/// </summary>
internal static class PostReview
{
    /// <summary>
    /// Whether a member with <paramref name="role"/> must have their posts reviewed rather than publish them, on a site whose
    /// policy is <paramref name="required"/>: only an Author, and only while the Owner asks for review.
    /// </summary>
    public static bool NeedsReview(SiteRole role, bool required) => required && role == SiteRole.Author;

    /// <summary>Whether a member with <paramref name="role"/> reviews posts - approves and returns them: an Editor or Owner.</summary>
    public static bool CanReview(SiteRole role) => role is SiteRole.Owner or SiteRole.Editor;

    /// <summary>
    /// Whether a member with <paramref name="role"/> could ever be asked to submit instead of publish, so the blog's policy is
    /// worth reading for them at all: only an Author.
    /// </summary>
    public static bool MayNeedReview(SiteRole role) => role == SiteRole.Author;

    /// <summary>
    /// Whether a post in <paramref name="status"/> may be submitted: anything not set for later. A draft, one taken down, and
    /// an update to a post readers see alike; a post set for later has its time cancelled first, so it is never waiting for a
    /// reviewer and a clock at once.
    /// </summary>
    public static bool CanSubmit(PostStatus status) => status != PostStatus.Scheduled;

    /// <summary>
    /// Whether a reviewer's note can be kept exactly as written: well-formed text, as a paragraph's is, that may also break
    /// into lines, since a note is a few sentences of plain text and never a block document.
    /// </summary>
    public static bool IsReadableNote(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return BlockText.IsWellFormed(note.Replace('\r', ' ').Replace('\n', ' '));
    }

    /// <summary>Whether the post is waiting for a reviewer now.</summary>
    public static bool IsWaiting(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        return post.ReviewState == PostReviewState.Submitted;
    }

    /// <summary>Asks for the post to be reviewed: any note a reviewer sent back before is answered, and goes.</summary>
    public static void Submit(Post post, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (!CanSubmit(post.Status) || post.DeletedAt is not null)
        {
            throw new InvalidOperationException($"A post that is {post.Status}, or in the trash, is never submitted for review.");
        }

        post.ReviewState = PostReviewState.Submitted;
        post.ReviewNote = null;
        post.ReviewChangedAt = now;
    }

    /// <summary>
    /// Sends the post back to its author with <paramref name="note"/>, exactly as the reviewer wrote it; a note that is empty
    /// or only white space is none.
    /// </summary>
    public static void Return(Post post, string? note, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (!IsWaiting(post))
        {
            throw new InvalidOperationException("Only a post waiting for review is sent back.");
        }

        post.ReviewState = PostReviewState.Returned;
        post.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note;
        post.ReviewChangedAt = now;
    }

    /// <summary>Takes the post out of review, whatever it stood at: it is published, set for later, or deleted.</summary>
    public static void Clear(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        post.ReviewState = PostReviewState.None;
        post.ReviewNote = null;
        post.ReviewChangedAt = null;
    }
}
