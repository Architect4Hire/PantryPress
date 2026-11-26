namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>One season: its stable code, which is the address a category takes, and its display name.</summary>
public sealed record SeasonWord(string Code, string Name);

/// <summary>
/// The seasons a blog files posts by (PP5.5), as code-only platform reference data (PP-D06): a list in code, never a
/// table, because nothing stores a season - a site's seasonal categories are ordinary categories of its own once added,
/// which the blogger may then rename or remove. The one list PantryPress offers, so every site starts from the same four.
/// To change it, bump <see cref="Version"/>; never change a code, because a site that took one holds that address.
/// </summary>
public static class Seasons
{
    /// <summary>The list's version.</summary>
    public const int Version = 1;

    /// <summary>The four seasons, in the order a year runs.</summary>
    public static IReadOnlyList<SeasonWord> All { get; } =
    [
        new("spring", "Spring"),
        new("summer", "Summer"),
        new("fall", "Fall"),
        new("winter", "Winter"),
    ];
}
