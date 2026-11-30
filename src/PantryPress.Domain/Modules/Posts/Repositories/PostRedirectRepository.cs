using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// The addresses a site's posts were moved away from (POST-007; PP5.15), through the site filter, so another site's
/// redirect is no redirect here. A post's own redirects are read and written only while its lock is held - every publish of
/// it takes that lock first - so what a publish decided from them still holds when it commits.
/// </summary>
internal sealed class PostRedirectRepository(PantryPressDbContext db)
{
    /// <summary>The redirects that lead to <paramref name="post"/>, tracked, so a publish can take one away.</summary>
    public async Task<IReadOnlyList<PostRedirect>> ForPostAsync(PostId post, CancellationToken cancellationToken) =>
        await db.Set<PostRedirect>()
            .Where(r => r.PostId == post)
            .OrderBy(r => r.FromSlug)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Which of <paramref name="slugs"/> a redirect of the site's still leads from, whichever post it leads to, so an
    /// address derived from a title never lands a new post where an old one's readers are still being sent.
    /// </summary>
    public async Task<IReadOnlyList<string>> HeldFromSlugsAsync(
        IReadOnlyCollection<string> slugs,
        CancellationToken cancellationToken) =>
        await db.Set<PostRedirect>()
            .AsNoTracking()
            .Where(r => slugs.Contains(r.FromSlug))
            .Select(r => r.FromSlug)
            .Distinct()
            .ToListAsync(cancellationToken);

    public void Add(PostRedirect redirect) => db.Add(redirect);

    public void Remove(PostRedirect redirect) => db.Remove(redirect);
}
