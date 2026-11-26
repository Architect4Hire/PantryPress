namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The id of one post (POST-004); backend.md: strongly typed ids, minted by the facade that makes the row.</summary>
public readonly record struct PostId(Guid Value)
{
    public override string ToString() => Value.ToString("D");
}
