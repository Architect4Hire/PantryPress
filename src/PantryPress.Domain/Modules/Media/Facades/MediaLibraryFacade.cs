using FluentValidation;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Business;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <inheritdoc cref="IMediaLibraryFacade"/>
/// <remarks>
/// A change is decided under the photo's own lock (<c>UPDLOCK, ROWLOCK</c>), which holds until the commit, with its version
/// checked there, so nothing read can change before what is staged is saved; a refusal or an unchanged photo stages nothing.
/// The only lock taken is the photo's, alone, so PP6.1a's order - a post's lock before a photo's - is never at stake. Where a
/// photo is used is asked before that, and locks nothing (<see cref="IPhotoUses"/>). Nothing is audited: a photo's words and
/// deleting one are the blogger's own content, as a post's are.
/// </remarks>
internal sealed class MediaLibraryFacade(
    IValidator<ListMediaQuery> listValidator,
    IValidator<UpdateMediaPhotoRequest> updateValidator,
    MediaLibraryDataLayer data,
    IEnumerable<IPhotoUses> uses,
    ISiteMembershipFacade memberships,
    ISiteContext siteContext,
    IOutbox outbox,
    IClock clock) : IMediaLibraryFacade
{
    public async Task<Result<MediaPhotoPage>> ListAsync(AccountId account, ListMediaQuery query, CancellationToken cancellationToken)
    {
        if (await listValidator.CheckAsync(query, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var filter = MediaListFilter.From(query);

        // The validator read the cursor against this very filter, so one that does not read here is a bug, never page one.
        MediaListPosition? after = query.Cursor is null
            ? null
            : MediaListCursor.TryRead(query.Cursor, filter, out var position)
                ? position
                : throw new InvalidOperationException("The library's cursor was not checked against its filter.");
        var limit = query.Limit ?? MediaLimits.DefaultPhotoPageSize;

        // One more than asked for, so the answer knows whether there is another page without counting the site's photos.
        var rows = await data.ListAsync(filter, filter.Mine ? account : null, after, limit + 1, cancellationToken);
        var page = rows.Count > limit ? rows.Take(limit).ToList() : rows;
        var next = rows.Count > limit
            ? MediaListCursor.After(new MediaListPosition(page[^1].CreatedAt, page[^1].Id), filter)
            : null;
        return new MediaPhotoPage([.. page.Select(Answer)], next);
    }

    public async Task<Result<MediaPhoto>> GetAsync(MediaAssetId photo, CancellationToken cancellationToken) =>
        await data.FindAsync(photo, cancellationToken) is { } row ? Answer(row) : MediaErrors.PhotoNotFound;

    public async Task<Result<MediaPhoto>> UpdateAsync(
        AccountId account,
        string siteSlug,
        MediaAssetId photo,
        UpdateMediaPhotoRequest request,
        CancellationToken cancellationToken)
    {
        if (await updateValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        MediaVersion.TryRead(request.Version, out var expected);
        var altText = MediaPhotoRules.Kept(request.AltText);
        var caption = MediaPhotoRules.Kept(request.Caption);
        var credit = MediaPhotoRules.Kept(request.Credit);
        var focalX = (short)request.FocalX!.Value;
        var focalY = (short)request.FocalY!.Value;

        // The attempt answers the row it saved, tracked, so its answer is read after the commit, with the version the save
        // moved it to; or the refusal it decided.
        var saved = await data.RunAsync<Result<MediaAsset>>(
            async token =>
            {
                if (await data.FindLockedAsync(photo, token) is not { } row)
                {
                    return MediaErrors.PhotoNotFound;
                }

                if (!MediaPhotoRules.CanChange(role.Value, account, row.CreatedByAccountId))
                {
                    return MediaErrors.PhotoNotYours;
                }

                // Sending exactly what the photo holds saves nothing and answers it, whatever version was sent: so a retry
                // without a key, after a save that landed and lost its answer, is never told it conflicts with itself.
                var moved = row.FocalX != focalX || row.FocalY != focalY;
                if (!moved
                    && string.Equals(row.AltText, altText, StringComparison.Ordinal)
                    && string.Equals(row.Caption, caption, StringComparison.Ordinal)
                    && string.Equals(row.Credit, credit, StringComparison.Ordinal))
                {
                    return row;
                }

                // The blogger's own version: the Worker's work on the photo moves its row version but never this, so only
                // another change to these words is a conflict.
                if (expected != row.EditVersion)
                {
                    return MediaErrors.PhotoChanged;
                }

                row.Edit(altText, caption, credit, focalX, focalY);
                row.UpdatedAt = clock.UtcNow;

                // A moved focal point moves the pin readers are sent, whose name carries it (PP6.5): the making is staged again
                // with this save, and makes only what is missing. A photo not ready yet is planned from where its point is when
                // its reading stages the making itself.
                if (moved && row.Status == MediaStatus.Ready)
                {
                    outbox.Enqueue(new MediaDerivativesDueMessage(photo.Value), SiteScope.Current);
                }

                return row;
            },
            cancellationToken);

        return saved.IsSuccess ? Answer(saved.Value) : saved.Error;
    }

    public async Task<Result> DeleteAsync(
        AccountId account,
        string siteSlug,
        MediaAssetId photo,
        CancellationToken cancellationToken)
    {
        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        if (await data.FindAsync(photo, cancellationToken) is not { } found)
        {
            return MediaErrors.PhotoNotFound;
        }

        // Who uploaded a photo never moves, so this holds under the lock below too.
        if (!MediaPhotoRules.CanChange(role.Value, account, found.CreatedByAccountId))
        {
            return MediaErrors.PhotoNotYours;
        }

        var used = await UsesAsync(photo, new PhotoUseViewer(account, MediaPhotoRules.SeesAll(role.Value)), cancellationToken);
        if (used.Count > 0)
        {
            return MediaErrors.PhotoInUse(used);
        }

        var deleted = await data.RunAsync(
            async token =>
            {
                if (await data.FindLockedAsync(photo, token) is not { } row)
                {
                    return false;
                }

                // The files go after the save, through the outbox, if and only if the row went: named from the delivery's
                // site, the id, and the original's hash, which the row no longer holds by then.
                // Twice: now, and again once any making under way has finished with the photo's folder (SecondLook).
                data.StageRemoved(row);
                var removal = new MediaPhotoDeletedMessage(photo.Value, Convert.ToHexStringLower(row.ContentHash));
                outbox.Enqueue(removal, SiteScope.Current);
                outbox.Enqueue(removal, SiteScope.Current, clock.UtcNow + MediaPhotoDeletedMessage.SecondLook);
                return true;
            },
            cancellationToken);

        return deleted ? Result.Success : MediaErrors.PhotoNotFound;
    }

    /// <summary>A photo as the library answers it: never its hash, nor where any file is kept.</summary>
    private static MediaPhoto Answer(MediaAsset row) => new(
        row.Id.Value,
        row.FileName,
        row.Type,
        row.SizeBytes,
        row.Status,
        row.CreatedAt,
        MediaPhotoRules.Told(row.Problem),
        row.Width,
        row.Height,
        row.AltText,
        row.Caption,
        row.Credit,
        row.FocalX,
        row.FocalY,
        row.CreatedByAccountId?.Value,
        row.UpdatedAt,
        MediaVersion.Write(row.EditVersion));

    /// <summary>
    /// Every place the site uses <paramref name="photo"/>, from every module that names photos. A host that registered none
    /// is a bug, never a photo used nowhere: a delete must not be decided by what a host forgot.
    /// </summary>
    private async Task<IReadOnlyList<PhotoUse>> UsesAsync(MediaAssetId photo, PhotoUseViewer viewer, CancellationToken cancellationToken)
    {
        var sources = uses.ToList();
        if (sources.Count == 0)
        {
            throw new InvalidOperationException("No module answers where a photo is used, so no photo can be deleted.");
        }

        var found = new List<PhotoUse>();
        foreach (var source in sources)
        {
            found.AddRange(await source.FindAsync(photo, viewer, cancellationToken));
        }

        return found;
    }

    /// <summary>
    /// The caller's role on the site the route's policy entered (SITE-010). The policy found the membership moments ago in
    /// this request, and the lookup is cached for the request (auth.md), so this asks the database nothing new.
    /// </summary>
    private async Task<Result<SiteRole>> RoleAsync(AccountId account, string siteSlug, CancellationToken cancellationToken)
    {
        if (await memberships.FindAsync(account, siteSlug, cancellationToken) is not { } membership)
        {
            return SiteErrors.SiteNotFound;
        }

        if (membership.SiteId != siteContext.Required)
        {
            throw new InvalidOperationException("The request's site is not the one its route names.");
        }

        return membership.Role;
    }
}
