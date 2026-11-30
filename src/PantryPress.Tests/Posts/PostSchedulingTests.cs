using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP5.16 (POST-005): the pure rules of setting a post for later. A date and a time are read in exactly one shape each; a
// time must be after now and within two years; only a post no reader sees is set for later; cancelling puts it back where
// it came from; and a schedule stands only while the post holds exactly its time. The daylight saving cases are the time
// service's, in the site's zone (the PP0.5 default), and are asserted here as a schedule meets them.
public sealed class PostSchedulingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("2027-03-14", true)]
    [InlineData("2027-3-14", false)]
    [InlineData("2027/03/14", false)]
    [InlineData("14-03-2027", false)]
    [InlineData("2027-02-30", false)]
    [InlineData("2027-03-14T07:00", false)]
    [InlineData(" 2027-03-14", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_date_is_read_in_one_shape(string? value, bool read) =>
        Assert.Equal(read, PostScheduling.TryReadDate(value, out _));

    [Theory]
    [InlineData("07:30", true)]
    [InlineData("00:00", true)]
    [InlineData("23:59", true)]
    [InlineData("7:30", false)]
    [InlineData("07:30:00", false)]
    [InlineData("24:00", false)]
    [InlineData("07:60", false)]
    [InlineData("7.30", false)]
    [InlineData("07:30 PM", false)]
    [InlineData(null, false)]
    public void A_time_is_read_in_one_shape_on_a_24_hour_clock(string? value, bool read) =>
        Assert.Equal(read, PostScheduling.TryReadTime(value, out _));

    [Fact]
    public void A_time_after_now_and_within_two_years_is_accepted()
    {
        Assert.Null(PostScheduling.Refusal(Now.AddMinutes(1), Now));
        Assert.Null(PostScheduling.Refusal(Now.AddYears(2), Now));
    }

    [Fact]
    public void A_time_that_has_come_is_refused_at_the_time()
    {
        foreach (var at in new[] { Now, Now.AddSeconds(-1), Now.AddYears(-1) })
        {
            var refused = PostScheduling.Refusal(at, Now)!;
            Assert.Equal([PostScheduling.InThePast], refused[PostScheduling.TimeField]);
        }
    }

    [Fact]
    public void A_time_more_than_two_years_ahead_is_refused_at_the_date()
    {
        var refused = PostScheduling.Refusal(Now.AddYears(2).AddMinutes(1), Now)!;
        Assert.Equal([PostScheduling.TooFarAhead], refused[PostScheduling.DateField]);
    }

    [Theory]
    [InlineData(PostStatus.Draft, true)]
    [InlineData(PostStatus.Unpublished, true)]
    [InlineData(PostStatus.Scheduled, true)]
    [InlineData(PostStatus.Publishing, false)]
    [InlineData(PostStatus.Published, false)]
    public void Only_a_post_no_reader_sees_is_set_for_later(PostStatus status, bool can) =>
        Assert.Equal(can, PostScheduling.CanSchedule(status));

    [Fact]
    public void A_draft_set_for_later_and_cancelled_is_a_draft_again()
    {
        var post = PostRows.NewDraft();
        var at = Now.AddDays(3);

        PostScheduling.Schedule(post, at);
        Assert.Equal((PostStatus.Scheduled, (DateTimeOffset?)at), (post.Status, post.ScheduledAt));
        Assert.True(PostScheduling.IsSetFor(post, at));
        Assert.False(PostScheduling.IsSetFor(post, at.AddMinutes(1)));

        PostScheduling.Unschedule(post);
        Assert.Equal((PostStatus.Draft, (DateTimeOffset?)null), (post.Status, post.ScheduledAt));
        Assert.False(PostScheduling.IsSetFor(post, at));
        Assert.Null(post.FirstPublishedAt);
    }

    // Published once and taken down: cancelling puts it back to taken down, and its first published date stays.
    [Fact]
    public void A_post_taken_down_set_for_later_and_cancelled_is_taken_down_again()
    {
        var post = PostRows.NewPost();
        post.Status = PostStatus.Unpublished;

        PostScheduling.Schedule(post, Now.AddDays(1));
        PostScheduling.Unschedule(post);

        Assert.Equal((PostStatus.Unpublished, (DateTimeOffset?)PostRows.Published), (post.Status, post.FirstPublishedAt));
    }

    // A schedule moved replaces the time: the earlier one no longer stands.
    [Fact]
    public void A_schedule_moved_no_longer_stands_at_its_first_time()
    {
        var post = PostRows.NewDraft();
        PostScheduling.Schedule(post, Now.AddDays(1));
        PostScheduling.Schedule(post, Now.AddDays(2));

        Assert.False(PostScheduling.IsSetFor(post, Now.AddDays(1)));
        Assert.True(PostScheduling.IsSetFor(post, Now.AddDays(2)));
    }

    [Theory]
    [InlineData(PostStatus.Publishing)]
    [InlineData(PostStatus.Published)]
    public void A_live_post_is_never_set_for_later(PostStatus status)
    {
        var post = PostRows.NewPost();
        post.Status = status;

        Assert.Throws<InvalidOperationException>(() => PostScheduling.Schedule(post, Now.AddDays(1)));
    }

    [Fact]
    public void A_post_set_for_no_time_has_none_to_cancel()
    {
        Assert.Throws<InvalidOperationException>(() => PostScheduling.Unschedule(PostRows.NewDraft()));
    }

    [Fact]
    public void A_post_that_is_not_scheduled_is_set_for_no_time()
    {
        var post = PostRows.NewDraft();
        post.ScheduledAt = Now;

        Assert.False(PostScheduling.IsSetFor(post, Now));
    }

    // The site's zone decides the instant, and a daylight saving change resolves the one recorded way (PP0.5): a skipped
    // time moves forward by the gap, a repeated one is its first occurrence. America/Chicago, then a zone east of UTC with
    // a half-hour offset and no daylight saving at all, and one in the southern hemisphere, whose clocks go forward in
    // October.
    [Theory]
    [InlineData("America/Chicago", "2026-12-01", "07:00", "2026-12-01T13:00:00Z", "07:00")]
    [InlineData("America/Chicago", "2027-03-14", "02:30", "2027-03-14T08:30:00Z", "03:30")]
    [InlineData("America/Chicago", "2027-03-14", "03:00", "2027-03-14T08:00:00Z", "03:00")]
    [InlineData("America/Chicago", "2027-11-07", "01:30", "2027-11-07T06:30:00Z", "01:30")]
    [InlineData("America/Chicago", "2027-11-07", "02:00", "2027-11-07T08:00:00Z", "02:00")]
    [InlineData("Asia/Kolkata", "2026-12-01", "07:00", "2026-12-01T01:30:00Z", "07:00")]
    [InlineData("Australia/Sydney", "2027-10-03", "02:30", "2027-10-02T16:30:00Z", "03:30")]
    public void The_sites_zone_decides_the_instant_and_daylight_saving_resolves_one_way(
        string zone,
        string date,
        string time,
        string utc,
        string local)
    {
        var zones = new TzdbTimeZoneService(new FixedClock(Now));
        Assert.True(PostScheduling.TryReadDate(date, out var day));
        Assert.True(PostScheduling.TryReadTime(time, out var clock));

        var at = zones.ToUtc(day, clock, zone);
        var back = zones.ToLocal(at, zone);

        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), at);
        Assert.Equal(local, PostScheduling.WriteTime(TimeOnly.FromDateTime(back.DateTime)));
    }

    // A message may wait two years for its time, so its type and its shape are a wire contract a later build still reads.
    [Fact]
    public void The_schedule_due_message_keeps_its_type_and_shape()
    {
        var message = new PostScheduleDueMessage(
            Guid.Parse("00000000-0000-4000-8000-000000000001"),
            new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero),
            Guid.Parse("00000000-0000-4000-8000-000000000002"));

        var json = System.Text.Json.JsonSerializer.Serialize(message, Domain.Managers.Outbox.OutboxRules.Json);
        using var written = System.Text.Json.JsonDocument.Parse(json);

        Assert.Equal("posts.schedule-due", PostScheduleDueMessage.OutboxType);
        Assert.Equal(["postId", "scheduledAt", "accountId"], written.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(message, System.Text.Json.JsonSerializer.Deserialize<PostScheduleDueMessage>(json, Domain.Managers.Outbox.OutboxRules.Json));
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
