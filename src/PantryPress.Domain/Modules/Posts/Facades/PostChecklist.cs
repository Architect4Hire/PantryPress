using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// The facts the readiness check reads (POST-006, ACCT-001), gathered the one way the readiness route (PP5.13) and a
/// publish (PP5.14) both gather them, so the checklist a blogger reads and the refusal a publish answers never disagree:
/// the caller's eligibility from Accounts, the cards' recipes from Recipes, and the photos from Media, each through its
/// contract (ARCH-001).
/// </summary>
internal sealed class PostChecklist(IAccountPublishingEligibility eligibility, IRecipeReadiness recipes, PostPhotos photos)
{
    /// <summary>
    /// Whether the caller's own email address lets them publish. An account the check cannot find has no confirmed address
    /// to publish with either. Any other refusal is one Posts has no answer for, so it fails loudly rather than being told
    /// to a blogger as an unconfirmed address; a new refusal gets its own readiness code first.
    /// </summary>
    public async Task<bool> ConfirmedAsync(AccountId account, CancellationToken cancellationToken)
    {
        var answer = await eligibility.CheckAsync(account, cancellationToken);
        if (answer.IsSuccess)
        {
            return true;
        }

        if (answer.Error == AccountErrors.EmailNotVerified || answer.Error == AccountErrors.AccountNotFound)
        {
            return false;
        }

        throw new InvalidOperationException(
            $"Publishing was refused for a reason Posts has no answer for: {answer.Error?.Code}.");
    }

    /// <summary>
    /// The readiness items of <paramref name="post"/> as it stands, its body already read. Recipes is asked only about a
    /// body that has cards, and Media about a post that names photos - its two images or its body's. Recipes runs its own
    /// unit of work, so this is never called under the post's lock.
    /// </summary>
    public async Task<IReadOnlyList<PostReadinessItem>> ItemsAsync(
        Post post,
        BlockDocument body,
        bool confirmed,
        CancellationToken cancellationToken)
    {
        var cards = BlockReferences.Recipes(body);
        var found = cards.Count == 0
            ? []
            : await recipes.CheckAsync([.. cards.Select(id => new RecipeId(id))], cancellationToken);
        var usable = await photos.UsableAsync(post.Images(), body, cancellationToken);
        return PostReadinessCheck.Check(PostReadinessInput.Of(post, body, confirmed, found, usable));
    }
}
