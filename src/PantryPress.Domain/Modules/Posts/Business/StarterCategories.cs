using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The categories a new blog is offered (PP5.5): the courses, cuisines, and diets a recipe can be filed under (PP4.1)
/// and the four <see cref="Seasons"/>. Pure, and the words are never copied here - the recipe vocabulary arrives as the
/// Recipes module's own contract, so a word corrected there is corrected in this offer with it, and a category's address
/// is that vocabulary's stable code.
/// <para>
/// Nothing is created by being offered. A suggestion becomes a category only when the blogger adds it, and from then on it
/// is the site's own word: renaming or removing it changes nothing here, and this list never changes a word a site holds.
/// Allergens are left out on purpose: an allergen is a warning on a recipe (RCP-006), not a shelf to browse.
/// </para>
/// </summary>
public static class StarterCategories
{
    /// <summary>
    /// What each group is called, in the order a blogger is shown them: how they would pick, not what the words are, so
    /// the offer reads as a question ("By course") rather than as a list of tables.
    /// </summary>
    public const string CoursesName = "By course";
    public const string CuisinesName = "By cuisine";
    public const string DietsName = "By diet";
    public const string SeasonsName = "By season";

    /// <summary>
    /// The groups a new blog is offered with their boxes already ticked: the courses a blog is usually arranged on, and
    /// the seasons. Cuisines and diets are offered the same way but left unticked, because a blog with an empty shelf for
    /// each of the world's cuisines reads as a blog with nothing on it.
    /// </summary>
    public static IReadOnlySet<PostCategoryGroup> Recommended { get; } =
        new HashSet<PostCategoryGroup> { PostCategoryGroup.Courses, PostCategoryGroup.Seasons };

    /// <summary>
    /// The offer, group by group, with <paramref name="held"/> marking the addresses the site already has a category at.
    /// A word whose code is not an address a category may hold, and a code a group before it already offered, are left
    /// out, so the offer never shows one address twice or one that could not be added.
    /// </summary>
    public static IReadOnlyList<PostCategorySuggestionGroup> Offer(RecipeVocabulary vocabulary, IReadOnlySet<string> held)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        ArgumentNullException.ThrowIfNull(held);
        return
        [
            .. Words(vocabulary).GroupBy(w => w.Group).Select(group => new PostCategorySuggestionGroup(
                group.Key,
                Name(group.Key),
                Recommended.Contains(group.Key),
                [.. group.Select(w => new PostCategorySuggestion(w.Slug, w.Name, held.Contains(w.Slug)))])),
        ];
    }

    /// <summary>
    /// Every word in the offer, in its order, each with the group it came from: what the offer is built from, and what an
    /// add is checked against. A slug offered by two groups is one word here, the first group's.
    /// </summary>
    public static IReadOnlyList<StarterCategoryWord> Words(RecipeVocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return
        [
            .. From(PostCategoryGroup.Courses, vocabulary.Courses)
                .Concat(From(PostCategoryGroup.Cuisines, vocabulary.Cuisines))
                .Concat(From(PostCategoryGroup.Diets, vocabulary.Diets))
                .Concat(Seasons.All.Select(s => new StarterCategoryWord(PostCategoryGroup.Seasons, s.Code, s.Name)))
                .Where(w => PostTermSlugs.IsWellFormed(w.Slug)
                    && w.Name.Length is > 0 and <= PostTermLimits.MaxNameLength
                    && seen.Add(w.Slug)),
        ];
    }

    private static IEnumerable<StarterCategoryWord> From(
        PostCategoryGroup group,
        IReadOnlyList<RecipeVocabularyWord>? words) =>
        (words ?? []).Select(w => new StarterCategoryWord(group, w.Code, w.Name));

    private static string Name(PostCategoryGroup group) => group switch
    {
        PostCategoryGroup.Courses => CoursesName,
        PostCategoryGroup.Cuisines => CuisinesName,
        PostCategoryGroup.Diets => DietsName,
        PostCategoryGroup.Seasons => SeasonsName,
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "The offer has no name for that group."),
    };
}

/// <summary>One word in the starter offer: where it came from, the address it would take, and what it would be called.</summary>
public sealed record StarterCategoryWord(PostCategoryGroup Group, string Slug, string Name);
