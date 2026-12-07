using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.Posts;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Media;

// PP6.6 (MED-003, MED-004, SITE-010; Template B): the library through its facade, against the migrated database. The list is
// newest first, a page at a time, narrowed by status and uploader, its cursor bound to its filter; a photo reads as the
// library answers it, never its hash; a change keeps the blogger's words exactly, guards its version, refuses an Author
// another's photo, and has a moved focal point's files made again; and a delete is refused while a post uses the photo -
// its images, its body, the trash, or what readers see - saying where, and otherwise removes the row and stages its files'
// removal. The other site is MediaLibraryTwoSiteTests', over the API.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaLibraryFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    // Newest first, by upload time and then id, a page at a time: every photo once, two at the very same time included, and
    // the last page says there is no other.
    [Fact]
    public async Task The_library_lists_newest_first_a_page_at_a_time()
    {
        var world = await _harness.SeedAsync("mlf-pages");
        var made = new List<MediaAsset>();
        foreach (var minutes in new[] { 0, 1, 2, 2, 3 })
        {
            made.Add(await PlantAsync(world.A.Id, MediaStatus.Ready, created: MediaAssetRows.Created.AddMinutes(minutes)));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = Success(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Limit: 2, Cursor: cursor)));
            Assert.True(page.Items.Count <= 2);
            seen.AddRange(page.Items.Select(p => p.Id));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null);

        Assert.Equal(3, pages);
        Assert.Equal(made.Count, seen.Distinct().Count());
        Assert.Equal(made.Select(m => m.Id.Value).Order(), seen.Order());
        var times = seen.Select(id => made.Single(m => m.Id.Value == id).CreatedAt).ToList();
        Assert.Equal(times.OrderDescending(), times);
        Assert.Equal(made[^1].Id.Value, seen[0]);
    }

    // Narrowed by how far a photo has come, and by whether the caller uploaded it - every member's view is the site's.
    [Fact]
    public async Task The_list_is_narrowed_by_status_and_by_who_uploaded()
    {
        var world = await _harness.SeedAsync("mlf-filter");
        var ready = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Author);
        var staged = await PlantAsync(world.A.Id, MediaStatus.Staged, uploader: world.A.Owner);
        var refused = await PlantAsync(world.A.Id, MediaStatus.Rejected, uploader: world.A.Author);

        Assert.Equal([ready.Id.Value], Ids(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Status: "ready"))));
        Assert.Equal(
            new[] { ready.Id.Value, refused.Id.Value }.Order(),
            Ids(await ListAsync(world.A, world.A.Author, new ListMediaQuery(Mine: true))).Order());
        Assert.Equal(
            [refused.Id.Value],
            Ids(await ListAsync(world.A, world.A.Author, new ListMediaQuery(Status: "rejected", Mine: true))));

        // An Author sees every photo of the site, since any member may use any of them.
        Assert.Equal(
            new[] { ready.Id.Value, staged.Id.Value, refused.Id.Value }.Order(),
            Ids(await ListAsync(world.A, world.A.Author, new ListMediaQuery())).Order());
    }

    // A cursor names a position in the list it came from alone: under another filter it is no cursor, and neither is one this
    // list never wrote. A page past the contract's ceiling, or a status that is none, is refused at its own field.
    [Fact]
    public async Task A_list_that_breaks_a_rule_is_refused_at_its_field()
    {
        var world = await _harness.SeedAsync("mlf-rules");
        await PlantAsync(world.A.Id, MediaStatus.Ready);
        await PlantAsync(world.A.Id, MediaStatus.Ready);
        var cursor = Success(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Limit: 1, Status: "ready"))).NextCursor!;

        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Cursor: cursor)), "cursor");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Cursor: cursor, Status: "ready", Mine: true)), "cursor");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Cursor: cursor + "A")), "cursor");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Cursor: "not-a-cursor")), "cursor");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Limit: 0)), "limit");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Limit: 101)), "limit");
        AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Status: "rejecting")), "status");

        // By name alone: never a number, another spelling, or a list, which enum binding would read - and a list it would
        // combine into another status ("accepted,ready" is 1 | 2, rejected).
        foreach (var other in new[] { "2", "Ready", "READY", "accepted,ready", "ready ", "" })
        {
            AssertInvalid(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Status: other)), "status");
        }
        Assert.Single(Success(await ListAsync(world.A, world.A.Owner, new ListMediaQuery(Cursor: cursor, Status: "ready"))).Items);
    }

    // What a photo reads as: an upload's names and the blogger's own, its problem as a blogger is told it, and never its hash.
    [Fact]
    public async Task A_photo_reads_as_the_library_answers_it()
    {
        var world = await _harness.SeedAsync("mlf-read");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Author);

        var photo = Success(await GetAsync(world.A.Id, row.Id));

        Assert.Equal(
            (row.Id.Value, row.FileName, row.Type, row.SizeBytes, MediaStatus.Ready, row.CreatedAt, (MediaPhotoProblem?)null),
            (photo.Id, photo.FileName, photo.Type, photo.SizeBytes, photo.Status, photo.CreatedAt, photo.Problem));
        Assert.Equal((4032, 3024), (photo.Width, photo.Height));
        Assert.Equal((row.AltText, row.Caption, row.Credit, 333, 667), (photo.AltText, photo.Caption, photo.Credit, photo.FocalX, photo.FocalY));
        Assert.Equal((world.A.Author.Value, row.UpdatedAt), (photo.UploaderId, photo.UpdatedAt));
        Assert.Equal(MediaVersion.Write((await RowAsync(world.A.Id, row.Id)).EditVersion), photo.Version);
        Assert.Same(MediaErrors.PhotoNotFound, (await GetAsync(world.A.Id, new MediaAssetId(Guid.NewGuid()))).Error);
    }

    // A refusal's reason is told coarsely: malware only as unsafe, a scan that could not say as not checked, and so on.
    [Theory]
    [InlineData(MediaProblem.Malicious, MediaPhotoProblem.Unsafe)]
    [InlineData(MediaProblem.ScanTimedOut, MediaPhotoProblem.NotChecked)]
    [InlineData(MediaProblem.OriginalMissing, MediaPhotoProblem.Unreadable)]
    [InlineData(MediaProblem.TooLarge, MediaPhotoProblem.TooLarge)]
    public async Task A_refused_photo_says_what_went_wrong_in_a_bloggers_words(MediaProblem kept, MediaPhotoProblem told)
    {
        var world = await _harness.SeedAsync("mlf-problem");
        var row = await PlantAsync(world.A.Id, MediaStatus.Staged);
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).Reject(kept));

        var photo = Success(await GetAsync(world.A.Id, row.Id));

        Assert.Equal((MediaStatus.Rejected, told), (photo.Status, photo.Problem));
        Assert.Null(photo.Width);
    }

    // The blogger's words are kept exactly as written - white space inside and at the ends, and characters past the basic
    // plane - and an empty word is none. The row moves, and its version with it.
    [Fact]
    public async Task A_photos_words_are_kept_exactly_and_its_version_moves()
    {
        var world = await _harness.SeedAsync("mlf-words");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var before = await GetPhotoAsync(world.A.Id, row.Id);

        var saved = Success(await UpdateAsync(
            world.A,
            world.A.Owner,
            row.Id,
            new UpdateMediaPhotoRequest(before.Version, "  Tarte au citron, été 🍋 ", string.Empty, "\tPhoto: Sam", 333, 667)));

        Assert.Equal(("  Tarte au citron, été 🍋 ", (string?)null, "\tPhoto: Sam"), (saved.AltText, saved.Caption, saved.Credit));
        Assert.NotEqual(before.Version, saved.Version);
        var stored = await RowAsync(world.A.Id, row.Id);
        Assert.Equal((saved.AltText, saved.Caption, saved.Credit), (stored.AltText, stored.Caption, stored.Credit));
        Assert.Equal(saved.Version, MediaVersion.Write(stored.EditVersion));
        Assert.True(stored.UpdatedAt > row.UpdatedAt);

        // No focal point moved, so nothing readers are sent changes.
        Assert.Empty(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
    }

    // Sending exactly what the photo holds saves nothing and answers it, whatever version was sent: a retry of a save that
    // landed is never told it conflicts with itself. Anything else from a version not the photo's own is refused.
    [Fact]
    public async Task A_save_from_an_old_version_is_refused_unless_it_changes_nothing()
    {
        var world = await _harness.SeedAsync("mlf-version");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var first = await GetPhotoAsync(world.A.Id, row.Id);
        var request = new UpdateMediaPhotoRequest(first.Version, "A lemon tart", row.Caption, row.Credit, 333, 667);
        var saved = Success(await UpdateAsync(world.A, world.A.Owner, row.Id, request));

        var again = Success(await UpdateAsync(world.A, world.A.Owner, row.Id, request));
        Assert.Equal(saved.Version, again.Version);

        var stale = await UpdateAsync(world.A, world.A.Owner, row.Id, request with { AltText = "A lemon tart, sliced" });
        Assert.Same(MediaErrors.PhotoChanged, stale.Error);
        Assert.Equal("A lemon tart", (await RowAsync(world.A.Id, row.Id)).AltText);
    }

    // From review: the Worker's work on a photo - its scan, its reading, whether it could be prepared - moves the row but
    // never the blogger's version, so words written while an upload is still being checked are saved, not refused as a
    // change someone else made. Only another change to the words is.
    [Fact]
    public async Task The_workers_work_on_a_photo_never_makes_a_bloggers_save_conflict()
    {
        var world = await _harness.SeedAsync("mlf-pipeline");
        var row = await PlantAsync(world.A.Id, MediaStatus.Staged, uploader: world.A.Author);
        var read = await GetPhotoAsync(world.A.Id, row.Id);
        var rowVersion = (await RowAsync(world.A.Id, row.Id)).Version;

        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).Accept());
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).MakeReady(800, 600));
        await _harness.ChangeAsync(world.A.Id, db => db.Set<MediaAsset>().Single(m => m.Id == row.Id).MarkNotPrepared(MediaProblem.CopyUnusable));
        Assert.NotEqual(rowVersion, (await RowAsync(world.A.Id, row.Id)).Version);

        var saved = Success(await UpdateAsync(
            world.A,
            world.A.Author,
            row.Id,
            new UpdateMediaPhotoRequest(read.Version, "A lemon tart, just uploaded", read.Caption, read.Credit, read.FocalX, read.FocalY)));

        Assert.Equal((MediaStatus.Ready, MediaPhotoProblem.NotPrepared), (saved.Status, saved.Problem));
        Assert.Same(
            MediaErrors.PhotoChanged,
            (await UpdateAsync(world.A, world.A.Author, row.Id, new UpdateMediaPhotoRequest(read.Version, "Another tab", null, null, 500, 500))).Error);
    }

    // SITE-010: an Owner or Editor changes any photo; an Author only one they uploaded - never one no person uploaded by hand.
    // Told only once the photo is found, so an Author hears nothing they could not already read.
    [Theory]
    [InlineData("owner", "author", true)]
    [InlineData("editor", "owner", true)]
    [InlineData("editor", "nobody", true)]
    [InlineData("author", "author", true)]
    [InlineData("author", "owner", false)]
    [InlineData("author", "nobody", false)]
    public async Task An_author_changes_only_the_photos_they_uploaded(string caller, string uploader, bool allowed)
    {
        var world = await _harness.SeedAsync("mlf-who");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: Member(world.A, uploader));
        var read = await GetPhotoAsync(world.A.Id, row.Id);

        var result = await UpdateAsync(
            world.A,
            Member(world.A, caller)!.Value,
            row.Id,
            new UpdateMediaPhotoRequest(read.Version, "Changed", read.Caption, read.Credit, read.FocalX, read.FocalY));

        if (allowed)
        {
            Assert.Equal("Changed", Success(result).AltText);
        }
        else
        {
            Assert.Same(MediaErrors.PhotoNotYours, result.Error);
            Assert.Equal(row.AltText, (await RowAsync(world.A.Id, row.Id)).AltText);
        }
    }

    // A moved focal point moves the pin readers are sent: the making is staged again with the save, on the photo's site, for a
    // ready photo alone. One not ready yet is planned from wherever its point is when its reading stages the making itself.
    [Fact]
    public async Task Moving_a_ready_photos_focal_point_has_its_files_made_again()
    {
        var world = await _harness.SeedAsync("mlf-focal");
        var ready = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var staged = await PlantAsync(world.A.Id, MediaStatus.Staged, uploader: world.A.Owner);

        await MoveAsync(ready, 100, 900);
        await MoveAsync(staged, 100, 900);

        var making = Assert.Single(await MessagesAsync(world.A.Id, MediaDerivativesDueMessage.OutboxType));
        Assert.Equal((OutboxState.Pending, $"{{\"assetId\":\"{ready.Id.Value:D}\"}}"), (making.State, making.Payload));
        var row = await RowAsync(world.A.Id, ready.Id);
        Assert.Equal((100, 900), ((int)row.FocalX, (int)row.FocalY));

        // The pin it leaves behind is the sweep's, held until the grace period has passed since the move (PP6.7) - and the
        // move is dated on the row, for the sweep to judge by. A photo not ready has no pin to leave.
        Assert.NotNull(row.FocalMovedAt);
        var sweep = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal(
            (OutboxState.Pending, $"{{\"assetId\":\"{ready.Id.Value:D}\",\"contentHash\":\"{Convert.ToHexStringLower(ready.ContentHash)}\"}}"),
            (sweep.State, sweep.Payload));
        Assert.Equal(row.FocalMovedAt!.Value + MediaSweep.GracePeriod, sweep.AvailableAt);
        Assert.NotNull((await RowAsync(world.A.Id, staged.Id)).FocalMovedAt);

        // Words alone moved: no making, no sweep, and the move keeps its date.
        var read = await GetPhotoAsync(world.A.Id, ready.Id);
        Success(await UpdateAsync(world.A, world.A.Owner, ready.Id, new UpdateMediaPhotoRequest(read.Version, "Only the words", null, null, 100, 900)));
        Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal(row.FocalMovedAt, (await RowAsync(world.A.Id, ready.Id)).FocalMovedAt);

        async Task MoveAsync(MediaAsset photo, int x, int y)
        {
            var read = await GetPhotoAsync(world.A.Id, photo.Id);
            Success(await UpdateAsync(world.A, world.A.Owner, photo.Id, new UpdateMediaPhotoRequest(read.Version, read.AltText, read.Caption, read.Credit, x, y)));
        }
    }

    // Every word the table would refuse is answered first, at its own field, in plain words; nothing is saved.
    [Fact]
    public async Task A_change_that_breaks_a_rule_is_refused_at_its_field()
    {
        var world = await _harness.SeedAsync("mlf-invalid");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var read = await GetPhotoAsync(world.A.Id, row.Id);
        var good = new UpdateMediaPhotoRequest(read.Version, "A tart", null, null, 500, 500);

        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { AltText = "   " }), "altText");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { AltText = new string('a', MediaLimits.MaxAltTextLength + 1) }), "altText");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Caption = "Line one\nline two" }), "caption");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Caption = "Half \uD83C pair" }), "caption");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Credit = new string('a', MediaLimits.MaxCreditLength + 1) }), "credit");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { FocalX = 1001 }), "focalX");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { FocalY = -1 }), "focalY");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { FocalY = null }), "focalY");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Version = null }), "version");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Version = "AAAAAAAAAAA=" }), "version");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Version = "07" }), "version");
        AssertInvalid(await UpdateAsync(world.A, world.A.Owner, row.Id, good with { Version = "-1" }), "version");
        Assert.Equal(row.AltText, (await RowAsync(world.A.Id, row.Id)).AltText);

        // At every limit, a word is kept.
        Success(await UpdateAsync(
            world.A,
            world.A.Owner,
            row.Id,
            good with
            {
                AltText = new string('a', MediaLimits.MaxAltTextLength),
                Caption = new string('c', MediaLimits.MaxCaptionLength),
                Credit = new string('d', MediaLimits.MaxCreditLength),
                FocalX = 0,
                FocalY = 1000,
            }));
    }

    [Fact]
    public async Task A_change_or_delete_of_no_photo_is_photo_not_found()
    {
        var world = await _harness.SeedAsync("mlf-none");
        var missing = new MediaAssetId(Guid.NewGuid());

        Assert.Same(
            MediaErrors.PhotoNotFound,
            (await UpdateAsync(world.A, world.A.Owner, missing, new UpdateMediaPhotoRequest("7", null, null, null, 1, 1))).Error);
        Assert.Same(MediaErrors.PhotoNotFound, (await DeleteAsync(world.A, world.A.Owner, missing)).Error);
    }

    // A photo nothing uses is deleted: its row goes, and its files' removal is staged with that save, on its site, carrying
    // its id and its original's hash, which the row no longer holds by the time the removal runs.
    [Fact]
    public async Task An_unused_photo_is_deleted_and_its_files_removal_staged()
    {
        var world = await _harness.SeedAsync("mlf-delete");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Author);

        Assert.True((await DeleteAsync(world.A, world.A.Author, row.Id)).IsSuccess);

        Assert.Same(MediaErrors.PhotoNotFound, (await GetAsync(world.A.Id, row.Id)).Error);
        // Twice, the same message: at once, and again once any making under way has finished with the photo's folder.
        var removals = (await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType)).OrderBy(m => m.AvailableAt).ToList();
        Assert.Equal(2, removals.Count);
        Assert.All(removals, removal => Assert.Equal(
            $"{{\"assetId\":\"{row.Id.Value:D}\",\"contentHash\":\"{Convert.ToHexStringLower(row.ContentHash)}\"}}",
            removal.Payload));
        Assert.All(removals, removal => Assert.Equal(OutboxState.Pending, removal.State));
        // Held by the delete's own clock, the first by the outbox's moment of staging: a second look apart, give or take.
        Assert.InRange(removals[1].AvailableAt - removals[0].AvailableAt, MediaPhotoDeletedMessage.SecondLook - TimeSpan.FromSeconds(5), MediaPhotoDeletedMessage.SecondLook + TimeSpan.FromSeconds(5));

        // And a third look, past the grace period, by the sweep (PP6.7): it finds anything a failed removal left.
        var sweep = Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
        Assert.Equal(removals[0].Payload, sweep.Payload);
        Assert.InRange(sweep.AvailableAt - removals[0].AvailableAt, MediaSweep.GracePeriod - TimeSpan.FromSeconds(5), MediaSweep.GracePeriod + TimeSpan.FromSeconds(5));

        // Deleted already: there is nothing to delete, and nothing more is staged.
        Assert.Same(MediaErrors.PhotoNotFound, (await DeleteAsync(world.A, world.A.Author, row.Id)).Error);
        Assert.Equal(2, (await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType)).Count);
        Assert.Single(await MessagesAsync(world.A.Id, MediaSweepDueMessage.OutboxType));
    }

    [Theory]
    [InlineData("author", "owner", false)]
    [InlineData("author", "nobody", false)]
    [InlineData("editor", "author", true)]
    [InlineData("owner", "nobody", true)]
    public async Task An_author_deletes_only_the_photos_they_uploaded(string caller, string uploader, bool allowed)
    {
        var world = await _harness.SeedAsync("mlf-delete-who");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: Member(world.A, uploader));

        var result = await DeleteAsync(world.A, Member(world.A, caller)!.Value, row.Id);

        if (allowed)
        {
            Assert.True(result.IsSuccess);
        }
        else
        {
            Assert.Same(MediaErrors.PhotoNotYours, result.Error);
            Assert.True((await GetAsync(world.A.Id, row.Id)).IsSuccess);
            Assert.Empty(await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType));
        }
    }

    // MED-004: a photo a post names is not deleted, and the answer says where - its images, its body, each once, in that
    // order. A post in the trash still names it, since putting the post back wants its photos, and says it is in the trash.
    [Theory]
    [InlineData("featured", PhotoUsePlace.FeaturedImage)]
    [InlineData("pinnable", PhotoUsePlace.PinnableImage)]
    [InlineData("body", PhotoUsePlace.Body)]
    [InlineData("gallery", PhotoUsePlace.Body)]
    public async Task A_photo_a_post_names_is_not_deleted_and_the_answer_says_where(string where, PhotoUsePlace place)
    {
        var world = await _harness.SeedAsync("mlf-used");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var post = await PlantPostAsync(world.A, "tart", row.Id.Value, where);

        var refused = await DeleteAsync(world.A, world.A.Owner, row.Id);

        var use = Assert.Single(AssertInUse(refused));
        Assert.Equal(
            (PhotoUseKind.BlogPost, (Guid?)post.Id.Value, (string?)post.Title, false),
            (use.Kind, use.Id, use.Title, use.InTrash));
        Assert.Equal([place], use.Places);
        Assert.True((await GetAsync(world.A.Id, row.Id)).IsSuccess);
        Assert.Empty(await MessagesAsync(world.A.Id, MediaPhotoDeletedMessage.OutboxType));
    }

    [Fact]
    public async Task Every_place_a_post_names_a_photo_is_told_once_and_the_trash_too()
    {
        var world = await _harness.SeedAsync("mlf-places");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var everywhere = await PlantPostAsync(world.A, "everywhere", row.Id.Value, "featured", "pinnable", "body", "gallery");
        var trashed = await PlantPostAsync(world.A, "trashed", row.Id.Value, "body", "trash");

        var uses = AssertInUse(await DeleteAsync(world.A, world.A.Owner, row.Id));

        Assert.Equal(2, uses.Count);
        var all = uses.Single(u => u.Id == everywhere.Id.Value);
        Assert.Equal([PhotoUsePlace.FeaturedImage, PhotoUsePlace.PinnableImage, PhotoUsePlace.Body], all.Places);
        Assert.False(all.InTrash);
        var bin = uses.Single(u => u.Id == trashed.Id.Value);
        Assert.Equal([PhotoUsePlace.Body], bin.Places);
        Assert.True(bin.InTrash);
    }

    // A live post uses what its published revision names, whatever its working copy has become since: readers still see it.
    // A post taken down no longer does - its old revision is history, not what anyone is shown.
    [Theory]
    [InlineData(PostStatus.Published, true)]
    [InlineData(PostStatus.Publishing, true)]
    [InlineData(PostStatus.Unpublished, false)]
    [InlineData(PostStatus.Draft, false)]
    public async Task What_readers_see_of_a_live_post_uses_the_photo(PostStatus status, bool used)
    {
        var world = await _harness.SeedAsync("mlf-live");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var post = await PlantPostAsync(world.A, "live", photo: null);
        await PublishAsync(world.A.Id, post, row.Id.Value, status);

        var result = await DeleteAsync(world.A, world.A.Owner, row.Id);

        if (used)
        {
            var use = Assert.Single(AssertInUse(result));
            Assert.Equal(post.Id.Value, use.Id);
            Assert.Equal([PhotoUsePlace.Published], use.Places);
        }
        else
        {
            Assert.True(result.IsSuccess, result.Error?.Code);
        }
    }

    // Only the latest published revision is what readers see: one before it, naming the photo, is history.
    [Fact]
    public async Task An_earlier_published_revision_is_not_a_use()
    {
        var world = await _harness.SeedAsync("mlf-earlier");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var other = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var post = await PlantPostAsync(world.A, "earlier", photo: null);
        await PublishAsync(world.A.Id, post, row.Id.Value, PostStatus.Published, number: 1);
        await PublishAsync(world.A.Id, post, other.Id.Value, PostStatus.Published, number: 2);

        Assert.True((await DeleteAsync(world.A, world.A.Owner, row.Id)).IsSuccess);
        Assert.Single(AssertInUse(await DeleteAsync(world.A, world.A.Owner, other.Id)));
    }

    // An id that appears in a post's words - in a link, or as text - names no photo there: the index holds what the body's
    // blocks name, never what its text spells.
    [Fact]
    public async Task Text_that_only_spells_a_photos_id_is_not_a_use()
    {
        var world = await _harness.SeedAsync("mlf-text");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Owner);
        var id = row.Id.Value.ToString("D");
        var post = PostRows.NewDraft("text");
        post.SetBody(new BlockDocument([new ParagraphBlock([new TextRun($"See {id}", $"https://example.com/{id}", false, false)])]));
        Assert.Empty(PostPhotoUsePlaces.WorkingCopy(post.Images(), BlockDocumentJson.Read(post.Body)));
        await _harness.ChangeAsync(world.A.Id, db => db.Add(post));

        Assert.True((await DeleteAsync(world.A, world.A.Owner, row.Id)).IsSuccess);
    }

    // SITE-010: an Author is told that a post they cannot open uses their photo, never which - and their own post by name.
    [Fact]
    public async Task An_author_is_told_a_post_they_cannot_open_uses_it_but_not_which()
    {
        var world = await _harness.SeedAsync("mlf-redact");
        var row = await PlantAsync(world.A.Id, MediaStatus.Ready, uploader: world.A.Author);
        var owners = await PlantPostAsync(world.A, "owners", row.Id.Value, "body");
        var own = await PlantPostAsync(world.A, "authors", row.Id.Value, "featured", author: world.A.Author);

        var uses = AssertInUse(await DeleteAsync(world.A, world.A.Author, row.Id));

        Assert.Equal(2, uses.Count);
        Assert.Contains(uses, u => u.Id is null && u.Title is null && u.Places.SequenceEqual([PhotoUsePlace.Body]));
        Assert.Contains(uses, u => u.Id == own.Id.Value && u.Title == own.Title);
        Assert.DoesNotContain(uses, u => u.Id == owners.Id.Value);

        // An Editor is told both.
        Assert.All(AssertInUse(await DeleteAsync(world.A, world.A.Editor, row.Id)), u => Assert.NotNull(u.Id));
    }

    // A delete is never decided by what a host forgot: with nothing to say where photos are used, it is a bug, and the photo
    // stays.
    [Fact]
    public async Task A_host_where_nothing_says_where_photos_are_used_deletes_nothing()
    {
        await using var bare = await TwoSiteHarness.CreateAsync(database, domainServices: services => services.RemoveAll<IPhotoUses>());
        var world = await bare.SeedAsync("mlf-bare");
        var row = MediaAssetRows.NewReady(world.A.Id);
        await bare.ChangeAsync(world.A.Id, db => db.Add(row));

        await using (var scope = bare.In(world.A.Id))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>()
                .DeleteAsync(world.A.Owner, world.A.Slug, row.Id, CancellationToken.None));
        }

        await using var check = bare.In(world.A.Id);
        Assert.True(await check.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().AnyAsync(m => m.Id == row.Id));
    }

    internal static AccountId? Member(SeededSite site, string who) => who switch
    {
        "owner" => site.Owner,
        "editor" => site.Editor,
        "author" => site.Author,
        "nobody" => null,
        _ => throw new ArgumentOutOfRangeException(nameof(who)),
    };

    private static IReadOnlyList<PhotoUse> AssertInUse(Result result)
    {
        Assert.Equal(MediaErrors.PhotoInUseCode, result.Error?.Code);
        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        return Assert.IsAssignableFrom<IReadOnlyList<PhotoUse>>(result.Error.Extensions[MediaErrors.UsesExtension]);
    }

    private static void AssertInvalid<T>(Result<T> result, string field)
    {
        Assert.Equal("validation-failed", result.Error?.Code);
        Assert.Equal([field], result.Error!.Fields.Keys);
    }

    private static Guid[] Ids(Result<MediaPhotoPage> result) => [.. Success(result).Items.Select(p => p.Id)];

    private static T Success<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<MediaAsset> PlantAsync(SiteId site, MediaStatus status, AccountId? uploader = null, DateTimeOffset? created = null)
    {
        var row = MediaAssetRows.NewIn(site, status);
        if (status != MediaStatus.Ready)
        {
            (row.AltText, row.Caption) = ("A lemon tart", "Best the day it is made.");
        }

        MediaAssetRows.Plant(row, nameof(MediaAsset.CreatedByAccountId), uploader);
        if (created is { } at)
        {
            MediaAssetRows.Plant(row, nameof(MediaAsset.CreatedAt), at);
            row.UpdatedAt = at;
        }

        await _harness.ChangeAsync(site, db => db.Add(row));
        return row;
    }

    /// <summary>A draft post of <paramref name="site"/>'s naming <paramref name="photo"/> in each of <paramref name="where"/>.</summary>
    private async Task<Post> PlantPostAsync(
        SeededSite site,
        string slug,
        Guid? photo,
        params string[] where) => await PlantPostAsync(site, slug, photo, site.Owner, where);

    private async Task<Post> PlantPostAsync(SeededSite site, string slug, Guid? photo, string where, AccountId author) =>
        await PlantPostAsync(site, slug, photo, author, [where]);

    private async Task<Post> PlantPostAsync(SeededSite site, string slug, Guid? photo, AccountId author, string[] where)
    {
        var post = PostRows.NewPost(slug: slug);
        (post.Status, post.FirstPublishedAt, post.AuthorAccountId) = (PostStatus.Draft, null, author);
        var blocks = new List<Block> { new ParagraphBlock([new TextRun("A sharp, silky tart.", null, false, false)]) };
        if (photo is { } id)
        {
            if (where.Contains("body"))
            {
                blocks.Add(new ImageBlock(new BlockImage(id, "A lemon tart")));
            }

            if (where.Contains("gallery"))
            {
                blocks.Add(new GalleryBlock([new BlockImage(Guid.NewGuid(), "Another"), new BlockImage(id, "A lemon tart")]));
            }

            post.SetImages(new PostImages(
                where.Contains("featured") ? new PostImage(id, "A lemon tart") : null,
                where.Contains("pinnable") ? new PostImage(id, "Lemon tart, pin it") : null));
        }

        post.SetBody(new BlockDocument(blocks));
        if (where.Contains("trash"))
        {
            post.DeletedAt = PostRows.Created.AddHours(3);
        }

        // With the uses a save of it would have indexed (PP6.7), which PostPhotoUsesIndexTests holds the facades to.
        await _harness.ChangeAsync(site.Id, db =>
        {
            db.Add(post);
            PostRows.IndexPhotos(db, post);
        });
        return post;
    }

    /// <summary>A published revision of <paramref name="post"/> naming <paramref name="photo"/>, with the post then at <paramref name="status"/>.</summary>
    private async Task PublishAsync(SiteId site, Post post, Guid photo, PostStatus status, int number = 1)
    {
        var words = PostSnapshot.Of(post) with { Body = new BlockDocument([new ImageBlock(new BlockImage(photo, "A lemon tart"))]) };
        var revision = PostRevisionRules.NewPublishedRevision(
            new PostRevisionId(Guid.NewGuid()),
            post.Id,
            number,
            PostSnapshotJson.WritePublished(new PublishedPostSnapshot(words, [], [], [], [photo], PostImages.None)),
            PostRows.Created);
        await _harness.ChangeAsync(site, db =>
        {
            db.Add(revision);
            var row = db.Set<Post>().Single(p => p.Id == post.Id);
            row.Status = status;
            row.FirstPublishedAt = status == PostStatus.Draft ? null : PostRows.Published;

            // What a publish or a take-down would have indexed (PP6.7): this revision's photo while the post is live, else none.
            db.RemoveRange(db.Set<PostPhotoUse>().Where(u => u.PostId == post.Id && u.Place == PostPhotoPlace.Published));
            if (status is PostStatus.Published or PostStatus.Publishing)
            {
                db.Add(new PostPhotoUse { PostId = post.Id, MediaAssetId = new MediaAssetId(photo), Place = PostPhotoPlace.Published });
            }
        });
    }

    private async Task<Result<MediaPhotoPage>> ListAsync(SeededSite site, AccountId caller, ListMediaQuery query)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>().ListAsync(caller, query, CancellationToken.None);
    }

    private async Task<Result<MediaPhoto>> GetAsync(SiteId site, MediaAssetId photo)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>().GetAsync(photo, CancellationToken.None);
    }

    private async Task<MediaPhoto> GetPhotoAsync(SiteId site, MediaAssetId photo) => Success(await GetAsync(site, photo));

    private async Task<Result<MediaPhoto>> UpdateAsync(SeededSite site, AccountId caller, MediaAssetId photo, UpdateMediaPhotoRequest request)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>()
            .UpdateAsync(caller, site.Slug, photo, request, CancellationToken.None);
    }

    private async Task<Result> DeleteAsync(SeededSite site, AccountId caller, MediaAssetId photo)
    {
        await using var scope = _harness.In(site.Id);
        return await scope.ServiceProvider.GetRequiredService<IMediaLibraryFacade>()
            .DeleteAsync(caller, site.Slug, photo, CancellationToken.None);
    }

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>()
            .AsNoTracking().SingleAsync(m => m.Id == id);
    }

    // Each test seeds sites of its own, so a site's messages of a type are this test's.
    private async Task<List<OutboxMessage>> MessagesAsync(SiteId site, string type)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == type && m.SiteId == site.Value)
            .ToListAsync();
    }
}
