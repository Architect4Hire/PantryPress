using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// A photo in a site's media library (MED-001, MED-003; PP6.1). Site-owned and private (PP-D06): the global filter and the
/// save's stamp keep it to its site, and nothing public reads this table. What readers are sent is made from the original
/// and kept apart from it (PP6.5), and a page names a photo through the published revision it was published with (PP-D04).
/// <para>
/// The original is the file exactly as it was uploaded - a HEIC photo included - private and never changed: its name, type,
/// size, and hash are settled when the row is made, and where it is kept is settled once, when the scan passes it. The
/// blogger's words and focal point are theirs to change at any time.
/// </para>
/// <para>
/// One site may hold the same file twice, because two copies may want different words or focal points. The one account it
/// holds is who uploaded it (PP6.2), which erasing that account clears. No foreign key in or out: a module never names
/// another's entities, so what names a photo asks this module about it, and erasing a site lists this table, and its files,
/// itself (PP19.11a).
/// </para>
/// </summary>
public sealed class MediaAsset : ISiteOwned
{
    public MediaAssetId Id { get; init; }

    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    /// <summary>The file's name as it was uploaded, to tell photos apart. Never a path, and never part of a blob's name.</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>What the original's bytes were found to be.</summary>
    public MediaType Type { get; init; }

    /// <summary>The original's size, which counts against the site's storage (MED-005; PP6.8).</summary>
    public long SizeBytes { get; init; }

    /// <summary>
    /// The SHA-256 of the original's bytes. The same file uploaded to two sites has the same hash on both, so it names
    /// nothing across sites: anything keyed by it leads with the site (tenancy.md rule 8).
    /// </summary>
    public byte[] ContentHash { get; init; } = [];

    /// <summary>
    /// Where the original is kept: a blob name in the private originals container, never an address, and always its own
    /// site's and its own (<see cref="OriginalBlobName"/>; tenancy.md rule 8). Set exactly while there is an original to read,
    /// which is once the scan has passed it (<see cref="MediaStatus"/>). Set only by <see cref="Accept"/>.
    /// </summary>
    public string? OriginalBlob { get; private set; }

    /// <summary>
    /// How wide the photo is as it is seen, its orientation applied. Known exactly while it is <see cref="MediaStatus.Ready"/>,
    /// because a file that has not been scanned is never decoded.
    /// </summary>
    public int? Width { get; private set; }

    /// <summary>How tall it is, as <see cref="Width"/>.</summary>
    public int? Height { get; private set; }

    /// <summary>
    /// What the photo shows, for someone who cannot see it, as the blogger wrote it, never trimmed: the words offered where
    /// the photo is used. Each use says its own (POST-002), which is where a photo is called decoration. None until written.
    /// </summary>
    public string? AltText { get; set; }

    /// <summary>The words shown under the photo, as the blogger wrote them, never trimmed.</summary>
    public string? Caption { get; set; }

    /// <summary>Who took the photo or where it is from, as the blogger wrote it, never trimmed.</summary>
    public string? Credit { get; set; }

    /// <summary>
    /// How far across the photo its subject is, in thousandths of its width from the left (<see cref="MediaLimits.FocalScale"/>):
    /// what a crop keeps in view.
    /// </summary>
    public short FocalX { get; set; } = MediaLimits.CenterFocal;

    /// <summary>How far down the photo its subject is, in thousandths of its height from the top.</summary>
    public short FocalY { get; set; } = MediaLimits.CenterFocal;

    /// <summary>How far it has come. Only <see cref="Accept"/>, <see cref="MakeReady"/>, and <see cref="Reject"/> move it.</summary>
    public MediaStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The account that uploaded the photo (PP6.2), so a later rule can tell an Author's own photos apart (SITE-010; PP6.6), or
    /// none for one no person uploaded by hand (the publishing API, an import) and once that account is erased (PP19.11a). Set
    /// once, when the photo is made, and never moved. No foreign key to accounts, as with a recipe's maker.
    /// </summary>
    public AccountId? CreatedByAccountId { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The concurrency token: the database moves it on every update, and a save from a stale read fails.</summary>
    public byte[] Version { get; set; } = [];

    /// <summary>
    /// The name an original is kept under: its site's id, a slash, and its own. It follows from the two ids alone, so a file
    /// can always be found again without the row that pointed at it - by work that only holds the ids, after a refusal has
    /// cleared the pointer, or by a site's folder - and two photos never share one.
    /// </summary>
    public static string OriginalBlobName(SiteId site, MediaAssetId id) => $"{site.Value:D}/{id.Value:D}";

    /// <summary>
    /// The scan passed it (PP6.3) and its original is kept, under <see cref="OriginalBlobName"/>. Only a staged photo: an
    /// original is kept once and never replaced, and a refused photo never comes back.
    /// </summary>
    public void Accept()
    {
        if (Status != MediaStatus.Staged || SiteId == default)
        {
            throw new InvalidOperationException("Only a staged photo that has been saved is accepted.");
        }

        OriginalBlob = OriginalBlobName(SiteId, Id);
        Status = MediaStatus.Accepted;
    }

    /// <summary>It has been read as a photo and may be used (PP6.4, PP6.5). Only an accepted one, with its size as it is seen.</summary>
    public void MakeReady(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (Status != MediaStatus.Accepted)
        {
            throw new InvalidOperationException("Only an accepted photo is made ready.");
        }

        Width = width;
        Height = height;
        Status = MediaStatus.Ready;
    }

    /// <summary>
    /// Refuses it, for good: it has no original and no dimensions any more. The file is still there until it is removed, by
    /// work staged with this same save, which finds it by <see cref="OriginalBlobName"/> (backend.md, the outbox).
    /// </summary>
    public void Reject()
    {
        Status = MediaStatus.Rejected;
        OriginalBlob = null;
        Width = null;
        Height = null;
    }
}
