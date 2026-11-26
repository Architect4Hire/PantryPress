using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// A site's categories and tags (PP5.5). Every read goes through the site filter, so a word of another site is no word
/// here, and every read names the kind as well as the id, so a tag's id never answers about a category. One word is one
/// row, so a change needs no lock to be whole: its row version is the last word on two edits at once, and the unique
/// slug index on two words racing for one address.
/// </summary>
internal sealed class PostTermRepository(PantryPressDbContext db, ISiteContext siteContext)
{
    /// <summary>The word, untracked, or null: enough to answer with it or say it is not here.</summary>
    public Task<PostTerm?> FindAsync(PostTermKind kind, PostTermId id, CancellationToken cancellationToken) =>
        db.Set<PostTerm>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.Kind == kind, cancellationToken);

    /// <summary>The word, tracked, so a change or a removal staged on it is saved with its version as the token.</summary>
    public Task<PostTerm?> FindTrackedAsync(PostTermKind kind, PostTermId id, CancellationToken cancellationToken) =>
        db.Set<PostTerm>().SingleOrDefaultAsync(t => t.Id == id && t.Kind == kind, cancellationToken);

    /// <summary>
    /// Whether another word of this kind holds <paramref name="slug"/>: the site's own words only, so the same address on
    /// another site is no clash. <paramref name="except"/> is the word being changed, which may keep its own address.
    /// </summary>
    public Task<bool> SlugHeldAsync(
        PostTermKind kind,
        string slug,
        PostTermId? except,
        CancellationToken cancellationToken)
    {
        var held = db.Set<PostTerm>().Where(t => t.Kind == kind && t.Slug == slug);
        if (except is { } own)
        {
            held = held.Where(t => t.Id != own);
        }

        return held.AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Which of <paramref name="slugs"/> this site already has a word of this kind at, for the starter offer and for
    /// adding from it.
    /// </summary>
    public async Task<IReadOnlyList<string>> HeldSlugsAsync(
        PostTermKind kind,
        IReadOnlyCollection<string> slugs,
        CancellationToken cancellationToken) =>
        await db.Set<PostTerm>()
            .AsNoTracking()
            .Where(t => t.Kind == kind && slugs.Contains(t.Slug))
            .Select(t => t.Slug)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// A page of the site's words of one kind, by name and then id, after <paramref name="after"/> if one is given. The
    /// raw query names the request's site, the kind, and the position, so the page is a seek on
    /// <c>IX_PostTerms_Kind_Name</c> rather than a sort of every word; the filter then applies over it as usual. Names
    /// compare under the column's own collation, which the index is built in, so the order a page continues from is the
    /// order it was read in whatever the server's default collation is.
    /// </summary>
    public Task<List<PostTerm>> ListPageAsync(
        PostTermKind kind,
        PostTermPosition? after,
        int take,
        CancellationToken cancellationToken)
    {
        var site = siteContext.Required.Value;
        var terms = after is { } position
            ? db.Set<PostTerm>().FromSql($"""
                SELECT * FROM [PostTerms]
                WHERE [SiteId] = {site} AND [Kind] = {(int)kind}
                  AND ([Name] > {position.Name}
                    OR ([Name] = {position.Name} AND [Id] > {position.Term.Value}))
                """)
            : db.Set<PostTerm>().Where(t => t.Kind == kind);
        return terms
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .ThenBy(t => t.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// How many of the site's posts are filed under this word, so a removal can say what it comes off. Counted through the
    /// join's own index, and through the site filter like every read here.
    /// </summary>
    public Task<int> CountPostsAsync(PostTermId id, CancellationToken cancellationToken) =>
        db.Set<PostTermLink>().CountAsync(l => l.PostTermId == id, cancellationToken);

    /// <summary>Stages a new word, saved when the save it was staged for commits.</summary>
    public void Add(PostTerm term) => db.Add(term);

    /// <summary>Stages the word's removal; the database takes it off the posts that carried it (<c>Cascade</c>).</summary>
    public void Remove(PostTerm term) => db.Remove(term);
}
