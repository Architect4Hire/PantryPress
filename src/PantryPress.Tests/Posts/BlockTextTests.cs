using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Recipes.Business;
using static PantryPress.Tests.Posts.BlockDocumentReaderTests;

namespace PantryPress.Tests.Posts;

// PP5.2: a post's text follows the rule a recipe's one-line text does (BlockText is RecipeText.IsWellFormed on one line,
// copied because a module may not reach another's Business). This holds the two to each other on every UTF-16 code unit,
// and pins the characters both keep on purpose.
public sealed class BlockTextTests
{
    [Fact]
    public void BlockText_agrees_with_RecipeText_on_one_line_for_every_code_unit()
    {
        var differ = new List<int>();
        for (var c = 0; c <= char.MaxValue; c++)
        {
            var text = "a" + (char)c + "b";
            if (BlockText.IsWellFormed(text) != RecipeText.IsWellFormed(text, multiline: false))
            {
                differ.Add(c);
            }
        }

        Assert.Empty(differ);
    }

    [Theory]
    [InlineData(0xD83C, 0xDF4E, true)]
    [InlineData(0xDF4E, 0xD83C, false)]
    [InlineData(0xD83C, 'a', false)]
    [InlineData('a', 0xDF4E, false)]
    public void Surrogate_pairs_are_kept_and_halves_refused_alike(int first, int second, bool kept)
    {
        var text = "x" + (char)first + (char)second;

        Assert.Equal(kept, BlockText.IsWellFormed(text));
        Assert.Equal(kept, RecipeText.IsWellFormed(text, multiline: false));
    }

    // Line and paragraph separators, a bidi override, a zero-width space, a byte-order mark, and the noncharacters are
    // not control characters, so a recipe keeps them, and a post does too; the renderer encodes text (PP7.3).
    [Theory]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x202E)]
    [InlineData(0x200B)]
    [InlineData(0xFEFF)]
    [InlineData(0xFFFE)]
    [InlineData(0xFFFF)]
    public void Characters_a_recipe_keeps_are_kept_in_text_and_descriptions(int codeUnit)
    {
        var text = "a" + (char)codeUnit + "b";

        Assert.Empty(Read(Doc(P(Run(text)))).Failures);
        Assert.Empty(Read(Doc(Image(alt: text))).Failures);
    }

    // A description holds half of a surrogate pair only as a JSON escape: BlockDocumentBindingTests refuses it there.
}
