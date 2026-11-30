using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// An address a published post was moved away from, which still leads to it (POST-007; PP5.15): <c>/{FromSlug}/</c> is
/// answered with a 301 to wherever the post is live now. Site-owned and private (PP-D06), under its post by
/// <c>(SiteId, PostId)</c>. It is the minimal redirect table that the redirect manager extends (PP8.9). Readers are answered
/// from page data the Worker builds from it, never from this table: only a publish writes a row, so unlike the working copy
/// it says nothing readers were not already meant to be shown.
/// <para>
/// It names the post, never an address, so a post renamed again and again leaves every old address leading straight to
/// the newest one, and no redirect ever leads to another redirect. Only a publish makes one, at the publish that moves the
/// address readers see - the last published revision's, never the working copy's - and only under its post's lock, so a
/// post's redirects are only ever written by that post's own publishes. A post that takes back an address it left loses
/// its redirect from there, in the same publish.
/// </para>
/// <para>
/// A post live at an address always comes before a redirect from it (PP8.9 serves by that rule): a blogger may give a new
/// post an address an old one left, and from the moment it is live, the new post is what readers get there. A redirect to
/// a post that is not live leads nowhere until it is published again.
/// </para>
/// </summary>
public sealed class PostRedirect : ISiteOwned
{
    public PostRedirectId Id { get; init; }

    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    /// <summary>The address the post left, in a post address's shape.</summary>
    public string FromSlug { get; init; } = string.Empty;

    /// <summary>The post it leads to.</summary>
    public PostId PostId { get; init; }

    /// <summary>When the publish that moved the post made it (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
