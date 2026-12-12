using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// What one version of a site's page data is built from (ARCH-005, ARCH-006; PP7.1), and the name that follows from it.
/// Pure and deterministic: the same inputs, given in any order, always write the same canonical text and so the same
/// <see cref="Id"/>.
/// <para>
/// Its parts: the <b>page-data schema</b> (<see cref="PageDataSchema.Version"/>), so a schema change moves every version;
/// the <b>site</b>, so a version names one site's page data and no other's, even where two sites have published nothing;
/// the <b>settings</b> (<see cref="SiteSettingsVersion"/>), content-addressed; and the <b>published revisions</b>, one per
/// live post, as a set. A post's published revision pins its recipe revisions, so they need no part of their own.
/// </para>
/// <para>
/// The canonical text is UTF-8, one tagged line per part, each ending in a line feed:
/// <code>
/// pantrypress-page-data-version
/// schema {n}
/// site {site id, 32 lower-case hex}
/// settings {none | 64 lower-case hex}
/// post-revision {revision id, 32 lower-case hex}   (one per revision, in ordinal order)
/// </code>
/// The tags make each line's meaning its own, so a kind of revision added later (a site page's, PP-D18) is a new tag
/// rather than a reading of position. Changing any of this changes every version's name: it is pinned by a golden test
/// and moves only with a reviewed <see cref="PageDataSchema.Version"/> bump.
/// </para>
/// <para>
/// It holds only what the prompt that made it named. What else a build reads - a byline's name, whether a photo is still
/// usable, a post's dates and redirects, the canonical host - is outside it, and PP7.11 decides how those reach the name.
/// </para>
/// </summary>
internal sealed class PageDataVersion
{
    /// <summary>The first line of every canonical text, so this digest is never mistaken for another kind.</summary>
    public const string Header = "pantrypress-page-data-version";

    private readonly byte[] hash;

    /// <summary>
    /// A version of today's schema (<see cref="PageDataSchema.Version"/>). A revision named twice, or an empty id, is a
    /// caller's bug and refused. That each revision is a published one, and the latest of a post that is live, is the
    /// build's to guarantee (PP7.11): a revision id carries neither its kind nor its post.
    /// </summary>
    public PageDataVersion(SiteId site, SiteSettingsVersion settings, IEnumerable<PostRevisionId> publishedRevisions)
    {
        ArgumentNullException.ThrowIfNull(publishedRevisions);
        if (site.Value == Guid.Empty)
        {
            throw new ArgumentException("A page-data version belongs to a site.", nameof(site));
        }

        var revisions = new List<(string Hex, PostRevisionId Id)>();
        var seen = new HashSet<Guid>();
        foreach (var revision in publishedRevisions)
        {
            if (revision.Value == Guid.Empty)
            {
                throw new ArgumentException("A published revision has an id.", nameof(publishedRevisions));
            }

            if (!seen.Add(revision.Value))
            {
                throw new ArgumentException(
                    $"Published revision {revision} is named twice; a version holds each once.", nameof(publishedRevisions));
            }

            revisions.Add((Hex(revision.Value), revision));
        }

        revisions.Sort((left, right) => string.CompareOrdinal(left.Hex, right.Hex));

        SiteId = site;
        Settings = settings;
        PublishedRevisions = revisions.Select(r => r.Id).ToArray();
        CanonicalText = Write(site, settings, revisions);
        hash = SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalText));
        Id = PageDataVersionId.FromHash(hash);
    }

    /// <summary>The site whose page data this is.</summary>
    public SiteId SiteId { get; }

    /// <summary>The settings the version was built from.</summary>
    public SiteSettingsVersion Settings { get; }

    /// <summary>The published revisions, each once, in the order the canonical text writes them.</summary>
    public IReadOnlyList<PostRevisionId> PublishedRevisions { get; }

    /// <summary>The text whose SHA-256 is the version's name.</summary>
    public string CanonicalText { get; }

    /// <summary>The SHA-256 of <see cref="CanonicalText"/>.</summary>
    public ReadOnlySpan<byte> Hash => hash;

    /// <summary>The version's name.</summary>
    public PageDataVersionId Id { get; }

    private static string Write(SiteId site, SiteSettingsVersion settings, List<(string Hex, PostRevisionId Id)> revisions)
    {
        var text = new StringBuilder();
        Line(text, Header);
        Line(text, "schema " + PageDataSchema.Version.ToString(CultureInfo.InvariantCulture));
        Line(text, "site " + Hex(site.Value));
        Line(text, "settings " + settings);
        foreach (var revision in revisions)
        {
            Line(text, "post-revision " + revision.Hex);
        }

        return text.ToString();
    }

    // Always a line feed, never the machine's own line ending, so the text is the same everywhere.
    private static void Line(StringBuilder text, string line) => text.Append(line).Append('\n');

    // An id as 32 lower-case hex digits, the same in every culture.
    private static string Hex(Guid id) => id.ToString("N", CultureInfo.InvariantCulture);
}
