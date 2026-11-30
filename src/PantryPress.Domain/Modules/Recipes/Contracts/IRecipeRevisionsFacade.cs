using PantryPress.Domain.Managers.Results;

namespace PantryPress.Domain.Modules.Recipes.Contracts;

/// <summary>
/// Freezes a recipe as it is being edited into a revision (RCP-007; PP-D04; PP4.4). The recipe tables are the working copy,
/// the draft a blogger edits; a revision is a copy of it at one moment, written once and never changed or removed, so
/// editing a published recipe changes only the working copy and never what readers were shown. Works on the request's
/// site: the caller has entered it, and a recipe of any other site is no recipe here.
/// </summary>
/// <remarks>
/// Who may freeze a revision, and what publishing asks first - an author's review (POST-010), a confirmed email address
/// (ACCT-001), the readiness check (POST-006) - are the publish use case's to decide (PP5.14), which calls
/// <see cref="PublishForPostAsync"/>.
/// </remarks>
public interface IRecipeRevisionsFacade
{
    /// <summary>
    /// Freezes the recipe as a revision of <see cref="CreateRecipeRevisionRequest.Kind"/>, if it is still the version the
    /// caller read. Success carries the revision: a new one, or - when the latest revision of that kind already holds
    /// exactly this recipe - that one, unchanged, so repeating a call adds nothing. Otherwise
    /// <see cref="RecipeErrors.RecipeNotFound"/>, <see cref="RecipeErrors.RecipeChanged"/> (nothing saved), or a
    /// validation error.
    /// </summary>
    Task<Result<RecipeRevisionCreated>> CreateRevisionAsync(CreateRecipeRevisionRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Freezes each of <paramref name="recipes"/> that is a recipe of the entered site, archived or not, as a
    /// <see cref="RecipeRevisionKind.Published"/> revision as it stands (PP5.14): the recipes a post's cards name, published
    /// with the post. The blogger is publishing the post they see, and the recipe editor saves every pause, so no version is
    /// asked for; each recipe is frozen under its own lock, so what is frozen is one save of it. A recipe whose latest
    /// published revision already holds exactly this is answered that revision, unchanged, so a publish repeated adds
    /// nothing. An id of another site, or of nothing, is simply not in the answer, which comes in the order asked, each once.
    /// <para>
    /// It runs its own unit of work, every recipe in one transaction and locked in id order (so two posts publishing the same
    /// recipes wait rather than deadlock), so it is never called under another module's lock: a publish calls it before
    /// taking the post's.
    /// </para>
    /// </summary>
    Task<IReadOnlyList<RecipePublishedForPost>> PublishForPostAsync(
        IReadOnlyList<RecipeId> recipes,
        CancellationToken cancellationToken);
}

/// <summary>A recipe frozen for a post's publish: the revision, and the readiness of exactly what it froze.</summary>
/// <param name="Revision">The published revision the post pins.</param>
/// <param name="Readiness">What that revision's search result lacks, its empty groups, and whether the recipe is archived.</param>
public sealed record RecipePublishedForPost(RecipeRevisionCreated Revision, RecipeReadiness Readiness);

/// <summary>Freeze a recipe into a revision.</summary>
/// <param name="RecipeId">The recipe, on the request's site.</param>
/// <param name="Kind">A draft save point, or what readers will see.</param>
/// <param name="ExpectedVersion">
/// The recipe's version as the caller read it (its row version, 8 bytes). A recipe changed since is refused, never frozen
/// with edits the caller has not seen.
/// </param>
public sealed record CreateRecipeRevisionRequest(RecipeId RecipeId, RecipeRevisionKind Kind, byte[]? ExpectedVersion);

/// <summary>The revision a freeze ended with.</summary>
/// <param name="Id">The revision's id.</param>
/// <param name="Number">Its number among the recipe's revisions of either kind, from 1.</param>
/// <param name="Kind">Draft or published.</param>
/// <param name="Created">False when the latest revision of this kind already held exactly this recipe, and is returned.</param>
public sealed record RecipeRevisionCreated(RecipeRevisionId Id, int Number, RecipeRevisionKind Kind, bool Created);
