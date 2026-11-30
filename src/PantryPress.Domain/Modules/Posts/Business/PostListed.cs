using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// One post as the editor's list reads it (PP5.6): every column the list shows and not one more. The body is left out on
/// purpose and read by nothing: a page of a hundred posts' bodies would be the whole blog pulled out of the database and
/// thrown away, and the body can be hundreds of kilobytes of a document nobody asked for
/// (<see cref="BlockDocumentLimits"/>). The site is here only so a test can prove the read answered about the entered
/// site's row.
/// </summary>
internal sealed record PostListed(
    SiteId SiteId,
    PostId Id,
    string Title,
    string Slug,
    string? Excerpt,
    AccountId? AuthorAccountId,
    PostStatus Status,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset? FirstPublishedAt,
    DateTimeOffset? UpdatedOn,
    DateTimeOffset? DeletedAt,
    PostReviewState Review,
    DateTimeOffset? ReviewChangedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    byte[] Version);
