using System.Text;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Gateways;

namespace PantryPress.Tests.Media;

// PP6.3 (MED-001, PSEC-006): the gate's rules, which fail closed. Only a clean result for the very bytes uploaded lets a
// photo on; every other result refuses it, a result still to come is waited for an hour from the upload or until the
// outbox's last attempt, and the bytes are the upload only at its exact size and SHA-256.
public sealed class MediaScanRulesTests
{
    private static readonly DateTimeOffset Uploaded = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Clean", null)]
    [InlineData("Pending", null)]
    [InlineData("Malicious", "Malicious")]
    [InlineData("NotChecked", "NotChecked")]
    [InlineData("FileMissing", "FileMissing")]
    [InlineData("99", "NotChecked")]
    public void Every_result_but_clean_or_not_yet_refuses(string kind, string? refusal) =>
        Assert.Equal(
            refusal is null ? null : Enum.Parse<MediaScanRefusal>(refusal),
            MediaScanRules.Refusal(Enum.Parse<MediaScanVerdictKind>(kind)));

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(3_599, false, false)]
    [InlineData(3_600, false, true)]
    [InlineData(86_400, false, true)]
    [InlineData(0, true, true)]
    public void A_photo_is_waited_for_an_hour_or_until_the_last_attempt(int seconds, bool lastAttempt, bool stops) =>
        Assert.Equal(stops, MediaScanRules.StopsWaiting(Uploaded, Uploaded.AddSeconds(seconds), lastAttempt));

    [Fact]
    public void The_bytes_are_the_upload_only_at_its_size_and_hash()
    {
        byte[] hash = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
        byte[] other = [.. hash[..31], 99];

        Assert.True(MediaScanRules.IsTheUploadedFile(10, hash, 10, hash));
        Assert.False(MediaScanRules.IsTheUploadedFile(11, hash, 10, hash));
        Assert.False(MediaScanRules.IsTheUploadedFile(10, other, 10, hash));
        Assert.False(MediaScanRules.IsTheUploadedFile(10, hash[..31], 10, hash));
        Assert.False(MediaScanRules.IsTheUploadedFile(10, [], 10, hash));
    }

    // A clean result always says which version of the file it is about, so the copy can read that version or nothing.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_clean_result_names_its_files_version(string? version) =>
        Assert.ThrowsAny<ArgumentException>(() => MediaScanVerdict.Clean(version!));

    // The test virus is the industry's 68 characters, found anywhere in a file and nowhere else; no source file holds it whole.
    [Fact]
    public void The_test_virus_is_eicars_and_is_found_wherever_it_sits()
    {
        var signature = EicarTestFile.Signature();
        Assert.Equal(68, signature.Length);
        Assert.StartsWith("X5O!P%@AP[4", Encoding.ASCII.GetString(signature), StringComparison.Ordinal);
        Assert.EndsWith("-ANTIVIRUS-TEST-FILE!$H+H*", Encoding.ASCII.GetString(signature), StringComparison.Ordinal);

        Assert.True(EicarTestFile.IsIn(signature));
        Assert.True(EicarTestFile.IsIn([0xFF, 0xD8, .. signature, 0x00]));
        Assert.False(EicarTestFile.IsIn(signature.AsSpan(0, 67)));
        Assert.False(EicarTestFile.IsIn(signature.AsSpan(1)));
        Assert.False(EicarTestFile.IsIn(MediaUploadFacadeTests.Photo(Domain.Modules.Media.Contracts.MediaType.Jpeg, 100_000)));

        var whole = Encoding.ASCII.GetString(signature);
        foreach (var file in Directory.EnumerateFiles(DomainSource.Project.Parent!.FullName, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(whole, File.ReadAllText(file), StringComparison.Ordinal);
        }
    }
}
