using CsCheck;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Posts;

// PP5.5: the one shape a category's or a tag's address has, and the one way a name becomes one. A slug sent by a caller is
// only ever checked; a slug derived from a name folds accents on purpose, and never changes the name itself.
public sealed class PostTermSlugsTests
{
    [Theory]
    [InlineData("desserts")]
    [InlineData("a")]
    [InlineData("1")]
    [InlineData("gluten-free")]
    [InlineData("30-minute-dinners")]
    [InlineData("a-1-b-2")]
    public void An_address_of_lowercase_letters_digits_and_single_hyphens_is_well_formed(string slug) =>
        Assert.True(PostTermSlugs.IsWellFormed(slug));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Desserts")]          // upper case
    [InlineData("des serts")]         // a space
    [InlineData("des_serts")]         // an underscore
    [InlineData("des.serts")]         // a dot
    [InlineData("-desserts")]         // a hyphen at the start
    [InlineData("desserts-")]         // and at the end
    [InlineData("des--serts")]        // two together
    [InlineData("crème")]             // outside ASCII
    [InlineData("dessertś")]    // a combining accent
    [InlineData("ｄesserts")]          // a full-width look-alike
    [InlineData("desserts\t")]        // a control character
    public void Anything_else_is_not_an_address(string? slug) => Assert.False(PostTermSlugs.IsWellFormed(slug));

    [Fact]
    public void An_address_is_refused_one_character_past_the_ceiling()
    {
        Assert.True(PostTermSlugs.IsWellFormed(new string('a', PostTermLimits.MaxSlugLength)));
        Assert.False(PostTermSlugs.IsWellFormed(new string('a', PostTermLimits.MaxSlugLength + 1)));
    }

    [Theory]
    [InlineData("Desserts", "desserts")]
    [InlineData("Quick weeknight dinners", "quick-weeknight-dinners")]
    [InlineData("Crème brûlée", "creme-brulee")]
    [InlineData("Jalapeño poppers", "jalapeno-poppers")]
    [InlineData("Gluten-free", "gluten-free")]
    [InlineData("Salt & pepper", "salt-pepper")]
    [InlineData("30-minute dinners!", "30-minute-dinners")]
    [InlineData("  Spaces at both ends  ", "spaces-at-both-ends")]
    [InlineData("Two  spaces", "two-spaces")]
    [InlineData("Side dish / salad", "side-dish-salad")]
    [InlineData("Cajun and Creole", "cajun-and-creole")]
    [InlineData("🍎 Apple pie", "apple-pie")]
    [InlineData("２ cups", "cups")]
    [InlineData("<b>Bold</b>", "b-bold-b")]
    [InlineData("MAINS", "mains")]
    [InlineData("a", "a")]
    [InlineData("Dad's favourites", "dad-s-favourites")]
    [InlineData("1/2 batches", "1-2-batches")]
    public void A_name_becomes_the_address_a_blogger_expects(string name, string expected)
    {
        Assert.True(PostTermSlugs.TryDerive(name, out var slug));
        Assert.Equal(expected, slug);
    }

    // A name written in a script with no ASCII letters leaves nothing an address can hold. The blogger is asked for one
    // rather than given one nobody meant - and the name itself is never changed.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("デザート")]
    [InlineData("甜点")]
    [InlineData("Десерты")]
    [InlineData("🍰")]
    [InlineData(null)]
    public void A_name_with_nothing_an_address_can_hold_is_refused(string? name)
    {
        Assert.False(PostTermSlugs.TryDerive(name, out var slug));
        Assert.Empty(slug);
    }

    // Half of a surrogate pair is never normalized or stored: it is refused where it arrives, as the body's text is
    // (PP5.2).
    [Fact]
    public void Text_that_is_not_well_formed_utf16_is_refused_rather_than_repaired()
    {
        Assert.False(PostTermSlugs.TryDerive("Apple \ud83c pie", out _));
        Assert.False(PostTermSlugs.TryDerive("\udc00", out _));
    }

    [Fact]
    public void A_long_name_is_cut_at_a_hyphen_near_the_ceiling_and_never_ends_with_one()
    {
        var name = string.Join(' ', Enumerable.Repeat("dinner", 30));
        Assert.True(PostTermSlugs.TryDerive(name, out var slug));

        Assert.True(slug.Length <= PostTermLimits.MaxSlugLength);
        Assert.True(PostTermSlugs.IsWellFormed(slug));
        Assert.EndsWith("dinner", slug, StringComparison.Ordinal);

        // A single word longer than the ceiling is cut by it, since there is no hyphen to cut at.
        Assert.True(PostTermSlugs.TryDerive(new string('x', PostTermLimits.MaxSlugLength + 40), out var cut));
        Assert.Equal(new string('x', PostTermLimits.MaxSlugLength), cut);
    }

    // Either side of the window where a hyphen is near enough the ceiling to cut at: inside it the last whole word comes
    // off, outside it the ceiling decides and the cut is mid-word.
    [Theory]
    [InlineData(6, true)]    // a hyphen 6 characters from the ceiling: inside the window
    [InlineData(11, true)]   // the last character inside it
    [InlineData(12, true)]   // and its edge
    [InlineData(13, false)]  // one past it: the ceiling cuts mid-word
    [InlineData(40, false)]
    public void An_address_is_cut_at_a_hyphen_only_when_one_is_near_the_ceiling(int fromTheEnd, bool atTheHyphen)
    {
        // A name of one long word, a hyphen, and a tail, with the hyphen the given distance from the ceiling.
        var head = new string('a', PostTermLimits.MaxSlugLength - fromTheEnd);
        var name = head + " " + new string('b', fromTheEnd + 20);

        Assert.True(PostTermSlugs.TryDerive(name, out var slug));
        Assert.Equal(atTheHyphen ? head : (head + "-" + new string('b', fromTheEnd - 1)), slug);
        Assert.True(PostTermSlugs.IsWellFormed(slug));
    }

    // The blogger's own wording, in the shapes a careless store would bend (the recipe corpus): whatever comes out is an
    // address the table would take, or the name is refused outright - never something in between.
    [Fact]
    public void Every_word_of_the_wording_corpus_derives_an_address_or_is_refused()
    {
        foreach (var word in RecipeSchemaTests.Wording)
        {
            if (PostTermSlugs.TryDerive(word, out var slug))
            {
                Assert.True(PostTermSlugs.IsWellFormed(slug), word);
            }
            else
            {
                Assert.Empty(slug);
            }
        }
    }

    // Whatever text arrives, a derived address is one the shape check takes and the table would accept, and deriving it
    // twice gives the same answer.
    [Fact]
    public void A_derived_address_is_always_well_formed_and_deterministic()
    {
        Gen.String[Gen.Char[(char)0x20, (char)0x2FF], 0, 80].Sample(
            text =>
            {
                if (!PostTermSlugs.TryDerive(text, out var slug))
                {
                    return slug.Length == 0;
                }

                PostTermSlugs.TryDerive(text, out var again);
                return PostTermSlugs.IsWellFormed(slug) && string.Equals(slug, again, StringComparison.Ordinal);
            },
            iter: 10_000);
    }
}
