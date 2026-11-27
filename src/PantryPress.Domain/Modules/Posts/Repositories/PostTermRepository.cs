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

    /// <summary>
    /// Which of <paramref name="ids"/> are words of this site of this kind, so a save can refuse the rest at their own
    /// place in the list it was sent (PP5.6). Through the site filter and with the kind named, so an id of another site, or
    /// of the other kind, simply is not in the answer.
    /// </summary>
    public async Task<IReadOnlySet<PostTermId>> HeldIdsAsync(
        PostTermKind kind,
        IReadOnlyCollection<PostTermId> ids,
        CancellationToken cancellationToken) =>
        (await db.Set<PostTerm>()
            .AsNoTracking()
            .Where(t => t.Kind == kind && ids.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken))
        .ToHashSet();

    /// <summary>
    /// The words <paramref name="post"/> is filed under, of one kind, in the blogger's order and then by id, each with its
    /// name and address so the editor has something to show. Joined on the site as well as the id, as the rows themselves
    /// are keyed (PP5.5), so no word of another site could be reached even if a row said so.
    /// </summary>
    public async Task<IReadOnlyList<PostTermRef>> FiledUnderAsync(
        PostId post,
        PostTermKind kind,
        CancellationToken cancellationToken) =>
        await db.Set<PostTermLink>()
            .AsNoTracking()
            .Where(l => l.PostId == post)
            .Join(
                db.Set<PostTerm>().Where(t => t.Kind == kind),
                l => new { l.SiteId, Id = l.PostTermId },
                t => new { t.SiteId, t.Id },
                (l, t) => new { l.Position, t.Id, t.Name, t.Slug })
            .OrderBy(r => r.Position)
            .ThenBy(r => r.Id)
            .Select(r => new PostTermRef(r.Id.Value, r.Name, r.Slug))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The filing rows of <paramref name="post"/>, tracked, so a save can change the ones that stay and remove the ones
    /// that go. Read under the post's lock, like everything else a save decides by.
    /// </summary>
    public async Task<IReadOnlyList<PostTermLink>> FilingAsync(PostId post, CancellationToken cancellationToken) =>
        await db.Set<PostTermLink>().Where(l => l.PostId == post).ToListAsync(cancellationToken);

    /// <summary>Stages a new filing row, saved when the attempt it was staged in commits.</summary>
    public void AddLink(PostTermLink link) => db.Add(link);

    /// <summary>Stages a filing row's removal: the post comes off that word, and nothing else of either changes.</summary>
    public void RemoveLink(PostTermLink link) => db.Remove(link);

    /// <summary>Stages a new word, saved when the save it was staged for commits.</summary>
    public void Add(PostTerm term) => db.Add(term);

    /// <summary>Stages the word's removal; the database takes it off the posts that carried it (<c>Cascade</c>).</summary>
    public void Remove(PostTerm term) => db.Remove(term);
}
