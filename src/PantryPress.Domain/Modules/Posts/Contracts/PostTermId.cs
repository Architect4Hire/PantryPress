namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>The id of one category or tag (POST-004; PP5.5); backend.md: strongly typed ids.</summary>
public readonly record struct PostTermId(Guid Value)
{
    public override string ToString() => Value.ToString("D");
}
