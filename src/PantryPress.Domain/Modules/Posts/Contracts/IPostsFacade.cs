using System.Text.Json;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Contracts;

/// <summary>
/// A site's posts as its members write them (POST-003, POST-004; PP5.6): create, read, list, save the working copy,
/// delete, and put back. Works on the request's site, which the route's site policy entered (tenancy.md rule 4): a post of
/// any other site is no post here, one answer with an unknown id.
/// <para>
/// The posts table is the working copy, the draft a blogger edits (PP-D04). Nothing here publishes: what readers see
/// changes only when a post is published (PP5.14), so saving a published post's working copy never changes a word for a
/// reader, and no call here ever moves a post's status, its schedule, or its first-published date. Every write takes the
/// post's row lock first and moves the post's row, so its version guards the whole post - its words, who it is by, and the
/// categories and tags it is filed under - and a revision never freezes half of an edit.
/// </para>
/// <para>
/// Who may reach a post (SITE-010): an Owner or Editor any of the site's posts; an Author only a post they are the author
/// of, and for them a post of anyone else's is <see cref="PostErrors.PostNotFound"/> - the same answer an id that names
/// nothing gets - because an Author sees only their own posts, and a refusal that said otherwise would tell them the post
/// is there. Their list holds their own posts alone.
/// </para>
/// <para>
/// Every save writes a draft revision in the same transaction (POST-003; PP5.4), so a post's words and its history can
/// never disagree. Saves close together coalesce, and a save that changes nothing writes nothing at all.
/// </para>
/// </summary>
public interface IPostsFacade
{
    /// <summary>
    /// Creates a post from <paramref name="content"/>, as a draft no reader has seen and by the caller unless a byline was
    /// sent. Its address is the one sent, or one
    /// derived from the title - and a derived address another post holds is counted up from until a free one is found,
    /// because the blogger typed a title, not an address. An address the blogger did send is never moved:
    /// <see cref="PostErrors.PostSlugTaken"/>. Otherwise a validation error - a photo the blog may not use included (MED-001;
    /// PP6.1a).
    /// </summary>
    Task<Result<PostDetail>> CreateAsync(
        AccountId account,
        string siteSlug,
        PostContent content,
        CancellationToken cancellationToken);

    /// <summary>
    /// The post's working copy, whole, with the version to send back with the next save, or
    /// <see cref="PostErrors.PostNotFound"/>. A deleted post reads like any other, with the day it was deleted on it, so
    /// the trash can be looked through.
    /// </summary>
    Task<Result<PostDetail>> GetAsync(AccountId account, string siteSlug, PostId post, CancellationToken cancellationToken);

    /// <summary>
    /// The site's posts, most recently edited first, a page at a time: the posts that are not deleted, or the trash,
    /// narrowed by status, by where they stand with the blog's reviewers, by whether the caller is their author, and by
    /// words in the title, all at once. An Author's list holds only their own posts whatever they ask for.
    /// </summary>
    Task<Result<PostSummaryPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostsQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the post's working copy with <see cref="UpdatePostRequest.Content"/>, if the caller may change it, it is
    /// not deleted, and it is still the version the caller read. When the content is exactly what the post already holds
    /// nothing is written, and the post comes back with its current version, so a retried save is safe and an autosave with
    /// nothing new neither moves the version nor grows the history. Otherwise
    /// <see cref="PostErrors.PostNotFound"/>, <see cref="PostErrors.PostDeleted"/>,
    /// <see cref="PostErrors.PostSlugTaken"/>, <see cref="PostErrors.PostChanged"/>, or a validation error - a category or
    /// tag id that is not one of this site's words of that kind included, and a photo the post does not name already that the
    /// blog may not use (MED-001; PP6.1a). Nothing is saved on any of them.
    /// </summary>
    Task<Result<PostDetail>> UpdateAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        UpdatePostRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Puts the post in the trash and frees its web address for another post. Its words, its history, and the words it is
    /// filed under are all kept, and <see cref="RestoreAsync"/> brings it back. Deleting a post that is already in the
    /// trash changes nothing. Only a post no reader sees is deleted - a draft, or one taken down (PP5.14):
    /// <see cref="PostErrors.PostNotDraft"/> for one that is published or on its way, which is unpublished first, or set for
    /// later, whose time is cancelled first (PP5.16).
    /// </summary>
    Task<Result> DeleteAsync(AccountId account, string siteSlug, PostId post, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the post out of the trash, with the words and the filing it had, and answers with the post as it now stands -
    /// its address above all, which the put-back may have had to settle (PP5.21). Putting back a post that is <b>not</b> in
    /// the trash changes nothing, whatever <paramref name="request"/> asks for: a put-back is never a second way to move a
    /// live post's address, which is the editor's own.
    /// <para>
    /// Its address was released when it was deleted, so one has to be settled for it again, the way a save settles one: the
    /// post's own when it is still free, the one <paramref name="request"/> sends, or - when it asks for a new one - the
    /// first free address counting up from the post's own. <see cref="PostErrors.PostSlugTaken"/> when another post holds
    /// the address asked for, and for a put-back that asked for nothing and found its own address taken, which is still
    /// today's answer to a body-less call.
    /// </para>
    /// <para>
    /// A put-back that lands somewhere new writes the draft revision that address change owes, under the same coalescing a
    /// save follows, so the post's words and its history never disagree about where it is. It owes no redirect: the address
    /// a 301 is owed from is the one readers were last shown - the latest published revision's - so a post never published
    /// owes none at all, and one that was gets its redirect when it is next published (POST-007; PP5.15).
    /// </para>
    /// </summary>
    Task<Result<PostDetail>> RestoreAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        RestorePostRequest? request,
        CancellationToken cancellationToken);
}

/// <summary>
/// What a put-back asks for the post's address (POST-007; PP5.21). Every field is optional, and no body at all is the
/// put-back that asks for nothing: the post goes back to its own address, or hears that another post has it.
/// </summary>
/// <param name="Slug">
/// The address to put the post back at, in place of its own: 1 to 100 lower-case ASCII letters, digits, and single
/// hyphens, and not one of the words the blog keeps for its own pages. An address a caller sends is never moved for them -
/// another post holding it is <see cref="PostErrors.PostSlugTaken"/> - and it is accepted even where a redirect of the
/// blog's leads from it, exactly as a save accepts one.
/// </param>
/// <param name="DeriveSlug">
/// True to have the server settle the address instead: the post's own when it is free, and otherwise the first free one
/// counting up from it - <c>lemon-tart</c>, then <c>lemon-tart-2</c>, <c>lemon-tart-3</c> - passing over the blog's own
/// words, the addresses its posts hold, and the ones its redirects lead from. Not to be sent with
/// <paramref name="Slug"/>: one address is settled, by the caller or by the server, never both.
/// </param>
public sealed record RestorePostRequest(string? Slug, bool? DeriveSlug);

/// <summary>
/// The whole of a post as a caller sends it (POST-004; PP5.6). A save replaces the working copy with it, so anything left
/// out is cleared: a title and a body are always sent, and a field sent as nothing is a field emptied on purpose. Values
/// arrive straight from JSON, so a validator treats every one as possibly null. No site id is here, nor anywhere else a
/// client can reach (tenancy.md rule 7).
/// </summary>
/// <param name="Title">
/// Required: the post's title, as the blogger wrote it, up to 200 characters on one line. Stored exactly as sent, never
/// trimmed.
/// </param>
/// <param name="Slug">
/// The post's web address on its blog, <c>/{slug}/</c>: 1 to 100 lower-case ASCII letters, digits, and single hyphens.
/// None to have one made from the title, which is only ever done for a post that has no address yet; a post that has one
/// keeps it unless another is sent.
/// </param>
/// <param name="Excerpt">The summary archives and cards show, up to 500 characters; none for none.</param>
/// <param name="Body">
/// Required: the post's content, <c>{ "version": 1, "doc": … }</c> (POST-001, POST-002). Read again on the server against
/// the block schema, and stored in its one canonical form, so what comes back is not always byte for byte what was sent.
/// </param>
/// <param name="AuthorId">
/// Who the post is by, and whose post it is (SITE-010): the id of an active member of this blog, as <c>post-authors</c>
/// gives it (PP5.19), or whoever the post is already by, member or not. On a <b>new</b> post, none means the caller, because
/// a post somebody writes is theirs; on a <b>save</b>, none means the post carries no byline, so send back what the post was
/// read with unless the byline is being changed on purpose. An Owner or Editor may name any active member; an Author sends
/// none on a new post and may only leave it as it stands after, so a save of theirs that would move it is refused at this
/// field.
/// </param>
/// <param name="SeoTitle">The title for search results and shares when it differs from the post's, up to 100 characters.</param>
/// <param name="MetaDescription">The description search results show, up to 320 characters.</param>
/// <param name="CanonicalUrl">
/// An absolute <c>https://</c> or <c>http://</c> address to name as this page's canonical one instead of its own, for a
/// post first published elsewhere. Checked as a link in the post's body is.
/// </param>
/// <param name="FeaturedImage">
/// The photo readers see first, and the one shares, archives, and the post's recipes in search results show (POST-004;
/// PP6.1b); none for none. Send back what the post was read with unless it is being changed on purpose.
/// </param>
/// <param name="PinnableImage">
/// The tall photo, 2:3, that Pinterest saves for this post (POST-004; PP6.1b); none for none. Send back what the post was
/// read with unless it is being changed on purpose.
/// </param>
/// <param name="CategoryIds">
/// The categories the post is filed under, in the order the blogger chose them, up to 20; each the id of one of this
/// blog's categories, and each once. None or an empty list files it under none.
/// </param>
/// <param name="TagIds">The tags the post carries, in order, up to 50, each the id of one of this blog's tags.</param>
public sealed record PostContent(
    string? Title,
    string? Slug,
    string? Excerpt,
    BlockDocumentInput? Body,
    Guid? AuthorId,
    string? SeoTitle,
    string? MetaDescription,
    string? CanonicalUrl,
    PostImageInput? FeaturedImage,
    PostImageInput? PinnableImage,
    IReadOnlyList<Guid?>? CategoryIds,
    IReadOnlyList<Guid?>? TagIds);

/// <summary>
/// A photo a post shows outside its body, as a caller sends it (POST-004, MED-003; PP6.1b): a photo from this blog's library
/// and this post's own words for it, as a photo in the body has. Checked as the body's photos are (PP6.1a): one the post does
/// not already name must be one this blog may use.
/// </summary>
/// <param name="MediaId">Required: the photo's id in this blog's library.</param>
/// <param name="Alt">
/// This post's words for it, on one line, up to 500 characters: for the featured image, what it shows, for readers who
/// can't see it; for the pinnable image, what Pinterest shows with it. None or empty for none.
/// </param>
public sealed record PostImageInput(Guid? MediaId, string? Alt);

/// <summary>A photo a post shows outside its body, as the post holds it (POST-004; PP6.1b).</summary>
/// <param name="MediaId">The photo's id in this blog's library.</param>
/// <param name="Alt">This post's words for it, exactly as written; empty for none.</param>
public sealed record PostImage(Guid MediaId, string Alt);

/// <summary>A save of a post's working copy (POST-003; PP5.6).</summary>
/// <param name="Version">Required: the post's version exactly as it was read.</param>
/// <param name="Content">Required: the whole post, which replaces the working copy.</param>
public sealed record UpdatePostRequest(string? Version, PostContent? Content);

/// <summary>Which of a site's posts to answer with (PP5.6).</summary>
/// <param name="Limit">How many at most, 1 to 100; none means 50.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the page before, as given; none for the first page.</param>
/// <param name="Deleted">True for the trash; none or false for the posts that are not deleted.</param>
/// <param name="Status">Only the posts with this status; none for any status.</param>
/// <param name="Mine">True for only the posts the caller is the author of; none or false for the blog's.</param>
/// <param name="Search">Text the title contains, as typed, ignoring case and accents, up to 100 characters.</param>
/// <param name="Review">
/// Only the posts at this point with the blog's reviewers (PP5.17): <c>submitted</c> is a reviewer's queue. None for any.
/// </param>
public sealed record ListPostsQuery(
    int? Limit,
    string? Cursor,
    bool? Deleted,
    PostStatus? Status,
    bool? Mine,
    string? Search,
    PostReviewState? Review = null);

/// <summary>A post's working copy, whole (POST-004; PP5.6).</summary>
/// <param name="Id">The post's id, which names it in this blog's post routes.</param>
/// <param name="Version">Its version, to send back unchanged with the next save.</param>
/// <param name="Title">Its title, as the blogger wrote it.</param>
/// <param name="Slug">Its web address on the blog.</param>
/// <param name="Excerpt">Its summary; none when there is none.</param>
/// <param name="Body">
/// Its content, <c>{ "version": 1, "doc": … }</c>, exactly as it is stored: the canonical form of the block document
/// (POST-001), which is what the editor loads and what every revision's hash is taken of.
/// </param>
/// <param name="AuthorId">Who it is by; none for a post with no byline.</param>
/// <param name="AuthorName">
/// What that person is called now (PP5.19), whether or not they still write for this blog; null for a post with no byline,
/// and for someone who has set no name or whose account is closed.
/// </param>
/// <param name="SeoTitle">Its search-result title; none when there is none.</param>
/// <param name="MetaDescription">Its search-result description; none when there is none.</param>
/// <param name="CanonicalUrl">The canonical address named instead of its own; none for its own.</param>
/// <param name="FeaturedImage">Its featured image and its words for it; none for none.</param>
/// <param name="PinnableImage">Its pinnable image and its words for it; none for none.</param>
/// <param name="Status">Where it stands with its readers; only publishing moves it (PP5.14, PP5.16).</param>
/// <param name="ScheduledAt">When it is set to publish (UTC); none unless it is scheduled.</param>
/// <param name="FirstPublishedAt">When it first went live (UTC); none for a post that never has.</param>
/// <param name="UpdatedOn">
/// Its "Updated on" date (UTC): when a publish last changed what readers read on its page - its title, summary, body, or a
/// card's recipe (POST-007). None until the first such change after its first publish; a new address, search wording, or
/// filing alone does not move it, and nor does saving the working copy.
/// </param>
/// <param name="DeletedAt">When it was put in the trash (UTC); none for a post that is not deleted.</param>
/// <param name="Review">
/// Where it stands with the blog's reviewers (POST-010; PP5.17): <c>none</c>, <c>submitted</c> (waiting for an Editor or
/// Owner to approve or return it), or <c>returned</c>.
/// </param>
/// <param name="ReviewNote">What the reviewer wrote when they returned it, as written; none otherwise.</param>
/// <param name="ReviewChangedAt">When it was submitted or returned (UTC); none unless it is one of those.</param>
/// <param name="Categories">The categories it is filed under, in the blogger's order.</param>
/// <param name="Tags">The tags it carries, in the blogger's order.</param>
/// <param name="CreatedAt">When it was made (UTC).</param>
/// <param name="UpdatedAt">When its working copy was last saved (UTC).</param>
/// <param name="Revision">
/// What the save that answered with this did to the post's history (POST-003): a version kept, a save that belongs with
/// the last one, or nothing to keep. None on a read, which writes no history, and none on a put-back that came back to
/// the post's own address, which changed nothing of it; a put-back that landed somewhere new answers as a save does
/// (PP5.21).
/// </param>
public sealed record PostDetail(
    Guid Id,
    string Version,
    string Title,
    string Slug,
    string? Excerpt,
    JsonElement Body,
    Guid? AuthorId,
    string? AuthorName,
    string? SeoTitle,
    string? MetaDescription,
    string? CanonicalUrl,
    PostImage? FeaturedImage,
    PostImage? PinnableImage,
    PostStatus Status,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset? FirstPublishedAt,
    DateTimeOffset? UpdatedOn,
    DateTimeOffset? DeletedAt,
    PostReviewState Review,
    string? ReviewNote,
    DateTimeOffset? ReviewChangedAt,
    IReadOnlyList<PostTermRef> Categories,
    IReadOnlyList<PostTermRef> Tags,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    PostRevisionSaved? Revision);

/// <summary>One of the words a post is filed under, as a post answers with it (PP5.5, PP5.6).</summary>
/// <param name="Id">The word's id, which is what a save sends back.</param>
/// <param name="Name">What the blogger calls it, as written.</param>
/// <param name="Slug">Its address on the blog.</param>
public sealed record PostTermRef(Guid Id, string Name, string Slug);

/// <summary>
/// One of a site's posts in the editor's list (PP5.6). It carries no body, because a page of bodies would be megabytes,
/// and no categories or tags, because the list does not show them; a post read on its own carries both.
/// </summary>
/// <param name="Id">The post's id.</param>
/// <param name="Version">Its version, so a list a blogger acts on needs no second read.</param>
/// <param name="Title">Its title, as written.</param>
/// <param name="Slug">Its web address on the blog.</param>
/// <param name="Excerpt">Its summary; none when there is none.</param>
/// <param name="AuthorId">Who it is by; none for a post with no byline.</param>
/// <param name="AuthorName">What that person is called now, as <see cref="PostDetail.AuthorName"/>.</param>
/// <param name="Status">Where it stands with its readers.</param>
/// <param name="ScheduledAt">When it is set to publish (UTC); none unless it is scheduled.</param>
/// <param name="FirstPublishedAt">When it first went live (UTC); none for a post that never has.</param>
/// <param name="UpdatedOn">Its "Updated on" date (UTC), as <see cref="PostDetail.UpdatedOn"/>; none until one is owed.</param>
/// <param name="DeletedAt">When it was put in the trash (UTC); none for a post that is not deleted.</param>
/// <param name="Review">Where it stands with the blog's reviewers, as <see cref="PostDetail.Review"/>.</param>
/// <param name="ReviewChangedAt">When it was submitted or returned (UTC); none unless it is one of those.</param>
/// <param name="CreatedAt">When it was made (UTC).</param>
/// <param name="UpdatedAt">When it was last saved (UTC), which is the order the list is in.</param>
public sealed record PostSummary(
    Guid Id,
    string Version,
    string Title,
    string Slug,
    string? Excerpt,
    Guid? AuthorId,
    string? AuthorName,
    PostStatus Status,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset? FirstPublishedAt,
    DateTimeOffset? UpdatedOn,
    DateTimeOffset? DeletedAt,
    PostReviewState Review,
    DateTimeOffset? ReviewChangedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A page of a site's posts, most recently edited first.</summary>
/// <param name="Items">The posts.</param>
/// <param name="NextCursor">The cursor of the next page; none on the last.</param>
public sealed record PostSummaryPage(IReadOnlyList<PostSummary> Items, string? NextCursor);
