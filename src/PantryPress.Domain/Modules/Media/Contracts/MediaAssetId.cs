namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// The id of one photo in a site's media library (MED-001; PP6.1); backend.md: strongly typed ids. It is the id a post's
/// photo block names, and it says nothing about which site's it is: whose it is, is asked of this module.
/// </summary>
public readonly record struct MediaAssetId(Guid Value)
{
    public override string ToString() => Value.ToString("D");
}
