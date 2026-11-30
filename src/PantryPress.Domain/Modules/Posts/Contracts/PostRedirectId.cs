namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The id of one redirect from an address a post left (POST-007; PP5.15); backend.md: strongly typed ids.</summary>
public readonly record struct PostRedirectId(Guid Value)
{
    public override string ToString() => Value.ToString("D");
}
