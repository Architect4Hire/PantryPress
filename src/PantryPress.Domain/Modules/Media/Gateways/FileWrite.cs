namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// What keeping a file written once came to: an original (PP6.3) or a normalized copy (PP6.4). Each is written only where
/// nothing is, and never replaced.
/// </summary>
internal enum FileWrite
{
    /// <summary>Written now, from the content given.</summary>
    Written,

    /// <summary>A file was already kept under the name, and was left as it was; the content given was not kept.</summary>
    AlreadyThere,
}
