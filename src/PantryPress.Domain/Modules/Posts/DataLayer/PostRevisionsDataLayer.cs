using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;

namespace PantryPress.Domain.Modules.Posts.DataLayer;

/// <summary>
/// Composes the post and revision repositories for a post's draft history (ARCH-002; PP5.4): the reads the facade decides
/// by, the rows it stages, and the one transaction they run in. The reads a save decides by are made under the post's lock,
/// inside <see cref="RunLockedAsync"/>; history and comparison read without one. The words a post is filed under are read
/// only for the post a restore answers with (PP5.12).
/// </summary>
internal sealed class PostRevisionsDataLayer(
    PostRepository posts,
    PostRevisionRepository revisions,
    PostTermRepository terms,
    PostsUnitOfWork unitOfWork)
{
    /// <inheritdoc cref="PostsUnitOfWork.RunLockedAsync"/>
    public Task<T> RunLockedAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken) =>
        unitOfWork.RunLockedAsync(attempt, cancellationToken);

    /// <inheritdoc cref="PostRepository.FindLockedAsync"/>
    public Task<Post?> FindLockedAsync(PostId post, CancellationToken cancellationToken) =>
        posts.FindLockedAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRepository.FindAsync"/>
    public Task<Post?> FindAsync(PostId post, CancellationToken cancellationToken) =>
        posts.FindAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindLandedAsync"/>
    public Task<(int Number, DateTimeOffset CreatedAt)?> FindLandedAsync(
        PostRevisionId revision,
        PostId post,
        CancellationToken cancellationToken) =>
        revisions.FindLandedAsync(revision, post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindLatestNumberAsync"/>
    public Task<int?> FindLatestNumberAsync(PostId post, CancellationToken cancellationToken) =>
        revisions.FindLatestNumberAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindLatestAsync"/>
    public Task<PostRevisionHead?> FindLatestAsync(
        PostId post,
        PostRevisionKind kind,
        CancellationToken cancellationToken,
        int? below = null) =>
        revisions.FindLatestAsync(post, kind, cancellationToken, below);

    /// <inheritdoc cref="PostRepository.FindBylineAsync"/>
    public Task<PostByline?> FindBylineAsync(PostId post, CancellationToken cancellationToken) =>
        posts.FindBylineAsync(post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.FindContentAsync"/>
    public Task<PostRevisionContent?> FindContentAsync(PostRevisionId revision, PostId post, CancellationToken cancellationToken) =>
        revisions.FindContentAsync(revision, post, cancellationToken);

    /// <inheritdoc cref="PostRevisionRepository.ListAsync"/>
    public Task<IReadOnlyList<PostRevisionListed>> ListAsync(PostId post, int take, int? before, CancellationToken cancellationToken) =>
        revisions.ListAsync(post, take, before, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.FiledUnderAsync"/>
    public Task<IReadOnlyList<PostTermRef>> FiledUnderAsync(PostId post, PostTermKind kind, CancellationToken cancellationToken) =>
        terms.FiledUnderAsync(post, kind, cancellationToken);

    /// <summary>Stages the post's row as changed, so its version moves with the restore that changed it.</summary>
    public void StageChangedPost(Post post) => posts.StageChanged(post);

    /// <summary>Stages a new revision, saved when the attempt it was staged in commits.</summary>
    public void StageRevision(PostRevision revision) => revisions.Add(revision);
}
