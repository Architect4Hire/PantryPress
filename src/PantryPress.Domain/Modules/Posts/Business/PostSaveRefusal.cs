namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// What a save says when the database refused it and nothing the save can ask explains why (PP5.6): not a taken address,
/// not a word the blog no longer has, not a post that moved. Thrown by the facade's refusal callback and caught by the
/// unit of work, which then lets the database's own failure out with its own stack, so a bug is never dressed up as
/// something a blogger could fix by reloading.
/// <para>
/// It carries no message a caller reads, because no caller ever sees one: it never leaves the module.
/// </para>
/// </summary>
internal sealed class UnexplainedPostSave() : Exception("A post's save was refused by the database for a reason it cannot explain.");
