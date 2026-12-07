using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Media;

// PP6.7 (MED-004): what the sweep removes of one photo's files readers are sent, which is pure. Nothing a plan names is ever
// removed; nothing inside the grace period - not a file younger than it, and not one whose photo's point moved more recently;
// a gone or refused photo's files go once each has had the grace; an earlier specification's folder goes only once today's
// holds the whole plan and has for the grace; and what is not yet due is looked at again at the earliest moment any of it is.
// The job that acts on it is MediaSweepWorkerTests'.
public sealed class MediaSweepRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Grace = MediaSweep.GracePeriod;
    private static readonly IReadOnlySet<string> Plan = new HashSet<string> { "pin-500-500.jpg", "w320.jpg", "w320.webp" };

    // DECIDE default: seven days.
    [Fact]
    public void The_grace_period_is_seven_days() => Assert.Equal(TimeSpan.FromDays(7), MediaSweep.GracePeriod);

    [Theory]
    [InlineData(nameof(SweptPhotoState.Gone))]
    [InlineData(nameof(SweptPhotoState.Refused))]
    public void A_gone_or_refused_photos_files_go_once_each_has_had_the_grace(string which)
    {
        var state = Enum.Parse<SweptPhotoState>(which);
        var decision = MediaSweepRules.Decide(Input(
            state,
            Folder("today", true, ("w320.jpg", Now - Grace - TimeSpan.FromDays(30)), ("w320.webp", Now - Grace)),
            Folder("earlier", false, ("w320.jpg", Now - TimeSpan.FromDays(2)))));

        Assert.Equal([new SweptFile("today", "w320.jpg"), new SweptFile("today", "w320.webp")], decision.Remove);
        Assert.Equal(Now - TimeSpan.FromDays(2) + Grace, decision.LookAgainAt);
    }

    // A photo not ready yet owes nothing and has nothing swept, whatever is there.
    [Fact]
    public void A_photo_not_ready_has_nothing_swept()
    {
        var decision = MediaSweepRules.Decide(Input(SweptPhotoState.NotReady, Folder("today", true, ("w320.jpg", Now - TimeSpan.FromDays(99)))));

        Assert.Empty(decision.Remove);
        Assert.Null(decision.LookAgainAt);
    }

    // What the plan names stays, however old; a pin the plan no longer names goes once both it and the move are past the grace.
    [Fact]
    public void A_ready_photo_keeps_its_plan_and_loses_an_old_pin_once_the_move_is_past_the_grace()
    {
        var old = Now - TimeSpan.FromDays(60);
        var today = Folder("today", true, ("pin-500-500.jpg", old), ("w320.jpg", old), ("w320.webp", old), ("pin-100-200.jpg", old));

        var due = MediaSweepRules.Decide(Input(SweptPhotoState.Ready, lastMoved: Now - Grace, today));
        Assert.Equal([new SweptFile("today", "pin-100-200.jpg")], due.Remove);
        Assert.Null(due.LookAgainAt);

        // Moved a day ago: the old pin is a day into its grace, whatever its own age.
        var moved = Now - TimeSpan.FromDays(1);
        var early = MediaSweepRules.Decide(Input(SweptPhotoState.Ready, lastMoved: moved, today));
        Assert.Empty(early.Remove);
        Assert.Equal(moved + Grace, early.LookAgainAt);
    }

    // A file written after the move - a making that got there late - has its own grace from when it was written.
    [Fact]
    public void A_stale_file_written_after_the_move_has_the_grace_from_its_writing()
    {
        var written = Now - TimeSpan.FromDays(3);
        var decision = MediaSweepRules.Decide(Input(
            SweptPhotoState.Ready,
            lastMoved: Now - TimeSpan.FromDays(30),
            Folder("today", true, ("pin-900-900.jpg", written))));

        Assert.Empty(decision.Remove);
        Assert.Equal(written + Grace, decision.LookAgainAt);
    }

    // An earlier specification's folder goes only once today's holds the whole plan, and the grace has passed since the last
    // of today's files was written - when pages could begin to name them instead.
    [Fact]
    public void An_earlier_specifications_folder_goes_once_todays_is_whole_and_past_the_grace()
    {
        var old = Now - TimeSpan.FromDays(400);
        var earlier = Folder("v1", false, ("w320.jpg", old), ("w320.webp", old));
        var whole = Now - Grace - TimeSpan.FromHours(1);
        var today = Folder("v2", true, ("pin-500-500.jpg", whole), ("w320.jpg", whole), ("w320.webp", whole));

        var due = MediaSweepRules.Decide(Input(SweptPhotoState.Ready, lastMoved: old, today, earlier));
        Assert.Equal([new SweptFile("v1", "w320.jpg"), new SweptFile("v1", "w320.webp")], due.Remove);

        var recent = Now - TimeSpan.FromDays(2);
        var young = Folder("v2", true, ("pin-500-500.jpg", whole), ("w320.jpg", recent), ("w320.webp", whole));
        var waiting = MediaSweepRules.Decide(Input(SweptPhotoState.Ready, lastMoved: old, young, earlier));
        Assert.Empty(waiting.Remove);
        Assert.Equal(recent + Grace, waiting.LookAgainAt);
    }

    // Today's folder missing part of its plan: the earlier one stays, and is not looked at again - the making that finishes
    // today's is the one that brings a sweep.
    [Fact]
    public void An_earlier_folder_stays_while_todays_is_unfinished()
    {
        var old = Now - TimeSpan.FromDays(400);
        var decision = MediaSweepRules.Decide(Input(
            SweptPhotoState.Ready,
            lastMoved: old,
            Folder("v2", true, ("pin-500-500.jpg", old), ("w320.jpg", old)),
            Folder("v1", false, ("w320.jpg", old))));

        Assert.Empty(decision.Remove);
        Assert.Null(decision.LookAgainAt);
    }

    // The boundary belongs to the sweep: a file exactly the grace old is due; one a tick younger is not.
    [Fact]
    public void The_grace_ends_exactly_when_it_has_passed()
    {
        var exactly = MediaSweepRules.Decide(Input(SweptPhotoState.Gone, Folder("f", true, ("a.jpg", Now - Grace))));
        var tick = MediaSweepRules.Decide(Input(SweptPhotoState.Gone, Folder("f", true, ("a.jpg", Now - Grace + TimeSpan.FromTicks(1)))));

        Assert.Single(exactly.Remove);
        Assert.Empty(tick.Remove);
        Assert.Equal(Now + TimeSpan.FromTicks(1), tick.LookAgainAt);
    }

    // Nothing to sweep is no look again.
    [Fact]
    public void An_empty_folder_is_nothing_to_do()
    {
        var decision = MediaSweepRules.Decide(Input(SweptPhotoState.Gone, Folder("f", true)));

        Assert.Empty(decision.Remove);
        Assert.Null(decision.LookAgainAt);
    }

    [Fact]
    public void A_ready_photos_sweep_needs_its_move_and_exactly_one_current_folder()
    {
        Assert.Throws<ArgumentException>(() => MediaSweepRules.Decide(Input(SweptPhotoState.Ready, Folder("f", true))));
        Assert.Throws<ArgumentException>(() => MediaSweepRules.Decide(Input(SweptPhotoState.Ready, lastMoved: Now, Folder("f", false))));
    }

    // While the first specification is today's, no earlier folder exists to sweep; today's is the one every removal names.
    [Fact]
    public void The_first_specification_has_no_earlier_folders()
    {
        var site = new SiteId(Guid.NewGuid());
        var photo = new MediaAssetId(Guid.NewGuid());
        var hash = new byte[32];

        Assert.Equal(1, MediaDerivatives.SpecVersion);
        Assert.Empty(MediaDerivatives.EarlierFolders(site, photo, hash));
        Assert.Equal(MediaDerivatives.Folder(site, photo, hash), MediaDerivatives.Folder(site, photo, hash, MediaDerivatives.SpecVersion));
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaDerivatives.Folder(site, photo, hash, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaDerivatives.Folder(site, photo, hash, MediaDerivatives.SpecVersion + 1));
    }

    // The store removes only a name of the shape every plan makes, so no name reaches outside its own folder - and every name
    // a plan makes is one it removes.
    [Theory]
    [InlineData("w320.avif", true)]
    [InlineData("pin-333-667.jpg", true)]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a..jpg", false)]
    [InlineData(".hidden", false)]
    [InlineData("../w320.jpg", false)]
    [InlineData("a/b.jpg", false)]
    [InlineData("a\\b.jpg", false)]
    [InlineData("W320.jpg", false)]
    public void Only_a_plans_own_kind_of_name_is_ever_removed(string name, bool removable)
    {
        Assert.Equal(removable, AzureBlobMediaPublic.IsFileName(name));
        Assert.All(MediaDerivatives.Plan(4000, 3000, 0, 1000), variant => Assert.True(AzureBlobMediaPublic.IsFileName(variant.Name)));
    }

    private static SweepInput Input(SweptPhotoState state, params SweptFolder[] folders) =>
        new(Now, Grace, state, state == SweptPhotoState.Ready ? Plan : new HashSet<string>(), null, folders);

    private static SweepInput Input(SweptPhotoState state, DateTimeOffset lastMoved, params SweptFolder[] folders) =>
        new(Now, Grace, state, Plan, lastMoved, folders);

    private static SweptFolder Folder(string name, bool current, params (string Name, DateTimeOffset At)[] files) =>
        new(name, current, [.. files.Select(f => new KeptFile(f.Name, f.At))]);
}
