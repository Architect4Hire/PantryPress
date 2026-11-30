using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// Who a site's posts may be by (POST-004, SITE-010; PP5.19): the members a byline may name, for whoever may set one. Works
/// on the request's site, which the route's site policy entered (tenancy.md rule 4).
/// </summary>
public interface IPostAuthorsFacade
{
    /// <summary>
    /// For an Owner or Editor, the site's active members, a page at a time; for an Author, themself alone, whatever they
    /// ask for, since an Author never moves a byline. Suspended members are not offered, exactly as a save refuses them.
    /// </summary>
    Task<Result<PostAuthorPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostAuthorsQuery query,
        CancellationToken cancellationToken);
}

/// <summary>One page of the people a post may be by.</summary>
/// <param name="Limit">How many at most, 1 to 100; none means 50.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the page before, as given; none for the first page.</param>
public sealed record ListPostAuthorsQuery(int? Limit, string? Cursor);

/// <summary>Someone a post may be by: who they are to a byline, and nothing else about them.</summary>
/// <param name="Id">Their id, which a post's <c>authorId</c> names.</param>
/// <param name="Name">What they are called on what they write; null while they have not said.</param>
public sealed record PostAuthor(Guid Id, string? Name);

/// <summary>A page of the people a post may be by; <paramref name="NextCursor"/> is null on the last.</summary>
public sealed record PostAuthorPage(IReadOnlyList<PostAuthor> Items, string? NextCursor);
