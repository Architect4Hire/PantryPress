using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;

namespace PantryPress.Domain.Modules.Posts.DataLayer;

/// <summary>
/// Composes the post, revision, and word repositories for a post's working copy (ARCH-002; PP5.6): the reads a save
/// decides by, the rows it stages, and the one transaction they run in. A save reads and stages under the post's lock,
/// inside <see cref="RunLockedAsync"/>, so the post's words, the words it is filed under, and the revision that freezes
/// them are one save or none at all; the list and a read of one post take no lock.
/// </summary>
internal sealed class PostsDataLayer(
    PostRepository posts,
    PostRevisionRepository revisions,
    PostTermRepository terms,
    PostRedirectRepository redirects,
    PostsUnitOfWork unitOfWork)
{
    /// <inheritdoc cref="PostsUnitOfWork.RunLockedAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/>
    public Task<T> RunLockedAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunLockedAsync(attempt, cancellationToken);

    /// <inheritdoc cref="PostRepository.NamingPhotoAsync"/>
    public Task<List<PostPhotoCandidate>> PostsNamingPhotoAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        posts.NamingPhotoAsync(photo, cancellationToken);

    /// <summary>
    /// The latest published revision of every live post of the site - published, or on its way - whose snapshot may name
    /// <paramref name="photo"/> (PP6.6): what readers see of a post, which a working copy changed since no longer shows. The
    /// revisions that may name it first, then which of their posts are live, each from its own repository.
    /// </summary>
    public async Task<List<PublishedPhotoCandidate>> PublishedNamingPhotoAsync(MediaAssetId photo, CancellationToken cancellationToken)
    {
        var snapshots = await revisions.LatestPublishedNamingPhotoAsync(photo, cancellationToken);
        if (snapshots.Count == 0)
        {
            return [];
        }

        var live = (await posts.LiveAsync([.. snapshots.Select(s => s.PostId)], cancellationToken)).ToDictionary(p => p.Id);
        return
        [
            .. snapshots
                .Where(s => live.ContainsKey(s.PostId))
                .Select(s => (Snapshot: s, Post: live[s.PostId]))
                .Select(x => new PublishedPhotoCandidate(
                    x.Post.Id,
                    x.Post.Title,
                    x.Post.Author,
                    x.Snapshot.SnapshotVersion,
                    x.Snapshot.Snapshot,
                    x.Post.UpdatedAt)),
        ];
    }

    /// <inheritdoc cref="PostsUnitOfWork.RunLockedAsync{T}(Func{CancellationToken, Task{T}}, Func{CancellationToken, Task{T}}, CancellationToken)"/>
    public Task<T> RunLockedAsync<T>(
        Func<CancellationToken, Task<T>> attempt,
        Func<CancellationToken, Task<T>> refused,
        CancellationToken cancellationToken) =>
        unitOfWork.RunLockedAsync(attempt, refused, cancellationToken);

    /// <inheritdoc cref="PostRepository.FindLockedAsync"/>
    public Task<Post?> FindLockedAsync(PostId post, CancellationToken cancellationToken) =>
        posts.FindLockedAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRepository.FindAsync"/>
    public Task<Post?> FindAsync(PostId post, CancellationToken cancellationToken) =>
        posts.FindAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRepository.SlugHeldAsync"/>
    public Task<bool> SlugHeldAsync(string slug, PostId? except, CancellationToken cancellationToken) =>
        posts.SlugHeldAsync(slug, except, cancellationToken);

    /// <summary>
    /// Which of <paramref name="slugs"/> a derived address must pass over: those a post of the site is at
    /// (<see cref="PostRepository.HeldSlugsAsync"/>), and those a redirect still leads from
    /// (<see cref="PostRedirectRepository.HeldFromSlugsAsync"/>, PP5.15), so a new post titled like an old one is never
    /// put where the old one's readers are still sent. An address the blogger sends is checked against posts alone.
    /// </summary>
    public async Task<IReadOnlyList<string>> HeldSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken cancellationToken)
    {
        var held = await posts.HeldSlugsAsync(slugs, cancellationToken);
        var redirected = await redirects.HeldFromSlugsAsync(slugs, cancellationToken);
        return [.. held.Union(redirected, StringComparer.Ordinal)];
    }

    /// <inheritdoc cref="PostRepository.ListPageAsync"/>
    public async Task<IReadOnlyList<PostListed>> ListPageAsync(
        PostListFilter filter,
        AccountId? onlyAuthor,
        PostListPosition? after,
        int take,
        CancellationToken cancellationToken) =>
        await posts.ListPageAsync(filter, onlyAuthor, after, take, cancellationToken);

    /// <summary>Stages a new post, saved when the attempt it was staged in commits.</summary>
    public void StageNewPost(Post post) => posts.Add(post);

    /// <inheritdoc cref="PostRepository.StageChanged"/>
    public void StageChangedPost(Post post) => posts.StageChanged(post);

    /// <inheritdoc cref="PostTermRepository.HeldIdsAsync"/>
    public Task<IReadOnlySet<PostTermId>> HeldTermIdsAsync(
        PostTermKind kind,
        IReadOnlyCollection<PostTermId> ids,
        CancellationToken cancellationToken) =>
        terms.HeldIdsAsync(kind, ids, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.FiledUnderAsync"/>
    public Task<IReadOnlyList<PostTermRef>> FiledUnderAsync(PostId post, PostTermKind kind, CancellationToken cancellationToken) =>
        terms.FiledUnderAsync(post, kind, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.FilingAsync"/>
    public Task<IReadOnlyList<PostTermLink>> FilingAsync(PostId post, CancellationToken cancellationToken) =>
        terms.FilingAsync(post, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.AddLink"/>
    public void StageFiling(PostTermLink link) => terms.AddLink(link);

    /// <inheritdoc cref="PostTermRepository.RemoveLink"/>
    public void StageUnfiling(PostTermLink link) => terms.RemoveLink(link);

    /// <inheritdoc cref="PostRevisionRepository.FindLandedAsync"/>
    public Task<(int Number, DateTimeOffset CreatedAt)?> FindLandedRevisionAsync(
        PostRevisionId revision,
        PostId post,
        CancellationToken cancellationToken) =>
        revisions.FindLandedAsync(revision, post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindLatestNumberAsync"/>
    public Task<int?> FindLatestRevisionNumberAsync(PostId post, CancellationToken cancellationToken) =>
        revisions.FindLatestNumberAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindLatestAsync"/>
    public Task<PostRevisionHead?> FindLatestRevisionAsync(PostId post, PostRevisionKind kind, CancellationToken cancellationToken) =>
        revisions.FindLatestAsync(post, kind, cancellationToken);

    /// <summary>Stages a new revision, saved when the attempt it was staged in commits.</summary>
    public void StageRevision(PostRevision revision) => revisions.Add(revision);

    /// <inheritdoc cref="PostRevisionRepository.FindContentAsync"/>
    public Task<PostRevisionContent?> FindRevisionContentAsync(
        PostRevisionId revision,
        PostId post,
        CancellationToken cancellationToken) =>
        revisions.FindContentAsync(revision, post, cancellationToken);

    /// <inheritdoc cref="PostRedirectRepository.ForPostAsync"/>
    public Task<IReadOnlyList<PostRedirect>> RedirectsToAsync(PostId post, CancellationToken cancellationToken) =>
        redirects.ForPostAsync(post, cancellationToken);

    /// <summary>Stages a new redirect, saved when the attempt it was staged in commits.</summary>
    public void StageRedirect(PostRedirect redirect) => redirects.Add(redirect);

    /// <summary>Stages a redirect's removal, saved when the attempt it was staged in commits.</summary>
    public void StageRedirectRemoved(PostRedirect redirect) => redirects.Remove(redirect);
}
