using System.Text;
using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// A post, the working copy (PP5.3, PP5.4, PP5.6). Every read goes through the site filter, so a post of another site is
/// no post here.
/// </summary>
internal sealed class PostRepository(PantryPressDbContext db, ISiteContext siteContext)
{
    /// <summary>
    /// How a title is searched: case- and accent-insensitive, so "creme" finds "Crème". Named here rather than left to the
    /// server's default, so the same search finds the same posts on every server.
    /// </summary>
    private const string SearchCollation = "Latin1_General_100_CI_AI";

    /// <summary>The escape character of <see cref="ContainsPattern"/>.</summary>
    private const string LikeEscape = @"\";

    /// <summary>
    /// The post, tracked, with its row held under an update lock until the transaction ends, or null. Every writer of a
    /// post moves this row in the same transaction, so while the lock is held no edit can commit, and a snapshot taken
    /// after it is one whole post, never half of an edit. The raw query names the request's site as well as the id, so the
    /// lock is taken by a seek on the key, and the filter then applies over it as usual. An update lock alone is held to
    /// the transaction's end; no range lock is taken (no <c>HOLDLOCK</c>), because a miss would then lock the gap up to the
    /// next key - which can be another site's post - and stall that site's edits (PP4.4's audit).
    /// </summary>
    public async Task<Post?> FindLockedAsync(PostId id, CancellationToken cancellationToken)
    {
        var site = siteContext.Required.Value;
        var found = await db.Set<Post>()
            .FromSql($"SELECT * FROM [Posts] WITH (UPDLOCK, ROWLOCK) WHERE [SiteId] = {site} AND [Id] = {id.Value}")
            .ToListAsync(cancellationToken);
        return found.SingleOrDefault();
    }

    /// <summary>The post, untracked and unlocked, or null: enough to read its words or answer that it is not here.</summary>
    public Task<Post?> FindAsync(PostId id, CancellationToken cancellationToken) =>
        db.Set<Post>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    /// <summary>
    /// Whether another of the site's posts that is not deleted holds <paramref name="slug"/>: the site's own posts only, so
    /// the same address on another site is no clash, and a deleted post is none either, because deleting one releases its
    /// address (<c>UX_Posts_Slug</c> is filtered the same way). <paramref name="except"/> is the post being saved, which
    /// keeps its own address.
    /// </summary>
    public Task<bool> SlugHeldAsync(string slug, PostId? except, CancellationToken cancellationToken)
    {
        var held = db.Set<Post>().Where(p => p.Slug == slug && p.DeletedAt == null);
        if (except is { } own)
        {
            held = held.Where(p => p.Id != own);
        }

        return held.AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Which of <paramref name="slugs"/> the site already has a post at, so a derived address finds a free one in one read
    /// rather than one read per try.
    /// </summary>
    public async Task<IReadOnlyList<string>> HeldSlugsAsync(
        IReadOnlyCollection<string> slugs,
        CancellationToken cancellationToken) =>
        await db.Set<Post>()
            .AsNoTracking()
            .Where(p => slugs.Contains(p.Slug) && p.DeletedAt == null)
            .Select(p => p.Slug)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// A page of the site's posts, most recently saved first and then by id, after <paramref name="after"/> if one is
    /// given, each as much of a post as the list shows. The raw query names the request's site and the position, so the
    /// page is a seek on <c>IX_Posts_List</c> rather than a sort of every post; the filter then applies over it as usual,
    /// and the projection keeps the body out of the answer (the server prunes it from the inner query's columns).
    /// <para>
    /// <paramref name="onlyAuthor"/> narrows the page to the posts one account is the author of. It is how an Author's list
    /// holds their own posts alone (SITE-010), so it is a parameter of the read rather than part of the filter a cursor
    /// carries: nothing a client sends can widen it.
    /// </para>
    /// </summary>
    public Task<List<PostListed>> ListPageAsync(
        PostListFilter filter,
        AccountId? onlyAuthor,
        PostListPosition? after,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var deleted = filter.Deleted;
        var site = siteContext.Required.Value;
        var posts = after is { } position
            ? db.Set<Post>().FromSql($"""
                SELECT * FROM [Posts]
                WHERE [SiteId] = {site}
                  AND ([UpdatedAt] < {position.UpdatedAt}
                    OR ([UpdatedAt] = {position.UpdatedAt} AND [Id] < {position.Post.Value}))
                """)
            : db.Set<Post>();
        var query = posts
            .AsNoTracking()
            .Where(p => deleted ? p.DeletedAt != null : p.DeletedAt == null);
        if (filter.Status is { } status)
        {
            query = query.Where(p => p.Status == status);
        }

        if (filter.Review is { } review)
        {
            query = query.Where(p => p.ReviewState == review);
        }

        if (onlyAuthor is { } author)
        {
            query = query.Where(p => p.AuthorAccountId == author);
        }

        if (filter.Search is { } search)
        {
            var pattern = ContainsPattern(search);
            query = query.Where(p => EF.Functions.Like(EF.Functions.Collate(p.Title, SearchCollation), pattern, LikeEscape));
        }

        // Projected to the columns the list shows, so the body - which can be hundreds of kilobytes, and which the list
        // never carries - is never read from the server only to be dropped.
        return query
            .OrderByDescending(p => p.UpdatedAt)
            .ThenByDescending(p => p.Id)
            .Take(take)
            .Select(p => new PostListed(
                p.SiteId,
                p.Id,
                p.Title,
                p.Slug,
                p.Excerpt,
                p.AuthorAccountId,
                p.Status,
                p.ScheduledAt,
                p.FirstPublishedAt,
                p.UpdatedOn,
                p.DeletedAt,
                p.ReviewState,
                p.ReviewChangedAt,
                p.CreatedAt,
                p.UpdatedAt,
                p.Version))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Stages a new post, saved when the attempt it was staged in commits.</summary>
    public void Add(Post post) => db.Add(post);

    /// <summary>
    /// Which of <paramref name="posts"/> are live - published, or on their way - with what a photo's uses tell of each
    /// (PP6.6). The ids are one parameter, so the query is one text however many there are.
    /// </summary>
    public Task<List<LivePost>> LiveAsync(IReadOnlyCollection<PostId> posts, CancellationToken cancellationToken) =>
        db.Set<Post>()
            .AsNoTracking()
            .Where(p => EF.Parameter(posts).Contains(p.Id) && (p.Status == PostStatus.Published || p.Status == PostStatus.Publishing))
            .Select(p => new LivePost(p.Id, p.Title, p.AuthorAccountId, p.UpdatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Every post of the site, the trash included, that may name <paramref name="photo"/> (PP6.6): as either image, or with
    /// its id anywhere in the body's text - byte for byte, since the canonical body writes an id in lower case - which
    /// <see cref="PostPhotoUsePlaces"/> then reads to tell. No lock: a delete asks, and the post's lock before a photo's is
    /// PP6.7's. Matched in the body's text until PP6.7 keeps an index of uses, so it reads the site's bodies, which only a
    /// delete asks for.
    /// </summary>
    public Task<List<PostPhotoCandidate>> NamingPhotoAsync(MediaAssetId photo, CancellationToken cancellationToken)
    {
        // An id is hex digits and hyphens, so the pattern holds nothing LIKE reads as a wildcard.
        var pattern = "%" + photo.Value.ToString("D") + "%";
        return db.Set<Post>()
            .AsNoTracking()
            .Where(p => p.FeaturedImageId == photo
                || p.PinnableImageId == photo
                || EF.Functions.Like(EF.Functions.Collate(p.Body, PostPhotoUsePlaces.BinaryCollation), pattern))
            .Select(p => new PostPhotoCandidate(
                p.Id,
                p.Title,
                p.AuthorAccountId,
                p.Body,
                p.FeaturedImageId,
                p.PinnableImageId,
                p.DeletedAt,
                p.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Stages the post's row as changed, whether or not a column of it differs. Every save that writes anything of a post
    /// moves this row in the same transaction - the words, who it is by, and the words it is filed under are all guarded
    /// by its one version (recipes.md's rule, kept for posts) - so a save that only refiles a post still answers with a
    /// version its next save can be read by, and a revision never freezes half of an edit. The row keeps the site and
    /// version it was read with, so the stamp and the concurrency token still decide whether the save may touch it
    /// (tenancy.md rule 3).
    /// </summary>
    public void StageChanged(Post post) => db.Update(post);

    /// <summary>
    /// Whether the post is here, and who it is by: all a history list needs to decide who reaches it (SITE-010), without
    /// reading the body, which can be hundreds of kilobytes.
    /// </summary>
    public async Task<PostByline?> FindBylineAsync(PostId id, CancellationToken cancellationToken) =>
        await db.Set<Post>()
            .Where(p => p.Id == id)
            .Select(p => new PostByline(p.AuthorAccountId))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// A LIKE pattern that finds <paramref name="text"/> anywhere in a title, as typed: every LIKE wildcard in it
    /// (<c>%</c>, <c>_</c>, <c>[</c>) and the escape itself are escaped, so a search for <c>50%</c> or <c>[new]</c> finds
    /// exactly those characters. The same rule recipes' list uses (PP4.12a), held here because a module may not reach
    /// another's repositories.
    /// </summary>
    private static string ContainsPattern(string text)
    {
        var escaped = new StringBuilder(text.Length + 8).Append('%');
        foreach (var c in text)
        {
            if (c is '\\' or '%' or '_' or '[')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.Append('%').ToString();
    }
}
