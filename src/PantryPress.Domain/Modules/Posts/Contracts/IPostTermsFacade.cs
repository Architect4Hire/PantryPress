using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// A site's categories and tags as its members edit them (POST-004; PP5.5): list, create, rename, remove, and - for
/// categories - the starter set a new blog is offered. Works on the request's site, which the route's site policy entered
/// (tenancy.md rule 4): a category or tag of any other site is none here, one answer with an unknown id.
/// <para>
/// A slug is stable: it is settled when the word is created and a rename never moves it, so an archive's address does not
/// change under the readers who have it. Changing one on purpose is allowed and leaves no redirect behind yet (PP5.15).
/// </para>
/// <para>
/// Which posts are filed under a word is the post's save to write (PP5.6); nothing here changes a post. Removing a word
/// takes it off the posts that carried it and says how many, because a shelf is how a blog is arranged, not what it holds.
/// What readers see changes when page data is rebuilt (PP8).
/// </para>
/// </summary>
public interface IPostTermsFacade
{
    /// <summary>
    /// The site's categories or tags, by name, a page at a time. A word added or renamed while the list is being paged
    /// moves in it, so it may be missed or shown twice; nothing else moves.
    /// </summary>
    Task<Result<PostTermPage>> ListAsync(PostTermKind kind, ListPostTermsRequest request, CancellationToken cancellationToken);

    /// <summary>The category or tag, with the version to send back with the next change, or not found.</summary>
    Task<Result<PostTermDetail>> GetAsync(PostTermKind kind, PostTermId term, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a category or a tag. Its slug is the one sent, or one derived from the name; a slug the site already holds
    /// under that kind is <see cref="PostErrors.CategorySlugTaken"/> or <see cref="PostErrors.TagSlugTaken"/>, never a
    /// second word at a changed address. Otherwise a validation error.
    /// </summary>
    Task<Result<PostTermDetail>> CreateAsync(
        PostTermKind kind,
        CreatePostTermRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Changes a category's or tag's name, description, and - when one is sent - its slug, if it is still the version the
    /// caller read. A name sent without a slug never moves the slug. Otherwise not found, changed, slug taken, or a
    /// validation error; nothing is saved on any of them.
    /// </summary>
    Task<Result<PostTermDetail>> UpdateAsync(
        PostTermKind kind,
        PostTermId term,
        UpdatePostTermRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes the category or tag and takes it off every post that carried it, answering how many posts that was. Nothing
    /// else of a post changes. Unknown is not found.
    /// </summary>
    Task<Result<PostTermRemoved>> DeleteAsync(PostTermKind kind, PostTermId term, CancellationToken cancellationToken);

    /// <summary>
    /// The categories a new blog is offered (PP5.5): every course, cuisine, and diet a recipe can be filed under (PP4.1)
    /// and the four seasons, each with the address it would take and whether the site already holds it. The words are the
    /// platform's, the same for every site; only which of them a site holds is the site's.
    /// </summary>
    Task<Result<PostCategorySuggestions>> GetCategorySuggestionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Adds the suggested categories named by their slugs, skipping any the site already holds, so asking twice adds
    /// nothing the second time. A slug that is not one of the suggestions is a validation error, and nothing is added.
    /// </summary>
    Task<Result<PostCategoriesAdded>> AddSuggestedCategoriesAsync(
        AddSuggestedCategoriesRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Which page of a site's categories or tags to answer with.</summary>
/// <param name="Limit">How many at most, 1 to 100; none means 50.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the page before, as given; none for the first page.</param>
public sealed record ListPostTermsRequest(int? Limit, string? Cursor);

/// <summary>A new category or tag.</summary>
/// <param name="Name">Required: what the blogger calls it, up to 60 characters on one line, stored exactly as sent.</param>
/// <param name="Slug">
/// Its address: 1 to 100 lower-case ASCII letters, digits, and single hyphens. None to derive one from the name.
/// </param>
/// <param name="Description">The sentence or two its archive page opens with, up to 500 characters; none for none.</param>
public sealed record CreatePostTermRequest(string? Name, string? Slug, string? Description);

/// <summary>A change to a category or tag.</summary>
/// <param name="Version">Required: its version exactly as it was read.</param>
/// <param name="Name">Required: what the blogger calls it now. Changing it never moves the address.</param>
/// <param name="Slug">A new address, on purpose; none keeps the one it has.</param>
/// <param name="Description">Its archive's opening text; none clears it.</param>
public sealed record UpdatePostTermRequest(string? Version, string? Name, string? Slug, string? Description);

/// <summary>Which suggested categories to add.</summary>
/// <param name="Slugs">
/// Required: the slugs of the suggestions to add, 1 to 100 of them, each one the suggestion list gives and each once.
/// </param>
public sealed record AddSuggestedCategoriesRequest(IReadOnlyList<string?>? Slugs);

/// <summary>A page of a site's categories or tags.</summary>
/// <param name="Items">The words, by name.</param>
/// <param name="NextCursor">The cursor of the next page; none on the last.</param>
public sealed record PostTermPage(IReadOnlyList<PostTermDetail> Items, string? NextCursor);

/// <summary>One of a site's categories or tags.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Version">Its version, to send back unchanged with the next change.</param>
/// <param name="Kind">Whether it is a category or a tag.</param>
/// <param name="Name">What the blogger calls it, as written.</param>
/// <param name="Slug">Its address on the site.</param>
/// <param name="Description">Its archive's opening text; none when there is none.</param>
/// <param name="CreatedAt">When it was added (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record PostTermDetail(
    Guid Id,
    string Version,
    PostTermKind Kind,
    string Name,
    string Slug,
    string? Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>What removing a category or tag came to.</summary>
/// <param name="PostsAffected">How many of the site's posts it was taken off.</param>
public sealed record PostTermRemoved(int PostsAffected);

/// <summary>The categories a new blog is offered, in groups (PP5.5).</summary>
/// <param name="Groups">The groups, in the order a blogger is shown them.</param>
public sealed record PostCategorySuggestions(IReadOnlyList<PostCategorySuggestionGroup> Groups);

/// <summary>One group of suggested categories.</summary>
/// <param name="Group">Which group it is.</param>
/// <param name="Name">What the group is called, for display.</param>
/// <param name="Recommended">Whether a new blog is offered this whole group with its boxes already ticked.</param>
/// <param name="Items">The group's words, in the platform's own order.</param>
public sealed record PostCategorySuggestionGroup(
    PostCategoryGroup Group,
    string Name,
    bool Recommended,
    IReadOnlyList<PostCategorySuggestion> Items);

/// <summary>One suggested category.</summary>
/// <param name="Slug">The address it would take, which is also how it is asked for.</param>
/// <param name="Name">What it would be called.</param>
/// <param name="Held">Whether the site already holds a category at that address.</param>
public sealed record PostCategorySuggestion(string Slug, string Name, bool Held);

/// <summary>
/// Which group of the starter offer a suggested category comes from. Kebab-case wire names, a wire contract, never
/// renamed; each is named for the group, not the one word, because a group is what a blogger ticks.
/// </summary>
public enum PostCategoryGroup
{
    /// <summary>The courses a recipe can be filed under (PP4.1): breakfast, dessert, and the rest.</summary>
    Courses = 1,

    /// <summary>The cuisines a recipe can be filed under (PP4.1).</summary>
    Cuisines = 2,

    /// <summary>The diets a blogger can label a recipe with (PP4.1), which PantryPress never infers (RCP-006).</summary>
    Diets = 3,

    /// <summary>The seasons of the year, which are Posts' own list.</summary>
    Seasons = 4,
}

/// <summary>What adding suggested categories came to.</summary>
/// <param name="Added">The categories added, by name.</param>
/// <param name="AlreadyHeld">The slugs the site already held, which were left exactly as they were.</param>
public sealed record PostCategoriesAdded(IReadOnlyList<PostTermDetail> Added, IReadOnlyList<string> AlreadyHeld);
