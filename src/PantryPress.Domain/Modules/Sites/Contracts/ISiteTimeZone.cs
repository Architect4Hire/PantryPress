namespace PantryPress.Domain.Modules.Sites.Contracts;

/// <summary>
/// The time zone of the site a request entered (SITE-001; PP5.16): the IANA id the site holds, validated when it was saved,
/// which another module reads local dates and times in - a post set for later is read in it, never in the browser's zone,
/// and never a guess. It takes no site, so it can never be pointed at another one: a request that has entered no site is a
/// bug, and throws.
/// </summary>
public interface ISiteTimeZone
{
    /// <summary>The entered site's IANA time zone id, such as <c>America/Chicago</c>.</summary>
    Task<string> ForEnteredSiteAsync(CancellationToken cancellationToken);
}
