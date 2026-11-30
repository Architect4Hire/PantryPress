using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostReadinessFacade"/>
/// <remarks>
/// Reach is decided through <see cref="PostCaller"/> and <see cref="PostEditor.Reaches"/>, exactly as a read of the post
/// decides it. Then the facts are gathered by <see cref="PostChecklist"/>, as a publish gathers them, and everything else
/// is <see cref="PostReadinessCheck"/>'s, which is pure. Nothing is written, audited, or sent through the outbox.
/// </remarks>
internal sealed class PostReadinessFacade(
    PostsDataLayer data,
    PostCaller caller,
    PostChecklist checklist) : IPostReadinessFacade
{
    public async Task<Result<PostReadiness>> CheckAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        CancellationToken cancellationToken)
    {
        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        if (await data.FindAsync(post, cancellationToken) is not { } row
            || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
        {
            // One answer for a post that is not here and one this Author may not see (SITE-010, tenancy.md).
            return PostErrors.PostNotFound;
        }

        if (row.DeletedAt is not null)
        {
            return PostErrors.PostDeleted;
        }

        var confirmed = await checklist.ConfirmedAsync(account, cancellationToken);
        var items = await checklist.ItemsAsync(row, BlockDocumentJson.Read(row.Body), confirmed, cancellationToken);
        return new PostReadiness(row.Id.Value, PostVersion.Write(row.Version), PostReadinessCheck.IsReady(items), items);
    }
}
