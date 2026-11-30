using System.Globalization;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Setting a post for later and cancelling it (POST-005; PP5.16). Pure: the instant is the caller's to work out from the
/// site's time zone, and "now" is given, never read.
/// <para>
/// Only a post no reader sees is ever set for later - a draft, or one taken down - because <see cref="PostStatus.Scheduled"/>
/// says the post is not live (PP5.3's hand-off); an update to a live post is published now. Cancelling puts the post back
/// where it came from, which its first published date tells: a draft if it never went live, taken down if it did.
/// </para>
/// </summary>
internal static class PostScheduling
{
    /// <summary>The request fields a schedule's refusals are reported against.</summary>
    public const string DateField = "date";

    public const string TimeField = "time";

    /// <summary>How far ahead a post may be set: far enough for any plan, near enough to catch a mistyped year.</summary>
    public const int MaxYearsAhead = 2;

    public const string DateInvalid = "Give the date as year, month, and day, like 2027-03-14.";

    public const string TimeInvalid = "Give the time on a 24-hour clock, like 07:30.";

    public const string InThePast = "Pick a time that hasn't come yet.";

    public static readonly string TooFarAhead =
        $"Pick a time within the next {MaxYearsAhead.ToString(CultureInfo.InvariantCulture)} years.";

    private const string DateFormat = "yyyy-MM-dd";

    private const string TimeFormat = "HH:mm";

    /// <summary>A local date exactly as <c>yyyy-MM-dd</c>; nothing looser is read as one.</summary>
    public static bool TryReadDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>A local time of day exactly as <c>HH:mm</c> on a 24-hour clock; seconds are not a blogger's to pick.</summary>
    public static bool TryReadTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string WriteDate(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static string WriteTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// What is wrong with <paramref name="at"/> as a time to publish, at <paramref name="now"/>, or null when nothing is: it
    /// must be after now, and within <see cref="MaxYearsAhead"/> years.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]>? Refusal(DateTimeOffset at, DateTimeOffset now)
    {
        if (at <= now)
        {
            return new Dictionary<string, string[]>(StringComparer.Ordinal) { [TimeField] = [InThePast] };
        }

        return at > now.AddYears(MaxYearsAhead)
            ? new Dictionary<string, string[]>(StringComparer.Ordinal) { [DateField] = [TooFarAhead] }
            : null;
    }

    /// <summary>Whether a post in <paramref name="status"/> may be set for later: one no reader is shown, or soon will be.</summary>
    public static bool CanSchedule(PostStatus status) => status is PostStatus.Draft or PostStatus.Unpublished or PostStatus.Scheduled;

    /// <summary>Whether the post is set for exactly <paramref name="at"/>: a repeat of that schedule, or that schedule's time come.</summary>
    public static bool IsSetFor(Post post, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(post);
        return post.Status == PostStatus.Scheduled && post.ScheduledAt == at;
    }

    /// <summary>
    /// Sets the post for <paramref name="at"/>, and out of review (PP5.17). Its words, its "published on" date, and its place
    /// in the list stay.
    /// </summary>
    public static void Schedule(Post post, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (!CanSchedule(post.Status))
        {
            throw new InvalidOperationException($"A post that is {post.Status} is never set for later.");
        }

        post.Status = PostStatus.Scheduled;
        post.ScheduledAt = at;

        // Its time is chosen, so it waits for no reviewer (PP5.17): only an Editor or Owner sets a post for later while the
        // blog asks for review, and doing so is their approval of it for that time.
        PostReview.Clear(post);
    }

    /// <summary>The status cancelling a schedule leaves the post in: a draft if it never went live, taken down if it did.</summary>
    public static PostStatus AfterUnschedule(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        return post.FirstPublishedAt is null ? PostStatus.Draft : PostStatus.Unpublished;
    }

    /// <summary>Cancels the post's time, putting it back where it came from.</summary>
    public static void Unschedule(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (post.Status != PostStatus.Scheduled)
        {
            throw new InvalidOperationException("Only a post set for later has a time to cancel.");
        }

        post.Status = AfterUnschedule(post);
        post.ScheduledAt = null;
    }
}
