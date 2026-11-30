using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostAuthorsFacade"/>
/// <remarks>
/// Posts holds the rule - who may name an author, and so who is offered one - and asks Sites which accounts are active
/// members and Accounts what each is called, each for ids alone. An Author's answer never asks Sites about anyone else.
/// </remarks>
internal sealed class PostAuthorsFacade(
    IValidator<ListPostAuthorsQuery> validator,
    PostCaller caller,
    ISiteActiveMembers members,
    IAccountNames names) : IPostAuthorsFacade
{
    public async Task<Result<PostAuthorPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostAuthorsQuery query,
        CancellationToken cancellationToken)
    {
        if (await validator.CheckAsync(query, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        if (!PostEditor.MayNameAuthor(role.Value))
        {
            return new PostAuthorPage(await NamedAsync([account], cancellationToken), NextCursor: null);
        }

        // The validator read the cursor, so anything that does not read here is a bug, never a page one.
        AccountId? after = query.Cursor is null
            ? null
            : PostAuthorCursor.TryRead(query.Cursor, out var position)
                ? position
                : throw new InvalidOperationException("The list's cursor was not checked.");
        var limit = query.Limit ?? PostAuthorCursor.DefaultLimit;

        // One more than the page, to know whether another follows without a count.
        var found = await members.ListForEnteredSiteAsync(after, limit + 1, cancellationToken);
        var more = found.Count > limit;
        var page = more ? found.Take(limit).ToList() : found;
        return new PostAuthorPage(
            await NamedAsync(page, cancellationToken),
            more ? PostAuthorCursor.After(page[^1]) : null);
    }

    private async Task<IReadOnlyList<PostAuthor>> NamedAsync(
        IReadOnlyList<AccountId> accounts,
        CancellationToken cancellationToken)
    {
        var named = await names.FindNamesAsync(accounts, cancellationToken);
        return [.. accounts.Select(a => new PostAuthor(a.Value, named.GetValueOrDefault(a)))];
    }
}
