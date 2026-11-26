using System.Buffers.Text;
using CsCheck;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;

namespace PantryPress.Tests.Posts;

// PP5.5: what a category or tag is when it is made and changed, how a version is carried, and the cursor a page of the
// list continues from. All pure.
public sealed class PostTermRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_word_is_made_now_with_what_the_save_settled()
    {
        var id = new PostTermId(Guid.NewGuid());
        var term = PostTermRules.New(id, PostTermKind.Category, "Desserts", "desserts", "Sweet things.", Now);

        Assert.Equal((id, PostTermKind.Category, "Desserts", "desserts", "Sweet things.", Now, Now),
            (term.Id, term.Kind, term.Name, term.Slug, term.Description, term.CreatedAt, term.UpdatedAt));
        Assert.Empty(term.Version);
    }

    // The blogger's wording is kept exactly: nothing is trimmed, and nothing about the name changes the address.
    [Fact]
    public void A_name_is_kept_exactly_as_written()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Tag, "  Crème brûlée  ", "creme-brulee", null, Now);

        Assert.Equal("  Crème brûlée  ", term.Name);
        Assert.Equal("creme-brulee", term.Slug);
    }

    [Fact]
    public void A_rename_moves_the_name_and_the_time_but_never_the_address()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Category, "Deserts", "deserts", null, Now);
        var later = Now.AddDays(3);

        Assert.True(PostTermRules.Apply(term, "Desserts", slug: null, description: null, later));
        Assert.Equal(("Desserts", "deserts", later), (term.Name, term.Slug, term.UpdatedAt));
        Assert.Equal(Now, term.CreatedAt);
    }

    [Fact]
    public void An_address_moves_only_when_one_is_sent()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Category, "Desserts", "deserts", null, Now);

        Assert.True(PostTermRules.Apply(term, "Desserts", "desserts", description: null, Now.AddHours(1)));
        Assert.Equal("desserts", term.Slug);
    }

    [Fact]
    public void A_description_is_written_and_cleared()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Tag, "Quick", "quick", null, Now);

        Assert.True(PostTermRules.Apply(term, "Quick", slug: null, "Weeknight-fast.", Now));
        Assert.Equal("Weeknight-fast.", term.Description);
        Assert.True(PostTermRules.Apply(term, "Quick", slug: null, description: null, Now));
        Assert.Null(term.Description);
    }

    // A save holding exactly what the word already holds writes nothing, so a repeated save moves neither the version nor
    // the time.
    [Fact]
    public void A_change_that_is_no_change_writes_nothing()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Category, "Desserts", "desserts", "Sweet.", Now);

        Assert.False(PostTermRules.Apply(term, "Desserts", "desserts", "Sweet.", Now.AddDays(1)));
        Assert.False(PostTermRules.Apply(term, "Desserts", slug: null, "Sweet.", Now.AddDays(1)));
        Assert.Equal(Now, term.UpdatedAt);
    }

    // Exactly, letter for letter: a name's case and its accents are the blogger's, even where the column's collation
    // would call the two the same.
    [Fact]
    public void A_name_differing_only_in_case_or_accent_is_a_change()
    {
        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), PostTermKind.Category, "Desserts", "desserts", null, Now);

        Assert.True(PostTermRules.Apply(term, "DESSERTS", slug: null, description: null, Now.AddMinutes(1)));
        Assert.Equal("DESSERTS", term.Name);
        Assert.True(PostTermRules.Apply(term, "Déssérts", slug: null, description: null, Now.AddMinutes(2)));
        Assert.Equal("Déssérts", term.Name);
    }

    [Fact]
    public void A_version_is_eight_bytes_in_one_spelling()
    {
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        var text = PostVersion.Write(version);

        Assert.Equal("AQIDBAUGBwg=", text);
        Assert.True(PostVersion.TryRead(text, out var read));
        Assert.Equal(version, read);
        Assert.True(PostVersion.IsCurrent(read, version));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AQIDBAUGBwg")]      // the padding left off
    [InlineData("AQIDBAUGBw==")]     // seven bytes
    [InlineData("AQIDBAUGBwgJ")]     // nine
    [InlineData("not base64!!")]
    [InlineData("AQIDBAUGBwg=  ")]
    public void Anything_else_is_not_a_version(string? text)
    {
        Assert.False(PostVersion.TryRead(text, out var bytes));
        Assert.Empty(bytes);
    }

    [Fact]
    public void A_stale_or_short_version_is_never_current()
    {
        byte[] current = [1, 2, 3, 4, 5, 6, 7, 8];

        Assert.False(PostVersion.IsCurrent([1, 2, 3, 4, 5, 6, 7, 9], current));
        Assert.False(PostVersion.IsCurrent([1, 2, 3, 4], current));
        Assert.False(PostVersion.IsCurrent([], current));
    }

    [Fact]
    public void A_cursor_names_the_last_words_name_and_id_and_reads_back_exactly()
    {
        var position = new PostTermPosition("Desserts", new PostTermId(Guid.NewGuid()));
        var cursor = PostTermCursor.After(position);

        Assert.True(PostTermCursor.TryRead(cursor, out var read));
        Assert.Equal(position, read);
        Assert.Equal(cursor, PostTermCursor.After(read));
    }

    // The blogger's own wording, including emoji and the longest name a word may have, positions a page exactly.
    [Fact]
    public void Every_name_a_word_may_hold_round_trips_through_a_cursor()
    {
        foreach (var name in RecipeSchemaTests.Wording
            .Where(w => w.Length <= PostTermLimits.MaxNameLength)
            .Append(new string('ä', PostTermLimits.MaxNameLength))
            .Append(string.Concat(Enumerable.Repeat("🍎", PostTermLimits.MaxNameLength / 2))))
        {
            var position = new PostTermPosition(name, new PostTermId(Guid.NewGuid()));
            Assert.True(PostTermCursor.TryRead(PostTermCursor.After(position), out var read), name);
            Assert.Equal(position, read);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-cursor")]
    [InlineData("AAAA")]
    public void Anything_else_is_not_a_cursor(string? cursor)
    {
        Assert.False(PostTermCursor.TryRead(cursor, out var position));
        Assert.Equal(default, position);
    }

    // A cursor is opaque, so only the exact bytes this server wrote are read: a changed character, a changed length, or
    // text past the ceiling is not a cursor at all.
    [Fact]
    public void A_cursor_bent_in_any_way_is_refused()
    {
        var cursor = PostTermCursor.After(new PostTermPosition("Desserts", new PostTermId(Guid.NewGuid())));

        Assert.False(PostTermCursor.TryRead(cursor[..^1], out _));
        Assert.False(PostTermCursor.TryRead(cursor + "A", out _));
        Assert.False(PostTermCursor.TryRead(cursor + "=", out _));
        Assert.False(PostTermCursor.TryRead(new string('A', 600), out _));
    }

    [Fact]
    public void A_cursor_is_refused_for_a_name_longer_than_a_word_may_hold() =>
        Assert.Throws<InvalidOperationException>(() =>
            PostTermCursor.After(new PostTermPosition(new string('ä', PostTermLimits.MaxNameLength + 40), new PostTermId(Guid.NewGuid()))));

    // A cursor is opaque bytes, so every way of writing bytes this server never wrote is refused rather than read: a
    // length that disagrees with the text, name bytes that are not UTF-8, trailing bits no encoder would write, and more
    // bytes than the longest cursor can hold. Each of these is a branch no bent text reaches.
    [Fact]
    public void Bytes_this_server_never_wrote_are_not_a_cursor()
    {
        // The length prefix says more name than follows.
        Assert.False(PostTermCursor.TryRead(Cursor(2, "a"u8.ToArray(), Id()), out _));

        // And less.
        Assert.False(PostTermCursor.TryRead(Cursor(0, "a"u8.ToArray(), Id()), out _));

        // Name bytes that are no text at all (a lone UTF-8 continuation byte).
        Assert.False(PostTermCursor.TryRead(Cursor(1, [0x80], Id()), out _));

        // Nothing where the id should be.
        Assert.False(PostTermCursor.TryRead(Base64Url.EncodeToString([0, 1, (byte)'a']), out _));

        // More bytes than the longest name and an id can take.
        Assert.False(PostTermCursor.TryRead(Base64Url.EncodeToString(new byte[2 + (60 * 3) + 16 + 1]), out _));

        // The same bytes with the last Base64 character's unused bits set: a spelling the encoder never writes.
        var written = PostTermCursor.After(new PostTermPosition("Desserts", new PostTermId(Guid.NewGuid())));
        var bent = written[..^1] + NextCharacter(written[^1]);
        Assert.NotEqual(written, bent);
        Assert.False(PostTermCursor.TryRead(bent, out _));
    }

    [Fact]
    public void Whatever_name_a_word_holds_its_cursor_reads_back()
    {
        Gen.String[Gen.Char[(char)0x20, (char)0x2FF], 0, PostTermLimits.MaxNameLength].Sample(
            name =>
            {
                var position = new PostTermPosition(name, new PostTermId(Guid.NewGuid()));
                return PostTermCursor.TryRead(PostTermCursor.After(position), out var read) && read == position;
            },
            iter: 5_000);
    }

    // The bytes a cursor is made of, written by hand: a length prefix, name bytes, and sixteen for the id.
    private static string Cursor(ushort length, byte[] name, byte[] id) =>
        Base64Url.EncodeToString([(byte)(length >> 8), (byte)(length & 0xFF), .. name, .. id]);

    private static byte[] Id() => Guid.NewGuid().ToByteArray();

    // The next character of the Base64Url alphabet, so the bent cursor decodes to the same bytes under a different
    // spelling.
    private static char NextCharacter(char last)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        return Alphabet[(Alphabet.IndexOf(last, StringComparison.Ordinal) + 1) % Alphabet.Length];
    }

    [Fact]
    public void The_page_sizes_are_the_contracts()
    {
        Assert.Equal(PostTermLimits.DefaultPageSize, PostTermCursor.DefaultLimit);
        Assert.Equal(PostTermLimits.MaxPageSize, PostTermCursor.MaxLimit);
    }
}
