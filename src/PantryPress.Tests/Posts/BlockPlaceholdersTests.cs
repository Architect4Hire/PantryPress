using PantryPress.Domain.Modules.Posts.Business;

namespace PantryPress.Tests.Posts;

// PP5.13 (content.md, SITE-012): a template placeholder is words in double square brackets, and nothing else is one.
public sealed class BlockPlaceholdersTests
{
    [Theory]
    [InlineData("[[your name]]")]
    [InlineData("Made by [[your name]].")]
    [InlineData("[[x]]")]
    [InlineData("[[[x]]]")]
    [InlineData("[[ ]]")]
    [InlineData("first [[]] then [[this]]")]
    [InlineData("[[a [[b]]")]
    public void Words_in_double_brackets_are_a_placeholder(string text) => Assert.True(BlockPlaceholders.Contains(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("No brackets at all.")]
    [InlineData("[[]]")]
    [InlineData("[single]")]
    [InlineData("[[not closed")]
    [InlineData("[[half closed]")]
    [InlineData("not opened]]")]
    [InlineData("[[a]b]]")]
    [InlineData("[ [spaced] ]")]
    public void Anything_else_is_not(string? text) => Assert.False(BlockPlaceholders.Contains(text));
}
