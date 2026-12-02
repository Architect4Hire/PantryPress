namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// The photo store could not do what was asked (PP6.2): it was unreachable, timed out after its retries, or refused. The
/// staging gateway's one failure of its own, so no provider type leaves it (external.md). Carries nothing from the provider:
/// its answer may name a blob, and so a site.
/// </summary>
internal sealed class MediaStorageUnavailableException()
    : Exception("The photo store could not be reached, or refused the request.");
