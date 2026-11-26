using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Repositories;

namespace PantryPress.Domain.Modules.Posts.DataLayer;

/// <summary>
/// Composes the term repository and the module's unit of work for a site's categories and tags (ARCH-002; PP5.5): the
/// reads the facade decides by, the rows it stages, and the save that has the database's last word on an address two
/// words race for.
/// </summary>
internal sealed class PostTermsDataLayer(PostTermRepository terms, PostsUnitOfWork unitOfWork)
{
    /// <inheritdoc cref="PostTermRepository.FindAsync"/>
    public Task<PostTerm?> FindAsync(PostTermKind kind, PostTermId term, CancellationToken cancellationToken) =>
        terms.FindAsync(kind, term, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.FindTrackedAsync"/>
    public Task<PostTerm?> FindTrackedAsync(PostTermKind kind, PostTermId term, CancellationToken cancellationToken) =>
        terms.FindTrackedAsync(kind, term, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.SlugHeldAsync"/>
    public Task<bool> SlugHeldAsync(PostTermKind kind, string slug, PostTermId? except, CancellationToken cancellationToken) =>
        terms.SlugHeldAsync(kind, slug, except, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.HeldSlugsAsync"/>
    public Task<IReadOnlyList<string>> HeldSlugsAsync(
        PostTermKind kind,
        IReadOnlyCollection<string> slugs,
        CancellationToken cancellationToken) =>
        terms.HeldSlugsAsync(kind, slugs, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.ListPageAsync"/>
    public async Task<IReadOnlyList<PostTerm>> ListAsync(
        PostTermKind kind,
        PostTermPosition? after,
        int take,
        CancellationToken cancellationToken) =>
        await terms.ListPageAsync(kind, after, take, cancellationToken);

    /// <inheritdoc cref="PostTermRepository.CountPostsAsync"/>
    public Task<int> CountPostsAsync(PostTermId term, CancellationToken cancellationToken) =>
        terms.CountPostsAsync(term, cancellationToken);

    /// <summary>Stages a new word, saved by <see cref="SaveNewAsync"/>.</summary>
    public void StageNew(PostTerm term) => terms.Add(term);

    /// <summary>Stages the word's removal, saved by <see cref="SaveChangeAsync"/>.</summary>
    public void StageRemoved(PostTerm term) => terms.Remove(term);

    /// <inheritdoc cref="PostsUnitOfWork.SaveNewTermsAsync"/>
    public Task<PostTermSaveOutcome> SaveNewAsync(
        PostTermKind kind,
        IReadOnlyCollection<PostTerm> staged,
        CancellationToken cancellationToken) =>
        unitOfWork.SaveNewTermsAsync(kind, staged, cancellationToken);

    /// <inheritdoc cref="PostsUnitOfWork.SaveTermChangeAsync"/>
    public Task<PostTermSaveOutcome> SaveChangeAsync(
        PostTermKind kind,
        PostTerm term,
        bool removal,
        CancellationToken cancellationToken) =>
        unitOfWork.SaveTermChangeAsync(kind, term, removal, cancellationToken);
}
