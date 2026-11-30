using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Which of a site's posts a list holds (PP5.6): the posts that are not deleted or the trash, narrowed by status, by
/// whether the caller is the author, by text in the title, and by where a post stands with its reviewers (PP5.17), all at
/// once. The search is the caller's text with the white
/// space at its ends left off, and none when nothing is left. How the search is matched in the database is the
/// repository's.
/// <para>
/// Whose posts the caller may see at all is not here: that comes from their role (SITE-010), is decided by the facade, and
/// is never part of what a cursor carries, because nothing a client sends may widen what it reaches.
/// </para>
/// </summary>
public sealed record PostListFilter
{
    private PostListFilter(bool deleted, PostStatus? status, bool mine, string? search, PostReviewState? review)
    {
        Deleted = deleted;
        Status = status;
        Mine = mine;
        Search = search;
        Review = review;
    }

    /// <summary>Every post of the site that is not deleted, unnarrowed.</summary>
    public static PostListFilter All { get; } = new(false, null, false, null, null);

    /// <summary>True for the trash, false for the posts that are not deleted.</summary>
    public bool Deleted { get; }

    /// <summary>The one status asked for; none for any.</summary>
    public PostStatus? Status { get; }

    /// <summary>Whether the caller asked for their own posts alone.</summary>
    public bool Mine { get; }

    /// <summary>Text the title contains, as typed, compared ignoring case and accents; none for any title.</summary>
    public string? Search { get; }

    /// <summary>
    /// The one review state asked for (PP5.17) - <see cref="PostReviewState.Submitted"/> is a reviewer's queue - or none for
    /// any.
    /// </summary>
    public PostReviewState? Review { get; }

    /// <summary>The filter a query asks for. Its search is trimmed; a blank one, or one of only white space, is none.</summary>
    public static PostListFilter From(ListPostsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new(query.Deleted ?? false, query.Status, query.Mine ?? false, NormalizeSearch(query.Search), query.Review);
    }

    /// <summary>The search a list uses for <paramref name="search"/>: trimmed, and none when nothing is left.</summary>
    public static string? NormalizeSearch(string? search) => search?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>
    /// Eight bytes that tell this filter from any other, so a cursor made under one is never read under another and a page
    /// never continues a different list. Not a secret: it only has to differ. The search is compared as sent, so a cursor
    /// asks for the same spelling, case included.
    /// </summary>
    internal ulong Fingerprint()
    {
        var text = new StringBuilder()
            .Append(Deleted ? '1' : '0')
            .Append(Mine ? '1' : '0')
            .Append('\0').Append(Status is { } status ? ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)
            .Append('\0').Append(Search?.Length ?? -1).Append(':').Append(Search)
            .Append(Review is { } review ? "\0r" + ((int)review).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)
            .ToString();
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        return BinaryPrimitives.ReadUInt64BigEndian(hash);
    }
}
