using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// The malware scan's result for a staged file (MED-001, PSEC-006; PP6.3): Defender for Storage in Azure
/// (<see cref="DefenderMediaScanVerdicts"/>), a stand-in on a developer's machine (<see cref="DevelopmentMediaScanVerdicts"/>),
/// and a scripted one in tests. A result is only ever read for a file named by the entered site and a photo's id
/// (<see cref="MediaAsset.OriginalBlobName"/>), never for a name a scan result or a request supplied, so one site's result can
/// never be read as another's.
/// </summary>
internal interface IMediaScanVerdicts
{
    /// <summary>
    /// What the scan says of <paramref name="asset"/>'s staged file on <paramref name="site"/>. A clean result names the
    /// version of the file it is about. The store's own failure is <see cref="MediaStorageUnavailableException"/>, which a
    /// later look tries again.
    /// </summary>
    Task<MediaScanVerdict> ReadAsync(SiteId site, MediaAssetId asset, CancellationToken cancellationToken);
}
