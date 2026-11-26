namespace PantryPress.Domain.Modules.Posts.Business;

// How the unit of work's saves of a category or a tag end (PP5.5). The module's own vocabulary rather than the
// repositories', so a facade answers them without naming anything below its data layer (as Sites does, PP2.14).

/// <summary>How a save of a category or a tag ended (PP5.5), once the database has had its say.</summary>
internal enum PostTermSaveOutcome
{
    /// <summary>Saved: by this save, or by a retry of it whose first commit had landed.</summary>
    Saved,

    /// <summary>Another word of the same kind holds the address, so nothing was saved.</summary>
    SlugTaken,

    /// <summary>The word changed since it was read, so nothing was saved.</summary>
    Changed,

    /// <summary>The word is no longer there - removed since it was read - so nothing was saved.</summary>
    Gone,
}
