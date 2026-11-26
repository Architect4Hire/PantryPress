using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// What a category or a tag is when it is made and when it is changed (PP5.5). Pure: the rows a save stages, and whether
/// a change is one at all.
/// </summary>
internal static class PostTermRules
{
    /// <summary>A new word of <paramref name="kind"/>, made now, at the address the save settled.</summary>
    public static PostTerm New(
        PostTermId id,
        PostTermKind kind,
        string name,
        string slug,
        string? description,
        DateTimeOffset now) =>
        new()
        {
            Id = id,
            Kind = kind,
            Name = name,
            Slug = slug,
            Description = description,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>
    /// Writes the change onto <paramref name="term"/>, and says whether it was a change at all: a save holding exactly
    /// what the word already holds writes nothing, so a repeated save neither moves the version nor the time. The name is
    /// compared exactly, letter for letter, because its wording is the blogger's; the slug is left alone when none was
    /// sent.
    /// </summary>
    public static bool Apply(PostTerm term, string name, string? slug, string? description, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(term);
        var address = slug ?? term.Slug;
        if (string.Equals(term.Name, name, StringComparison.Ordinal)
            && string.Equals(term.Slug, address, StringComparison.Ordinal)
            && string.Equals(term.Description, description, StringComparison.Ordinal))
        {
            return false;
        }

        term.Name = name;
        term.Slug = address;
        term.Description = description;
        term.UpdatedAt = now;
        return true;
    }
}
