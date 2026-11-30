namespace PantryPress.Domain.Modules.Sites.Contracts;

/// <summary>
/// Whether the site a scope entered asks for Authors' posts to be reviewed before they go live (POST-010, SITE-010; PP5.17),
/// which Posts reads to refuse an Author's publish or schedule and to decide a schedule's time come. It takes no site, so it
/// can never be pointed at another one: a scope that has entered no site is a bug, and throws.
/// </summary>
public interface ISiteReviewPolicy
{
    /// <summary>Whether the entered site asks for review. A site that is not there (deleted since) asks nothing.</summary>
    Task<bool> RequiredForEnteredSiteAsync(CancellationToken cancellationToken);
}
