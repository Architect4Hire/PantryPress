using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Tests.Media;

// PP6.6 (MED-003, SITE-010): the library's pure rules - who may change a photo, how a word is kept, what a blogger is told
// went wrong, the list's cursor, and a photo's version - and the row's own moves for its problem.
public sealed class MediaPhotoRulesTests
{
    private static readonly AccountId Caller = new(Guid.NewGuid());

    [Theory]
    [InlineData(SiteRole.Owner, false, true)]
    [InlineData(SiteRole.Editor, false, true)]
    [InlineData(SiteRole.Author, true, true)]
    [InlineData(SiteRole.Author, false, false)]
    public void An_author_changes_only_their_own(SiteRole role, bool own, bool allowed)
    {
        Assert.Equal(allowed, MediaPhotoRules.CanChange(role, Caller, own ? Caller : new AccountId(Guid.NewGuid())));
        Assert.Equal(role != SiteRole.Author, MediaPhotoRules.CanChange(role, Caller, null));
        Assert.Equal(role != SiteRole.Author, MediaPhotoRules.SeesAll(role));
    }

    // A word is kept exactly or refused - never trimmed - and an empty one is none.
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", nameof(MediaWordsProblem.Blank))]
    [InlineData("\t  ", nameof(MediaWordsProblem.Blank))]
    [InlineData("  A tart  ", null)]
    [InlineData("A\ttart", null)]
    [InlineData("Tarte été 🍋", null)]
    [InlineData("A\ntart", nameof(MediaWordsProblem.Unreadable))]
    [InlineData("A\u0000tart", nameof(MediaWordsProblem.Unreadable))]
    [InlineData("A {high} tart", nameof(MediaWordsProblem.Unreadable))]
    [InlineData("A {low} tart", nameof(MediaWordsProblem.Unreadable))]
    [InlineData("tart {high}", nameof(MediaWordsProblem.Unreadable))]
    [InlineData("{low}{high}", nameof(MediaWordsProblem.Unreadable))]
    public void A_word_is_kept_exactly_or_refused(string? sent, string? expected)
    {
        // Half a surrogate pair cannot survive an attribute - the compiler writes it as UTF-8 - so it is put in here.
        sent = sent?.Replace("{high}", "\uD83C", StringComparison.Ordinal).Replace("{low}", "\uDF4B", StringComparison.Ordinal);
        MediaWordsProblem? problem = expected is null ? null : Enum.Parse<MediaWordsProblem>(expected);
        Assert.Equal(problem, MediaPhotoRules.Check(sent, 500));
        if (problem is null)
        {
            Assert.Equal(string.IsNullOrEmpty(sent) ? null : sent, MediaPhotoRules.Kept(sent));
        }
    }

    [Fact]
    public void A_word_is_held_to_its_columns_length_in_characters()
    {
        Assert.Null(MediaPhotoRules.Check(new string('a', 200), 200));
        Assert.Equal(MediaWordsProblem.TooLong, MediaPhotoRules.Check(new string('a', 201), 200));
    }

    // Every reason kept has a blogger's words, malware is only ever "unsafe", and a refusal's reasons and a ready photo's are
    // two sets with nothing in common.
    [Fact]
    public void Every_problem_is_told_and_malware_only_as_unsafe()
    {
        foreach (var problem in Enum.GetValues<MediaProblem>())
        {
            var told = MediaPhotoRules.Told(problem);
            Assert.NotNull(told);
            Assert.Equal(problem == MediaProblem.Malicious, told == MediaPhotoProblem.Unsafe);
            Assert.Equal(MediaAsset.IsRefusal(problem), told != MediaPhotoProblem.NotPrepared);
        }

        Assert.Null(MediaPhotoRules.Told(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaPhotoRules.Told((MediaProblem)0));
    }

    [Fact]
    public void Every_refusal_is_kept_as_a_refusals_reason()
    {
        Assert.All(Enum.GetValues<MediaScanRefusal>(), r => Assert.True(MediaAsset.IsRefusal(MediaPhotoRules.ForScan(r))));
        Assert.All(Enum.GetValues<MediaNormalizeRefusal>(), r => Assert.True(MediaAsset.IsRefusal(MediaPhotoRules.ForReading(r))));
        Assert.Equal(MediaProblem.Malicious, MediaPhotoRules.ForScan(MediaScanRefusal.Malicious));
        Assert.Equal(
            Enum.GetValues<MediaScanRefusal>().Length,
            Enum.GetValues<MediaScanRefusal>().Select(MediaPhotoRules.ForScan).Distinct().Count());
    }

    // The row's moves: a refusal takes a refusal's reason, and only a ready photo goes unprepared and back.
    [Fact]
    public void A_photos_problem_moves_only_as_its_status_allows()
    {
        var ready = MediaAssetRows.NewReady(new SiteId(Guid.NewGuid()));
        Assert.Throws<ArgumentOutOfRangeException>(() => ready.MarkNotPrepared(MediaProblem.Malicious));
        ready.MarkNotPrepared(MediaProblem.CopyTooLarge);
        Assert.Equal(MediaProblem.CopyTooLarge, ready.Problem);
        ready.MarkPrepared();
        Assert.Null(ready.Problem);

        Assert.Throws<ArgumentOutOfRangeException>(() => ready.Reject(MediaProblem.CopyUnusable));
        ready.Reject(MediaProblem.TooLarge);
        Assert.Equal((MediaStatus.Rejected, MediaProblem.TooLarge), (ready.Status, ready.Problem));
        Assert.Throws<InvalidOperationException>(() => ready.MarkNotPrepared(MediaProblem.CopyUnusable));
        Assert.Throws<InvalidOperationException>(ready.MarkPrepared);
    }

    // A cursor reads back as the position it was written for, under the filter it was written for alone, in its one spelling.
    [Fact]
    public void A_cursor_is_bound_to_its_list()
    {
        var position = new MediaListPosition(new DateTimeOffset(2026, 12, 6, 9, 30, 0, 123, TimeSpan.Zero), new MediaAssetId(Guid.NewGuid()));
        var filters = new[]
        {
            new MediaListFilter(null, false), new MediaListFilter(null, true),
            new MediaListFilter(MediaStatus.Staged, false), new MediaListFilter(MediaStatus.Ready, false),
            new MediaListFilter(MediaStatus.Ready, true), new MediaListFilter(MediaStatus.Rejected, true),
        };

        foreach (var filter in filters)
        {
            var cursor = MediaListCursor.After(position, filter);
            Assert.True(MediaListCursor.TryRead(cursor, filter, out var read));
            Assert.Equal(position, read);
            Assert.All(filters.Where(f => f != filter), other => Assert.False(MediaListCursor.TryRead(cursor, other, out _)));
            Assert.False(MediaListCursor.TryRead(cursor + "=", filter, out _));
            Assert.False(MediaListCursor.TryRead(cursor[..^1], filter, out _));
        }

        Assert.False(MediaListCursor.TryRead(null, filters[0], out _));
        Assert.False(MediaListCursor.TryRead(string.Empty, filters[0], out _));
    }

    // An error's extension is named as a problem's members are and never takes one of them: refused when the error is made,
    // not when a refusal is written. photo-in-use is its template with its uses, so the catalogue reads its code and kind.
    [Theory]
    [InlineData("code")]
    [InlineData("Title")]
    [InlineData("traceId")]
    [InlineData("errors")]
    [InlineData("Uses")]
    [InlineData("used-by")]
    [InlineData("")]
    public void An_error_extension_never_takes_a_problems_own_member(string name)
    {
        Assert.Throws<ArgumentException>(() => MediaErrors.PhotoInUseTemplate with
        {
            Extensions = new Dictionary<string, object> { [name] = 1 },
        });
    }

    [Fact]
    public void Photo_in_use_is_its_template_with_its_uses()
    {
        var uses = new List<PhotoUse> { new(PhotoUseKind.BlogPost, null, null, false, [PhotoUsePlace.Body]) };

        var error = MediaErrors.PhotoInUse(uses);

        Assert.Equal(
            (MediaErrors.PhotoInUseTemplate.Kind, MediaErrors.PhotoInUseTemplate.Code, MediaErrors.PhotoInUseTemplate.Title),
            (error.Kind, error.Code, error.Title));
        Assert.Same(uses, error.Extensions[MediaErrors.UsesExtension]);
        Assert.Empty(MediaErrors.PhotoInUseTemplate.Extensions);
    }

    [Fact]
    public void A_version_is_read_only_in_the_spelling_it_is_written()
    {
        foreach (var version in new[] { 0, 7, 2001, int.MaxValue })
        {
            Assert.True(MediaVersion.TryRead(MediaVersion.Write(version), out var read));
            Assert.Equal(version, read);
        }

        foreach (var text in new[] { null, "", "07", "+7", "-1", " 7", "7 ", "1e3", "2147483648", "٧", "AAAAAAAAB9E=" })
        {
            Assert.False(MediaVersion.TryRead(text, out _), text);
        }
    }

    [Fact]
    public void An_edit_moves_the_bloggers_version_and_nothing_else_does()
    {
        var photo = MediaAssetRows.NewReady(new SiteId(Guid.NewGuid()));
        Assert.Equal(0, photo.EditVersion);

        var moved = new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);
        photo.Edit("A tart", null, null, 10, 20, moved);

        Assert.Equal((1, "A tart", (short)10, (short)20), (photo.EditVersion, photo.AltText, photo.FocalX, photo.FocalY));
        Assert.Equal(moved, photo.FocalMovedAt);
    }

    [Fact]
    public void An_edit_dates_only_a_focal_point_that_moves()
    {
        var photo = MediaAssetRows.NewReady(new SiteId(Guid.NewGuid()));
        Assert.Null(photo.FocalMovedAt);
        var first = new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

        photo.Edit("A tart", null, null, photo.FocalX, photo.FocalY, first);
        Assert.Null(photo.FocalMovedAt);

        photo.Edit("A tart", null, null, 100, 200, first);
        photo.Edit("A plum tart", null, null, 100, 200, first.AddDays(1));

        Assert.Equal(first, photo.FocalMovedAt);
    }
}
