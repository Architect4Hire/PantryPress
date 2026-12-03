using System.Text;
using Azure.Storage.Blobs;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// A stand-in for the malware scan on a developer's machine (external.md: every provider has a local fake; PP6.3), where no
/// Defender runs: Azurite is no Azure storage account. Registered by the Worker in Development only, so a deployed Worker can
/// never pass a file this way. It reads the staged file and calls it malicious when it holds the EICAR anti-malware test file
/// anywhere - the industry's harmless stand-in for malware, which Defender also reports - and clean otherwise, so a refusal
/// can be seen locally by uploading a photo with the test string inside.
/// <para>
/// A second guard beside the environment: it answers only while the host's store is the local emulator's account
/// (<see cref="EmulatorAccount"/>), so a Worker deployed with its environment set to Development by mistake, against a real
/// account, refuses every scan - each look fails, and the photo stays staged - rather than passing every file.
/// </para>
/// </summary>
internal sealed class DevelopmentMediaScanVerdicts(IMediaStaging staging, BlobServiceClient store) : IMediaScanVerdicts
{
    /// <summary>The storage emulator's well-known account, Azurite's and the Aspire emulator's alike.</summary>
    internal const string EmulatorAccount = "devstoreaccount1";

    public async Task<MediaScanVerdict> ReadAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken)
    {
        if (!string.Equals(store.AccountName, EmulatorAccount, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The development scanner stands in for Defender on the local emulator alone.");
        }

        var read = await staging.OpenAsync(site, asset, expectedVersion: null, cancellationToken);
        if (read.State != StagedFileState.Opened)
        {
            return MediaScanVerdict.FileMissing;
        }

        await using var content = read.Content!;
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        return EicarTestFile.IsIn(copy.GetBuffer().AsSpan(0, (int)copy.Length))
            ? MediaScanVerdict.Malicious
            : MediaScanVerdict.Clean(read.Version!);
    }
}

/// <summary>
/// The EICAR anti-malware test file's 68 characters: harmless, and reported as malware by every scanner, Defender included.
/// Kept in two halves joined at run time - read-only fields, not constants, which the compiler would fold into one literal -
/// so no source file or built assembly holds it whole and the developer's own antivirus never quarantines PantryPress's code.
/// </summary>
internal static class EicarTestFile
{
    private static readonly string FirstHalf = @"X5O!P%@AP[4\PZX54(P^)7CC)7}$";

    private static readonly string SecondHalf = "EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";

    /// <summary>The test string's bytes.</summary>
    public static byte[] Signature() => Encoding.ASCII.GetBytes(FirstHalf + SecondHalf);

    /// <summary>Whether <paramref name="bytes"/> hold the test string anywhere.</summary>
    public static bool IsIn(ReadOnlySpan<byte> bytes) => bytes.IndexOf(Signature()) >= 0;
}
