using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Tests.Fakes;
using PantryPress.Tests.Persistence;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Media;

// PP6.2 (MED-001): uploading a photo through the facade, against the migrated database, with staging in memory. The row and
// the staged file agree on every byte; the type is the bytes'; a name or bytes refused keep nothing; too much keeps nothing;
// a save that fails takes its file back out; and a commit that landed is not made twice. The other site is
// MediaUploadTwoSiteTests', over the API and the real store.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class MediaUploadFacadeTests(MigratedDatabase database) : IAsyncLifetime
{
    private readonly InMemoryMediaStaging _staging = new();
    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database, domainServices: UseStaging(_staging));

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_upload_keeps_a_staged_row_that_agrees_with_its_staged_file()
    {
        var world = await _harness.SeedAsync("muf-kept");
        var file = Photo(MediaType.Jpeg, 300_000);

        var uploaded = Success(await UploadAsync(_harness, world.A.Id, world.A.Author, "  Lemon tart, été.JPG", file));

        Assert.Equal("  Lemon tart, été.JPG", uploaded.FileName);
        Assert.Equal(MediaType.Jpeg, uploaded.Type);
        Assert.Equal(file.Length, uploaded.SizeBytes);
        Assert.Equal(MediaStatus.Staged, uploaded.Status);

        var row = await RowAsync(world.A.Id, Id(uploaded));
        Assert.Equal(world.A.Id, row.SiteId);
        Assert.Equal(uploaded.FileName, row.FileName);
        Assert.Equal(SHA256.HashData(file), row.ContentHash);
        Assert.Equal(file.Length, row.SizeBytes);
        Assert.Equal(world.A.Author, row.CreatedByAccountId);
        Assert.Equal(MediaStatus.Staged, row.Status);
        Assert.Null(row.OriginalBlob);
        Assert.Null(row.Width);
        Assert.Null(row.AltText);
        Assert.Equal(row.CreatedAt, row.UpdatedAt);
        Assert.Equal(uploaded.CreatedAt, row.CreatedAt);

        // Under the site's folder and the new id, and nowhere else.
        Assert.Equal(file, Assert.Single(_staging.Files, f => f.Key == MediaAsset.OriginalBlobName(world.A.Id, Id(uploaded))).Value);

        // PP6.3: the row's own commit stages its scan, on its site, naming its id alone, held a few seconds for the scan.
        var scan = Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal(OutboxState.Pending, scan.State);
        Assert.Equal(row.CreatedAt + TimeSpan.FromSeconds(15), scan.AvailableAt);
        Assert.Equal($"{{\"assetId\":\"{uploaded.Id:D}\"}}", scan.Payload);
    }

    // What the photo is comes from its bytes alone: a PNG named like a JPEG is a PNG, and each accepted kind is itself.
    [Theory]
    [InlineData(MediaType.Png, "IMG_0042.jpg")]
    [InlineData(MediaType.Jpeg, "IMG_0042.png")]
    [InlineData(MediaType.WebP, "IMG_0042.heic")]
    [InlineData(MediaType.Heic, "IMG_0042")]
    public async Task The_type_is_the_bytes_whatever_the_name_says(MediaType type, string name)
    {
        var world = await _harness.SeedAsync("muf-type");

        var uploaded = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, name, Photo(type, 5_000)));

        Assert.Equal(type, uploaded.Type);
        Assert.Equal(type, (await RowAsync(world.A.Id, Id(uploaded))).Type);
    }

    // A refused name is answered before a byte of the file is read: the stream throws if anything reads it.
    [Fact]
    public async Task A_refused_name_reads_nothing_and_keeps_nothing()
    {
        var world = await _harness.SeedAsync("muf-name");

        var result = await UploadAsync(_harness, world.A.Id, world.A.Owner, "../etc/IMG_0042.jpg", new UnreadableStream());

        Assert.Equal("validation-failed", result.Error!.Code);
        Assert.Equal(["fileName"], result.Error.Fields.Keys);
        await AssertNothingKeptAsync(world.A.Id);
    }

    // add-media-feature's malicious files: none is a photo, and none is written anywhere or given a row.
    [Theory]
    [InlineData("<!doctype html><script>alert(document.cookie)</script>", "photo.jpg")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>", "logo.png")]
    [InlineData("GIF89a....", "animation.webp")]
    [InlineData("%PDF-1.7 1 0 obj", "scan.heic")]
    [InlineData("PK\u0003\u0004 archive", "photos.jpg")]
    [InlineData("MZ program", "IMG_0042.jpg")]
    [InlineData("", "empty.jpg")]
    public async Task Bytes_that_are_no_photo_are_refused_before_anything_is_written(string bytes, string name)
    {
        var world = await _harness.SeedAsync("muf-malicious");

        var result = await UploadAsync(_harness, world.A.Id, world.A.Owner, name, Encoding.UTF8.GetBytes(bytes));

        Assert.Same(MediaErrors.PhotoTypeUnsupported, result.Error);
        await AssertNothingKeptAsync(world.A.Id);
    }

    // A polyglot - a real photo's start with a page after it - is a JPEG by its bytes. It is kept only in private staging and
    // stays Staged, so nothing can name it, let alone show it, until the scan passes it and PP6.5 makes what readers see anew.
    [Fact]
    public async Task A_polyglot_is_staged_privately_and_cannot_be_named()
    {
        var world = await _harness.SeedAsync("muf-polyglot");
        byte[] file = [.. Photo(MediaType.Jpeg, 2_000), .. Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>")];

        var uploaded = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", file));

        Assert.Equal(MediaType.Jpeg, uploaded.Type);
        Assert.Equal(MediaStatus.Staged, uploaded.Status);
        await using var scope = _harness.In(world.A.Id);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IMediaReferences>().FindUsableAsync([Id(uploaded)], CancellationToken.None));
    }

    [Fact]
    public async Task A_photo_at_the_limit_is_kept_and_one_byte_more_keeps_nothing()
    {
        var world = await _harness.SeedAsync("muf-limit");

        var atLimit = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, "big.png", Photo(MediaType.Png, (int)MediaLimits.MaxUploadBytes)));
        Assert.Equal(MediaLimits.MaxUploadBytes, atLimit.SizeBytes);
        var kept = _staging.Files.Count;

        var result = await UploadAsync(
            _harness,
            world.A.Id,
            world.A.Owner,
            "bigger.png",
            Photo(MediaType.Png, (int)MediaLimits.MaxUploadBytes + 1));

        Assert.Same(MediaErrors.PhotoTooLarge, result.Error);
        Assert.Equal(kept, _staging.Files.Count);
        Assert.Equal(1, await CountAsync(world.A.Id));
    }

    // A size said to be over the limit is refused on its word, before a byte is read; one at the limit is read as usual.
    [Fact]
    public async Task A_declared_size_over_the_limit_is_refused_before_anything_is_read()
    {
        var world = await _harness.SeedAsync("muf-declared");
        await using var scope = _harness.In(world.A.Id);
        var facade = scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>();

        var result = await facade.UploadAsync(
            world.A.Owner,
            new MediaUploadRequest("IMG_0042.jpg", MediaLimits.MaxUploadBytes + 1),
            new UnreadableStream(),
            CancellationToken.None);

        Assert.Same(MediaErrors.PhotoTooLarge, result.Error);
        await AssertNothingKeptAsync(world.A.Id);

        var file = Photo(MediaType.Jpeg, 2_000);
        var atLimit = await facade.UploadAsync(
            world.A.Owner,
            new MediaUploadRequest("IMG_0042.jpg", MediaLimits.MaxUploadBytes),
            new MemoryStream(file),
            CancellationToken.None);
        Assert.Equal(file.Length, Success(atLimit).SizeBytes);
    }

    // The row is saved only once its file is whole; a save that fails takes the file back out, so no file stays that no row
    // names, and the failure is let out as the bug it is.
    [Fact]
    public async Task A_save_that_fails_takes_its_file_back_out()
    {
        var staging = new InMemoryMediaStaging();
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(new RefusedSave()),
            domainServices: UseStaging(staging));
        var world = await _harness.SeedAsync("muf-fails");

        await Assert.ThrowsAsync<RefusedSave.Refused>(() =>
            UploadAsync(harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 10_000)));

        Assert.Empty(staging.Files);
        Assert.Equal(1, staging.Removals);
        Assert.Equal(0, await CountAsync(world.A.Id));
    }

    // A commit that reached the server and lost its answer, with no retry left: the save fails, but the row is there, so its
    // file stays. Taking it out would leave a photo whose file is gone; a file no row names is the worse-but-harmless case,
    // and staging's own rule removes it.
    [Fact]
    public async Task A_save_that_landed_but_lost_its_answer_keeps_its_file()
    {
        var staging = new InMemoryMediaStaging();
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(new LostAnswer()),
            domainServices: UseStaging(staging));
        var world = await _harness.SeedAsync("muf-lost");

        await Assert.ThrowsAsync<LostAnswer.Lost>(() =>
            UploadAsync(harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 10_000)));

        Assert.Equal(1, await CountAsync(world.A.Id));
        var file = Assert.Single(staging.Files);
        Assert.StartsWith($"{world.A.Id.Value:D}/", file.Key, StringComparison.Ordinal);
        Assert.Equal(0, staging.Removals);
    }

    // A commit that reached the server and lost its answer is retried, and the retry finds the row: one photo, not two.
    [Fact]
    public async Task A_commit_that_landed_is_not_made_twice()
    {
        var fault = new LandedCommitFault();
        await using var harness = await TwoSiteHarness.CreateAsync(database, configure: fault.Configure, domainServices: UseStaging(_staging));
        var world = await _harness.SeedAsync("muf-landed");

        var uploaded = Success(await UploadAsync(harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 10_000)));

        Assert.Equal(2, fault.Attempts);
        Assert.Equal(1, await CountAsync(world.A.Id));
        Assert.Single(await ScanMessagesAsync(world.A.Id));
        Assert.Equal(Id(uploaded), (await RowAsync(world.A.Id, Id(uploaded))).Id);
    }

    // Not safe to repeat, by design: the same file twice is two photos with one hash, each with its own file.
    [Fact]
    public async Task Each_upload_is_another_photo()
    {
        var world = await _harness.SeedAsync("muf-twice");
        var file = Photo(MediaType.WebP, 8_000);

        var first = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, "IMG_0042.webp", file));
        var second = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, "IMG_0042.webp", file));

        Assert.NotEqual(Id(first), Id(second));
        Assert.Equal((await RowAsync(world.A.Id, Id(first))).ContentHash, (await RowAsync(world.A.Id, Id(second))).ContentHash);
        Assert.Contains(MediaAsset.OriginalBlobName(world.A.Id, Id(first)), _staging.Files.Keys);
        Assert.Contains(MediaAsset.OriginalBlobName(world.A.Id, Id(second)), _staging.Files.Keys);
    }

    // Working on no site, an upload is a bug, never a photo of no site: it throws before anything is read or written.
    [Fact]
    public async Task With_no_site_an_upload_throws_and_keeps_nothing()
    {
        await using var scope = _harness.Scope();
        var facade = scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>();
        var reads = 0;
        var body = new ScriptedBody(Photo(MediaType.Jpeg, 500), beforeRead: (_, _) => Task.FromResult(++reads));

        await Assert.ThrowsAsync<InvalidOperationException>(() => facade.UploadAsync(
            TwoSiteHarness.NewAccount(),
            new MediaUploadRequest("IMG_0042.jpg"),
            body,
            CancellationToken.None));
        Assert.Equal(0, reads);
        Assert.Empty(_staging.Files);
    }

    // The store could not take it: a plain answer to try again, with nothing kept and no row.
    [Fact]
    public async Task A_store_that_cannot_take_the_photo_is_answered_plainly_and_keeps_nothing()
    {
        var world = await _harness.SeedAsync("muf-store");
        _staging.FailNextStage = true;

        var result = await UploadAsync(_harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 3_000));

        Assert.Same(MediaErrors.PhotoStorageUnavailable, result.Error);
        Assert.Equal(TimeSpan.FromSeconds(30), result.Error!.RetryAfter);
        await AssertNothingKeptAsync(world.A.Id);
    }

    // A store that hands back before reading the whole upload is a bug: its file is taken back out, and no row names it.
    [Fact]
    public async Task Staging_that_stops_short_is_a_bug_and_keeps_nothing()
    {
        var staging = new InMemoryMediaStaging { StopNextStageAfter = 8_192 };
        await using var harness = await TwoSiteHarness.CreateAsync(database, domainServices: UseStaging(staging));
        var world = await _harness.SeedAsync("muf-short");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UploadAsync(harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 100_000)));

        Assert.Empty(staging.Files);
        Assert.Equal(1, staging.Removals);
        Assert.Equal(0, await CountAsync(world.A.Id));
    }

    // When taking the file back out fails too, the save's own failure is still the one the caller hears.
    [Fact]
    public async Task A_cleanup_that_fails_never_hides_the_saves_own_failure()
    {
        var staging = new InMemoryMediaStaging { FailNextRemove = true };
        await using var harness = await TwoSiteHarness.CreateAsync(
            database,
            configure: options => options.AddInterceptors(new RefusedSave()),
            domainServices: UseStaging(staging));
        var world = await _harness.SeedAsync("muf-cleanup");

        await Assert.ThrowsAsync<RefusedSave.Refused>(() =>
            UploadAsync(harness, world.A.Id, world.A.Owner, "IMG_0042.jpg", Photo(MediaType.Jpeg, 10_000)));

        Assert.Equal(1, staging.Removals);
        Assert.Equal(0, await CountAsync(world.A.Id));
    }

    // A request body arrives in pieces: a byte at a time, the type, size, hash, and stored bytes are the same as at once -
    // a HEIC type box read across many reads included - and a photo shorter than the sniffer's head is read whole.
    [Theory]
    [InlineData(MediaType.Heic, 70_000, 1)]
    [InlineData(MediaType.Png, 70_000, 7)]
    [InlineData(MediaType.Jpeg, 20, 1)]
    public async Task A_body_that_arrives_in_pieces_is_the_same_photo(MediaType type, int size, int chunk)
    {
        var world = await _harness.SeedAsync("muf-pieces");
        var file = Photo(type, size);

        var uploaded = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, "IMG_0042", new ScriptedBody(file, chunk)));

        Assert.Equal(type, uploaded.Type);
        Assert.Equal(size, uploaded.SizeBytes);
        Assert.Equal(SHA256.HashData(file), (await RowAsync(world.A.Id, Id(uploaded))).ContentHash);
        Assert.Equal(file, _staging.Files[MediaAsset.OriginalBlobName(world.A.Id, Id(uploaded))]);
    }

    // A caller who goes away while the photo is still arriving leaves nothing: no file and no row.
    [Fact]
    public async Task An_upload_cancelled_partway_keeps_nothing()
    {
        var world = await _harness.SeedAsync("muf-cancel");
        using var cancel = new CancellationTokenSource();
        var body = new ScriptedBody(Photo(MediaType.Jpeg, 200_000), chunk: 4_096, beforeRead: (sent, _) =>
        {
            if (sent >= 40_000)
            {
                cancel.Cancel();
            }

            return Task.CompletedTask;
        });

        await using var scope = _harness.In(world.A.Id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>().UploadAsync(
                world.A.Owner,
                new MediaUploadRequest("IMG_0042.jpg"),
                body,
                cancel.Token));

        await AssertNothingKeptAsync(world.A.Id);
    }

    // add-media-feature, the hand-off's "no 547 from a request": every name the validator keeps, the table keeps exactly -
    // the longest one in surrogate pairs included.
    [Fact]
    public async Task Every_name_the_validator_keeps_the_table_keeps_exactly()
    {
        var world = await _harness.SeedAsync("muf-names");
        var astral = string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F34B), MediaLimits.MaxFileNameLength / 2)) + "a";
        var names = ((IEnumerable<object[]>)MediaUploadRequestValidatorTests.Kept).Select(row => (string)row[0]).Append(astral)
            .Append((char)0x200B + string.Empty).Append("  ");

        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var uploaded = Success(await UploadAsync(_harness, world.A.Id, world.A.Owner, name, Photo(MediaType.Png, 100)));
            Assert.Equal(name, (await RowAsync(world.A.Id, Id(uploaded))).FileName);
        }

        Assert.Equal(MediaLimits.MaxFileNameLength, astral.Length);
    }

    internal static Action<IServiceCollection> UseStaging(IMediaStaging staging) =>
        services => services.Replace(ServiceDescriptor.Singleton(staging));

    /// <summary>A file of <paramref name="size"/> bytes that starts as a <paramref name="type"/> does, the rest noise.</summary>
    internal static byte[] Photo(MediaType type, int size)
    {
        byte[] head = type switch
        {
            MediaType.Jpeg => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF\0"u8],
            MediaType.Png => [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, .. "IHDR"u8],
            MediaType.WebP => [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WEBPVP8 "u8],
            MediaType.Heic => [0x00, 0x00, 0x00, 0x18, .. "ftypheic"u8, 0x00, 0x00, 0x00, 0x00, .. "mif1heic"u8],
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
        var file = new byte[size];
        new Random(size).NextBytes(file);
        head.CopyTo(file, 0);
        return file;
    }

    private static Task<Result<MediaUploaded>> UploadAsync(TwoSiteHarness harness, SiteId site, AccountId uploader, string name, byte[] file) =>
        UploadAsync(harness, site, uploader, name, new MemoryStream(file));

    private static async Task<Result<MediaUploaded>> UploadAsync(TwoSiteHarness harness, SiteId site, AccountId uploader, string name, Stream file)
    {
        await using var scope = harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<IMediaUploadFacade>().UploadAsync(
            uploader,
            new MediaUploadRequest(name),
            file,
            CancellationToken.None);
    }

    private static MediaAssetId Id(MediaUploaded uploaded) => new(uploaded.Id);

    private static MediaUploaded Success(Result<MediaUploaded> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    private async Task<MediaAsset> RowAsync(SiteId site, MediaAssetId id)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<int> CountAsync(SiteId site)
    {
        await using var scope = _harness.In(site);
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<MediaAsset>().CountAsync();
    }

    private async Task AssertNothingKeptAsync(SiteId site)
    {
        Assert.DoesNotContain(_staging.Files.Keys, k => k.StartsWith($"{site.Value:D}/", StringComparison.Ordinal));
        Assert.Equal(0, await CountAsync(site));
        Assert.Empty(await ScanMessagesAsync(site));
    }

    // The scans staged on a site (PP6.3); each test seeds sites of its own.
    private async Task<List<OutboxMessage>> ScanMessagesAsync(SiteId site)
    {
        await using var scope = _harness.Scope();
        return await scope.ServiceProvider.GetRequiredService<PantryPressDbContext>().Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Type == MediaScanDueMessage.OutboxType && m.SiteId == site.Value)
            .ToListAsync();
    }

    /// <summary>A save the database never gets: refused before it is sent, every time.</summary>
    private sealed class RefusedSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<MediaAsset>().Any() ? throw new Refused() : ValueTask.FromResult(result);

        public sealed class Refused() : Exception("A save that was refused.");
    }

    /// <summary>Every commit reaches the server and then loses its answer, and nothing retries it.</summary>
    private sealed class LostAnswer : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(
            System.Data.Common.DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) =>
            throw new Lost();

        public sealed class Lost() : Exception("A commit that landed and lost its answer.");
    }

    /// <summary>A body that must not be read: reading it fails the test.</summary>
    private sealed class UnreadableStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The upload was read.");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The upload was read.");
    }
}
