using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.6: the post list's filter and its cursor. A cursor names a position in the list it came from and nothing else - not
// a site, and not who may read it - so it is bound to its filter and to no more than that.
public sealed class PostListCursorTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_cursor_reads_back_the_position_it_was_written_for()
    {
        var position = new PostListPosition(At, new PostId(Guid.NewGuid()));

        var cursor = PostListCursor.After(position, PostListFilter.All);

        Assert.True(PostListCursor.TryRead(cursor, PostListFilter.All, out var read));
        Assert.Equal(position, read);
    }

    [Fact]
    public void A_cursor_is_the_same_bytes_every_time()
    {
        var position = new PostListPosition(At, new PostId(Guid.Parse("11111111-2222-3333-4444-555555555555")));

        Assert.Equal(
            PostListCursor.After(position, PostListFilter.All),
            PostListCursor.After(position, PostListFilter.All));
    }

    // Each part of the filter tells one list from another, so a page never continues a different one.
    [Theory]
    [InlineData(true, null, false, null)]
    [InlineData(false, PostStatus.Published, false, null)]
    [InlineData(false, PostStatus.Draft, false, null)]
    [InlineData(false, null, true, null)]
    [InlineData(false, null, false, "lemon")]
    public void A_cursor_of_one_list_is_not_a_cursor_of_another(bool deleted, PostStatus? status, bool mine, string? search)
    {
        var other = PostListFilter.From(new ListPostsQuery(null, null, deleted, status, mine, search));
        var cursor = PostListCursor.After(new PostListPosition(At, new PostId(Guid.NewGuid())), PostListFilter.All);

        Assert.False(PostListCursor.TryRead(cursor, other, out _));
        Assert.NotEqual(PostListFilter.All.Fingerprint(), other.Fingerprint());
    }

    // The search is compared as sent, case included, so a cursor asks for the same spelling.
    [Fact]
    public void A_search_in_another_spelling_is_another_list()
    {
        var lower = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, "lemon"));
        var upper = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, "Lemon"));

        Assert.NotEqual(lower.Fingerprint(), upper.Fingerprint());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-cursor")]
    [InlineData("AAAA")]
    [InlineData("!!!!!!!!")]
    public void Anything_this_server_did_not_write_is_not_a_cursor(string? cursor) =>
        Assert.False(PostListCursor.TryRead(cursor, PostListFilter.All, out _));

    // Base64 of the right length but not in the one spelling this writes is not a cursor either.
    [Fact]
    public void A_cursor_in_another_spelling_is_not_one()
    {
        var cursor = PostListCursor.After(new PostListPosition(At, new PostId(Guid.NewGuid())), PostListFilter.All);

        Assert.False(PostListCursor.TryRead(cursor + "=", PostListFilter.All, out _));
        Assert.False(PostListCursor.TryRead(cursor[..^1], PostListFilter.All, out _));
    }

    [Fact]
    public void A_search_is_trimmed_and_nothing_is_no_search()
    {
        Assert.Equal("lemon", PostListFilter.NormalizeSearch("  lemon  "));
        Assert.Null(PostListFilter.NormalizeSearch("   "));
        Assert.Null(PostListFilter.NormalizeSearch(""));
        Assert.Null(PostListFilter.NormalizeSearch(null));
        Assert.Null(PostListFilter.From(new ListPostsQuery(null, null, null, null, null, "  ")).Search);
    }

    [Fact]
    public void A_query_that_asks_for_nothing_is_the_unnarrowed_list()
    {
        var filter = PostListFilter.From(new ListPostsQuery(null, null, null, null, null, null));

        Assert.Equal(
            (false, (PostStatus?)null, false, null),
            (filter.Deleted, filter.Status, filter.Mine, filter.Search));
        Assert.Equal(PostListFilter.All.Fingerprint(), filter.Fingerprint());
    }

    [Fact]
    public void The_page_sizes_are_the_contracts()
    {
        Assert.Equal(PostLimits.DefaultPostPageSize, PostListCursor.DefaultLimit);
        Assert.Equal(PostLimits.MaxPostPageSize, PostListCursor.MaxLimit);
        Assert.Equal(100, PostListCursor.MaxLimit);
    }
}
