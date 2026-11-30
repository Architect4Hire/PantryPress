using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// A post as a caller reads it (PP5.6): its row, the words it is filed under, and what its author is called (POST-004;
/// PP5.19). One place, so a read, a save, a publish, a schedule, a review, and a restore all answer with the same post.
/// <para>
/// Built once a save has committed, so the version is the one the database gave the row: the version the next save or
/// publish sends. The filing is read after the lock is gone, so it is the filing as it stands - this call's unless another
/// request refiled the post in between, the same thing a read a moment later would say.
/// </para>
/// <para>
/// The author's name is asked of Accounts by the post's own author id, and of nobody else, so a post by someone who has
/// left the blog still names them. It is their name now: none is kept with the post. ApiService's alone: the Worker
/// publishes a post and answers nobody, so it names no one.
/// </para>
/// </summary>
internal sealed class PostDetailReader(PostsDataLayer data, IAccountNames names)
{
    public async Task<PostDetail> ReadAsync(Post post, PostRevisionSaved? revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(post);
        return PostDetails.From(
            post,
            post.AuthorAccountId is { } author
                ? (await names.FindNamesAsync([author], cancellationToken)).GetValueOrDefault(author)
                : null,
            await data.FiledUnderAsync(post.Id, PostTermKind.Category, cancellationToken),
            await data.FiledUnderAsync(post.Id, PostTermKind.Tag, cancellationToken),
            revision);
    }

    /// <summary>A page of the editor's list, each post named by its author; one question for the whole page.</summary>
    public async Task<IReadOnlyList<PostSummary>> SummariesAsync(
        IReadOnlyList<PostListed> posts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posts);
        var named = await names.FindNamesAsync(
            [.. posts.Where(p => p.AuthorAccountId is not null).Select(p => p.AuthorAccountId!.Value).Distinct()],
            cancellationToken);
        return
        [
            .. posts.Select(p => PostDetails.Summary(
                p,
                p.AuthorAccountId is { } author ? named.GetValueOrDefault(author) : null)),
        ];
    }

    /// <summary>What a publish answers its caller with.</summary>
    public async Task<PostPublished> PublishedAsync(PostPublishOutcome published, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(published);
        return new PostPublished(
            await ReadAsync(published.Post, revision: null, cancellationToken),
            published.Changed,
            published.Revision.Value,
            published.Number,
            published.At);
    }
}
