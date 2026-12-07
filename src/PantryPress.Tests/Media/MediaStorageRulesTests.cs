using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Media;

// PP6.8 (MED-005): what counts against a site's storage, and whether another photo fits. Pure.
public sealed class MediaStorageRulesTests
{
    // Every photo that has, or will have, a file counts; a refused one's file is gone or going.
    [Theory]
    [InlineData(MediaStatus.Staged, true)]
    [InlineData(MediaStatus.Accepted, true)]
    [InlineData(MediaStatus.Ready, true)]
    [InlineData(MediaStatus.Rejected, false)]
    public void Only_a_refused_photo_counts_for_nothing(MediaStatus status, bool counts) =>
        Assert.Equal(counts, MediaStorageRules.Counts(status));

    // The list the database is asked with is the rule's, and names every status the rule counts.
    [Fact]
    public void The_counted_statuses_are_the_rules()
    {
        Assert.Equal([MediaStatus.Staged, MediaStatus.Accepted, MediaStatus.Ready], MediaStorageRules.CountedStatuses);
        Assert.Equal(Enum.GetValues<MediaStatus>().Where(MediaStorageRules.Counts), MediaStorageRules.CountedStatuses);
    }

    [Theory]
    [InlineData(0, 0, 1, true)]
    [InlineData(0, 1, 1, true)]
    [InlineData(0, 2, 1, false)]
    [InlineData(900, 100, 1_000, true)]
    [InlineData(900, 101, 1_000, false)]
    [InlineData(1_000, 0, 1_000, true)]
    [InlineData(1_000, 1, 1_000, false)]
    public void A_photo_that_takes_the_library_exactly_to_its_limit_fits(long used, long size, long limit, bool fits) =>
        Assert.Equal(fits, MediaStorageRules.Fits(used, size, limit));

    // A library kept past a smaller allowance (BILL-004) fits nothing, not even an empty file.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_library_already_past_its_limit_fits_nothing(long size) =>
        Assert.False(MediaStorageRules.Fits(1_001, size, 1_000));

    // The arithmetic never overflows, whatever the numbers.
    [Fact]
    public void The_largest_numbers_never_overflow()
    {
        Assert.False(MediaStorageRules.Fits(long.MaxValue, long.MaxValue, long.MaxValue - 1));
        Assert.False(MediaStorageRules.Fits(1, long.MaxValue, long.MaxValue));
        Assert.True(MediaStorageRules.Fits(0, long.MaxValue, long.MaxValue));
        Assert.True(MediaStorageRules.Fits(long.MaxValue, 0, long.MaxValue));
    }

    // Before a byte is read: by the declared size, or - with none declared - by one byte, so a full library reads nothing.
    [Theory]
    [InlineData(900, 100L, true)]
    [InlineData(900, 101L, false)]
    [InlineData(999, null, true)]
    [InlineData(1_000, null, false)]
    [InlineData(1_000, 0L, true)]
    public void An_upload_is_read_only_when_it_may_fit(long used, long? declared, bool read) =>
        Assert.Equal(read, MediaStorageRules.FitsBeforeReading(used, declared, 1_000));

    [Fact]
    public void Numbers_no_library_has_are_bugs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaStorageRules.Fits(-1, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaStorageRules.Fits(0, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaStorageRules.Fits(0, 0, 0));
    }
}
