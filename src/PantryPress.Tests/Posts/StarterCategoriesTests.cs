using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.5: the categories a new blog is offered. The words are the recipe vocabulary's own (PP4.1) and Posts' seasons, never
// a copy, so a word corrected in the vocabulary is corrected in the offer with it. Nothing is created by being offered.
public sealed class StarterCategoriesTests
{
    private static readonly RecipeVocabulary Vocabulary = RecipeDetails.Vocabulary;

    private static readonly IReadOnlySet<string> NothingHeld = new HashSet<string>(StringComparer.Ordinal);

    [Fact]
    public void The_offer_is_courses_cuisines_diets_and_seasons_in_that_order()
    {
        var groups = StarterCategories.Offer(Vocabulary, NothingHeld);

        Assert.Equal(
            [PostCategoryGroup.Courses, PostCategoryGroup.Cuisines, PostCategoryGroup.Diets, PostCategoryGroup.Seasons],
            groups.Select(g => g.Group));
        Assert.Equal(
            [StarterCategories.CoursesName, StarterCategories.CuisinesName, StarterCategories.DietsName, StarterCategories.SeasonsName],
            groups.Select(g => g.Name));
    }

    // An allergen is a warning on a recipe (RCP-006), not a shelf to browse, so the vocabulary's allergens are left out -
    // and the test names one by name, so adding them later has to be deliberate.
    [Fact]
    public void Allergens_are_not_offered()
    {
        var offered = StarterCategories.Words(Vocabulary).Select(w => w.Slug).ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("peanuts", offered);
        Assert.All(Allergens.All, allergen => Assert.DoesNotContain(allergen.Code, offered));
    }

    // Each word is the vocabulary's code and name exactly: the offer copies nothing, so nothing can drift.
    [Fact]
    public void Every_course_cuisine_and_diet_is_offered_by_its_own_code_and_name()
    {
        var groups = StarterCategories.Offer(Vocabulary, NothingHeld).ToDictionary(g => g.Group);

        Assert.Equal(
            Courses.All.Select(c => (c.Code, c.Name)),
            groups[PostCategoryGroup.Courses].Items.Select(i => (i.Slug, i.Name)));
        Assert.Equal(
            Cuisines.All.Select(c => (c.Code, c.Name)),
            groups[PostCategoryGroup.Cuisines].Items.Select(i => (i.Slug, i.Name)));
        Assert.Equal(
            Diets.All.Select(d => (d.Code, d.Name)),
            groups[PostCategoryGroup.Diets].Items.Select(i => (i.Slug, i.Name)));
        Assert.Equal(
            Seasons.All.Select(s => (s.Code, s.Name)),
            groups[PostCategoryGroup.Seasons].Items.Select(i => (i.Slug, i.Name)));
    }

    // The courses and the seasons are offered with their boxes ticked; the cuisines and diets are offered unticked,
    // because a blog with an empty shelf for each of the world's cuisines reads as a blog with nothing on it.
    [Fact]
    public void The_courses_and_the_seasons_are_the_recommended_groups()
    {
        var groups = StarterCategories.Offer(Vocabulary, NothingHeld).ToDictionary(g => g.Group, g => g.Recommended);

        Assert.True(groups[PostCategoryGroup.Courses]);
        Assert.True(groups[PostCategoryGroup.Seasons]);
        Assert.False(groups[PostCategoryGroup.Cuisines]);
        Assert.False(groups[PostCategoryGroup.Diets]);
        Assert.Equal(
            new[] { PostCategoryGroup.Courses, PostCategoryGroup.Seasons }.Order(),
            StarterCategories.Recommended.Order());
    }

    [Fact]
    public void Held_marks_only_the_addresses_the_site_already_has()
    {
        var held = new HashSet<string>(["dessert", "winter"], StringComparer.Ordinal);

        var offered = StarterCategories.Offer(Vocabulary, held).SelectMany(g => g.Items).ToList();

        Assert.Equal(["dessert", "winter"], offered.Where(i => i.Held).Select(i => i.Slug).Order(StringComparer.Ordinal));
        Assert.All(offered.Where(i => !i.Held), i => Assert.DoesNotContain(i.Slug, held));
    }

    // Every offered address is one a category may hold, and no address is offered twice, so nothing in the offer could be
    // refused by the table or shown as two words at one address.
    [Fact]
    public void Every_offered_address_is_a_well_formed_one_and_offered_once()
    {
        var words = StarterCategories.Words(Vocabulary);

        Assert.All(words, word => Assert.True(PostTermSlugs.IsWellFormed(word.Slug), word.Slug));
        Assert.All(words, word => Assert.InRange(word.Name.Length, 1, PostTermLimits.MaxNameLength));
        Assert.Equal(words.Count, words.Select(w => w.Slug).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Courses.All.Count + Cuisines.All.Count + Diets.All.Count + Seasons.All.Count, words.Count);
    }

    // A word the vocabulary could not express as an address, or whose name is too long for a category, is left out rather
    // than offered and then refused by the table.
    [Fact]
    public void A_word_that_could_not_be_a_category_is_left_out()
    {
        var bent = new RecipeVocabulary(
            [new RecipeVocabularyWord("Dessert", "Dessert"), new RecipeVocabularyWord("dessert", "Dessert")],
            [new RecipeVocabularyWord("italian", new string('x', PostTermLimits.MaxNameLength + 1))],
            [],
            []);

        var words = StarterCategories.Words(bent);

        Assert.Equal(["dessert", "spring", "summer", "fall", "winter"], words.Select(w => w.Slug));
    }

    // A slug two groups would offer is one word, the first group's, so the offer shows one address once.
    [Fact]
    public void An_address_two_groups_would_offer_belongs_to_the_first()
    {
        var shared = new RecipeVocabulary(
            [new RecipeVocabularyWord("summer", "Summer dinners")],
            [new RecipeVocabularyWord("summer", "Summer")],
            [],
            []);

        var groups = StarterCategories.Offer(shared, NothingHeld);

        Assert.Equal(
            [PostCategoryGroup.Courses, PostCategoryGroup.Seasons],
            groups.Select(g => g.Group));
        Assert.Equal(("summer", "Summer dinners"), (groups[0].Items[0].Slug, groups[0].Items[0].Name));
        Assert.DoesNotContain("summer", groups[1].Items.Select(i => i.Slug));
    }

    // A blogger must be able to tick everything the offer shows in one request, so the cap can never sit below it: a
    // vocabulary that grew past the cap would break the "add these" flow with no other sign.
    [Fact]
    public void The_whole_offer_fits_in_one_request()
    {
        Assert.InRange(StarterCategories.Words(Vocabulary).Count, 1, PostTermLimits.MaxSuggestionsAtOnce);
    }

    [Fact]
    public void The_seasons_are_the_four_of_a_year_in_order()
    {
        Assert.Equal(["spring", "summer", "fall", "winter"], Seasons.All.Select(s => s.Code));
        Assert.Equal(["Spring", "Summer", "Fall", "Winter"], Seasons.All.Select(s => s.Name));
        Assert.Equal(1, Seasons.Version);
    }
}
