using System.Buffers.Text;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Tests.Posts;

// PP5.19: the cursor of the people a post may be by, and what a page may ask for.
public sealed class PostAuthorCursorTests
{
    private static readonly AccountId Someone = new(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    [Fact]
    public void A_cursor_reads_back_as_the_position_it_was_made_from()
    {
        Assert.True(PostAuthorCursor.TryRead(PostAuthorCursor.After(Someone), out var read));
        Assert.Equal(Someone, read);
    }

    // It carries the id and not one byte more: above all not the day somebody joined, which the member list's does.
    [Fact]
    public void A_cursor_carries_the_id_alone() =>
        Assert.Equal(Someone.Value.ToByteArray(), Base64Url.DecodeFromChars(PostAuthorCursor.After(Someone)));

    public static TheoryData<string?> NotCursors => new()
    {
        (string?)null,
        string.Empty,
        "cGll",
        "!!!",
        Someone.ToString(),
        Someone.Value.ToString("N"),
        PostAuthorCursor.After(Someone) + "==",
        PostAuthorCursor.After(Someone) + " ",
        " " + PostAuthorCursor.After(Someone),

        // The last character's spare bits set: the same sixteen bytes, in a spelling this never writes.
        PostAuthorCursor.After(Someone)[..^1] + "x",

        // Nobody's id, a byte short, and a byte long.
        Base64Url.EncodeToString(new byte[16]),
        Base64Url.EncodeToString(new byte[15]),
        Base64Url.EncodeToString(Enumerable.Repeat((byte)1, 17).ToArray()),
        new string('A', 4000),
    };

    [Theory]
    [MemberData(nameof(NotCursors))]
    public void Anything_else_is_not_a_cursor(string? cursor)
    {
        Assert.False(PostAuthorCursor.TryRead(cursor, out var read));
        Assert.Equal(default, read);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(101, false)]
    public void A_page_is_one_to_a_hundred_people(int? limit, bool valid) =>
        Assert.Equal(valid, new ListPostAuthorsQueryValidator().Validate(new ListPostAuthorsQuery(limit, null)).IsValid);

    // Names are asked for a page at a time, of posts and of people alike, so no page may be larger than one call answers.
    [Fact]
    public void A_page_fits_what_one_call_names()
    {
        Assert.True(PostLimits.MaxAuthorPageSize <= IAccountNames.MaxAccounts);
        Assert.True(PostLimits.MaxPostPageSize <= IAccountNames.MaxAccounts);
        Assert.True(PostLimits.DefaultAuthorPageSize <= PostLimits.MaxAuthorPageSize);
    }
}
