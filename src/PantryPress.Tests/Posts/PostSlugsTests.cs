using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.6 (POST-007): the address a post takes. The shape is what checks for ASCII, so no look-alike letter is ever folded
// into a real one; a derived address counts up until a free one is found, because nobody chose it; and the words the
// blog's own pages answer on are never a post's.
public sealed class PostSlugsTests
{
    [Theory]
    [InlineData("lemon-tart")]
    [InlineData("a")]
    [InlineData("100-ways-with-rhubarb")]
    [InlineData("5")]
    public void An_address_of_letters_digits_and_single_hyphens_is_well_formed(string slug) =>
        Assert.True(PostSlugs.IsWellFormed(slug));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-lemon")]
    [InlineData("lemon-")]
    [InlineData("lemon--tart")]
    [InlineData("Lemon-tart")]
    [InlineData("lemon tart")]
    [InlineData("lemon_tart")]
    [InlineData("lemon/tart")]
    [InlineData("lemon.tart")]
    [InlineData("lémon")]
    [InlineData("ｌemon")]
    [InlineData("lemonı")]
    [InlineData("xn--lemon")]
    public void Anything_else_is_not_an_address(string? slug) => Assert.False(PostSlugs.IsWellFormed(slug));

    // The ceiling is the column's, so a slug past it is refused rather than cut by the server.
    [Fact]
    public void An_address_is_refused_past_the_column()
    {
        Assert.True(PostSlugs.IsWellFormed(new string('a', PostLimits.MaxSlugLength)));
        Assert.False(PostSlugs.IsWellFormed(new string('a', PostLimits.MaxSlugLength + 1)));
    }

    [Theory]
    [InlineData("Lemon tart", "lemon-tart")]
    [InlineData("Crème brûlée", "creme-brulee")]
    [InlineData("  Lemon   tart  ", "lemon-tart")]
    [InlineData("100% rye", "100-rye")]
    [InlineData("Mum's apple pie!", "mum-s-apple-pie")]
    [InlineData("Ten/Twenty", "ten-twenty")]
    public void A_title_becomes_the_address_it_reads_as(string title, string expected)
    {
        Assert.True(PostSlugs.TryDerive(title, out var slug));
        Assert.Equal(expected, slug);
    }

    [Theory]
    [InlineData("デザート")]
    [InlineData("!!!")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData(null)]
    public void A_title_with_nothing_an_address_can_hold_asks_for_one(string? title)
    {
        Assert.False(PostSlugs.TryDerive(title, out var slug));
        Assert.Empty(slug);
    }

    // Half a surrogate pair is never stored, so it is never derived from either.
    [Fact]
    public void A_title_that_is_not_well_formed_text_derives_nothing() =>
        Assert.False(PostSlugs.TryDerive("Lemon \ud83c tart", out _));

    [Fact]
    public void A_long_title_is_cut_to_the_column_at_a_word()
    {
        var title = string.Join(' ', Enumerable.Repeat("rhubarb", 30));

        Assert.True(PostSlugs.TryDerive(title, out var slug));
        Assert.True(PostSlugs.IsWellFormed(slug));
        Assert.True(slug.Length <= PostLimits.MaxSlugLength);
        Assert.EndsWith("rhubarb", slug, StringComparison.Ordinal);
    }

    // The derived address first, then the same counted up: deterministic, so a save that lands on the second of them is
    // not a different save on a retry.
    [Fact]
    public void The_addresses_tried_for_a_derived_one_count_up_from_it()
    {
        var candidates = PostSlugs.Candidates("lemon-tart").ToList();

        Assert.Equal(PostSlugs.MaxDerivedAttempts, candidates.Count);
        Assert.Equal(["lemon-tart", "lemon-tart-2", "lemon-tart-3"], candidates.Take(3));
        Assert.Equal("lemon-tart-100", candidates[^1]);
        Assert.Equal(candidates, PostSlugs.Candidates("lemon-tart"));
        Assert.All(candidates, candidate => Assert.True(PostSlugs.IsWellFormed(candidate)));
        Assert.Equal(candidates.Count, candidates.Distinct(StringComparer.Ordinal).Count());
    }

    // A derived address at the column's length still has room for what is counted onto it, because the front is cut back.
    [Fact]
    public void Counting_up_a_full_length_address_cuts_the_front_not_the_ceiling()
    {
        var full = new string('a', PostLimits.MaxSlugLength);

        var candidates = PostSlugs.Candidates(full).ToList();

        Assert.All(candidates, candidate => Assert.True(candidate.Length <= PostLimits.MaxSlugLength));
        Assert.All(candidates, candidate => Assert.True(PostSlugs.IsWellFormed(candidate)));
        Assert.Equal(full, candidates[0]);
        Assert.EndsWith("-2", candidates[1], StringComparison.Ordinal);
    }

    // A front cut back to a hyphen would leave one where the two meet, so it comes off first.
    [Fact]
    public void Counting_up_never_leaves_a_hyphen_where_the_two_meet()
    {
        var derived = new string('a', PostLimits.MaxSlugLength - 2) + "-b";

        var second = PostSlugs.Candidates(derived).ElementAt(1);

        Assert.True(PostSlugs.IsWellFormed(second));
        Assert.Equal(new string('a', PostLimits.MaxSlugLength - 2) + "-2", second);
    }

    [Fact]
    public void The_words_the_blogs_own_pages_answer_on_are_never_a_posts()
    {
        Assert.True(PostSlugs.IsReserved("category"));
        Assert.True(PostSlugs.IsReserved("tag"));
        Assert.True(PostSlugs.IsReserved("feed"));
        Assert.True(PostSlugs.IsReserved("sitemap"));
        Assert.True(PostSlugs.IsReserved("search"));
        Assert.True(PostSlugs.IsReserved("page"));
        Assert.False(PostSlugs.IsReserved("lemon-tart"));
        Assert.False(PostSlugs.IsReserved("categories-i-love"));
    }

    // Every reserved word is itself an address a post could otherwise have taken, or reserving it would protect nothing;
    // and the list is pinned, so adding or dropping one is a decision with a version behind it.
    [Fact]
    public void Every_reserved_word_is_an_address_and_the_list_is_pinned()
    {
        Assert.Equal(1, ReservedPostSlugs.Version);
        Assert.Equal(27, ReservedPostSlugs.All.Count);
        Assert.All(ReservedPostSlugs.All, word => Assert.True(PostSlugs.IsWellFormed(word), word));
        Assert.All(ReservedPostSlugs.All, word => Assert.Equal(word.ToLowerInvariant(), word));
    }

    // A derived address that lands on one of the blog's own words is counted past it rather than refused: the blogger
    // typed a title, not an address.
    [Fact]
    public void A_derived_address_is_counted_past_the_blogs_own_words()
    {
        Assert.True(PostSlugs.TryDerive("Search", out var derived));
        Assert.Equal("search", derived);

        var candidates = PostSlugs.Candidates(derived).ToList();

        Assert.DoesNotContain("search", candidates);
        Assert.Equal("search-2", candidates[0]);
    }
}
