using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The address a post takes on its site, <c>/{slug}/</c> (POST-007; PP5.6): the one shape, the one way a title becomes
/// one, and the words the site keeps for its own pages. Pure, and the only place a post's address is decided, so what a
/// save checks is what a derived address is. The shaping itself is <see cref="Slugs"/>, shared with a category's or tag's
/// address (PP5.5).
/// <para>
/// An address the blogger sent is only ever checked, never repaired, and never quietly moved: a shape that is not one is a
/// field error, one of the site's own words is a field error naming why, and one another post holds is
/// <c>PostErrors.PostSlugTaken</c>. An address derived from the title is one nobody chose, so a free one is found for it
/// by counting up - the blogger typed a title, not an address, and a second post called the same thing must still be
/// possible to make.
/// </para>
/// </summary>
public static class PostSlugs
{
    /// <summary>The request field a refused address is reported against, under the content's own prefix.</summary>
    public const string Field = "slug";

    /// <summary>How many addresses past the derived one are tried before a save gives up and asks for one.</summary>
    public const int MaxDerivedAttempts = 100;

    public static readonly string InvalidMessage =
        $"Use a web address of 1 to {PostLimits.MaxSlugLength} lowercase letters, numbers, and single hyphens, "
        + "starting and ending with a letter or number.";

    public const string ReservedMessage =
        "Your blog keeps that web address for its own pages. Pick a different one.";

    public const string UnreadableTitleMessage =
        "Add a web address for this post: its title has no letters or numbers we can use in one.";

    /// <summary>
    /// Whether <paramref name="slug"/> is an address a post may hold: 1 to <see cref="PostLimits.MaxSlugLength"/>
    /// lower-case ASCII letters, digits, and single hyphens, with none at either end. The shape is what checks for ASCII,
    /// and it is checked before anything else is done with the address, so no look-alike letter is ever folded into a real
    /// one. The database checks the same shape.
    /// </summary>
    public static bool IsWellFormed(string? slug) => Slugs.IsWellFormed(slug, PostLimits.MaxSlugLength);

    /// <summary>Whether <paramref name="slug"/> is one of the words the site's own pages answer on.</summary>
    public static bool IsReserved(string slug) => ReservedPostSlugs.Holds(slug);

    /// <inheritdoc cref="Slugs.TryDerive"/>
    public static bool TryDerive(string? title, out string slug) =>
        Slugs.TryDerive(title, PostLimits.MaxSlugLength, out slug);

    /// <summary>
    /// The addresses to try, in order, for a post whose address was derived from its title: the derived one, then the same
    /// with <c>-2</c>, <c>-3</c> and so on, skipping any of the site's own words, up to
    /// <see cref="MaxDerivedAttempts"/> of them. Deterministic, and the same sequence every time, so a save that lands on
    /// the second of them is not a different save on a retry.
    /// </summary>
    public static IEnumerable<string> Candidates(string derived)
    {
        ArgumentNullException.ThrowIfNull(derived);
        if (!IsReserved(derived))
        {
            yield return derived;
        }

        for (var suffix = 2; suffix <= MaxDerivedAttempts; suffix++)
        {
            if (Slugs.WithSuffix(derived, suffix, PostLimits.MaxSlugLength) is { } candidate && !IsReserved(candidate))
            {
                yield return candidate;
            }
        }
    }
}
