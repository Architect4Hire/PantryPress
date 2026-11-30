using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// What a publish does to the addresses its post left behind (POST-007; PP5.15). Pure.
/// <para>
/// The address that counts is the one readers were last shown - the latest published revision's - never the working copy's,
/// which can move a hundred times between publishes without a reader ever seeing one of them. So a publish that moves the
/// post from where it was last published leaves a redirect behind there, and a post that comes back to an address it once
/// left loses its redirect from it, since the post itself now answers there. A first publish has nowhere it was before.
/// </para>
/// </summary>
internal static class PostRedirects
{
    /// <summary>
    /// The change a publish at <paramref name="slug"/> makes to the post's own redirects, given the address it was last
    /// published at (none for a post never published) and the addresses its redirects lead from now.
    /// </summary>
    public static PostRedirectPlan Plan(string? previousSlug, string slug, IReadOnlyCollection<string> ownFromSlugs)
    {
        ArgumentNullException.ThrowIfNull(slug);
        ArgumentNullException.ThrowIfNull(ownFromSlugs);
        var held = ownFromSlugs.ToHashSet(StringComparer.Ordinal);
        var add = previousSlug is not null
            && !string.Equals(previousSlug, slug, StringComparison.Ordinal)
            && !held.Contains(previousSlug)
                ? previousSlug
                : null;
        var remove = held.Contains(slug) ? slug : null;
        return new PostRedirectPlan(add, remove);
    }

    /// <summary>The redirect a publish makes from <paramref name="from"/> to its post, its site left to the save's stamp.</summary>
    public static PostRedirect NewRedirect(PostRedirectId id, string from, PostId post, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(from);
        return new PostRedirect { Id = id, FromSlug = from, PostId = post, CreatedAt = now };
    }
}

/// <summary>What a publish does to its post's redirects: at most one made, and at most one taken away.</summary>
/// <param name="Add">The address to lead from to the post, or none.</param>
/// <param name="Remove">The address the post takes back, whose redirect goes, or none.</param>
internal sealed record PostRedirectPlan(string? Add, string? Remove)
{
    public bool IsEmpty => Add is null && Remove is null;
}
