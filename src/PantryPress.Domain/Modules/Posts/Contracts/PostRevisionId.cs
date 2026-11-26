namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The id of one post revision (POST-003; PP5.4); backend.md: strongly typed ids.</summary>
public readonly record struct PostRevisionId(Guid Value)
{
    public override string ToString() => Value.ToString("D");
}
