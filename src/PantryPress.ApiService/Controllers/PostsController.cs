using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// A site's posts (POST-003, POST-004; PP5.6): the working copy each member writes. Every route names its site, and the
/// Author policy decides and enters it (tenancy.md rule 4); a post is named by its id within that site alone, so another
/// site's post is no post here. Who may reach a post is the facade's to decide: an Owner or Editor any of the blog's, an
/// Author only the posts they are the author of - and for an Author anyone else's post is one that is not here, because
/// they see only their own.
/// </summary>
[Route(ApiSurfaces.AdminV1Route)]
[Authorize]
public sealed class PostsController(IPostsFacade posts) : ApiControllerBase
{
    private const string List = "sites/{" + SiteAuthorization.SlugRouteValue + "}/posts";

    // The id is a GUID, so no word of this surface's own beside it is ever read as one.
    private const string One = List + "/{postId:guid}";

    private const string PostIdDescription = "The post's id, as id in the post or the list gives it.";

    private const string PostMissing =
        "post-not-found: no post on this site has that id - unknown, another site's, or, for an author, someone else's - "
        + "one answer.";

    private const string SlugTaken =
        "post-slug-taken: another post of this blog is already at that web address. An address a blogger chose is never "
        + "quietly changed; send a different one.";

    private const string KeyInvalid = "idempotency-key-invalid: the Idempotency-Key is not 1 to 128 visible characters.";

    private const string KeyInUse = "idempotency-key-in-use: the first request with this key is still running.";

    private const string WordGone =
        "A category or tag the save named can also be taken off the blog while the save is running, which is answered the "
        + "same way as an id that was never the blog's: validation-failed, at that id's own place in the list.";

    private const string Fields =
        "errors names each field at its JSON path (title, slug, body.doc.content[2].attrs.href, categoryIds[1], or under "
        + "content. when saving): a missing title or body; text that is too long, only white space, or that holds a line "
        + "break, a control character, or half of a surrogate pair; a web address that is not 1 to 100 lower-case letters, "
        + "digits, and single hyphens, or that is one the blog keeps for its own pages; a title with no letters or digits an "
        + "address could be made from, when none was sent; a canonical address that does not start https:// or http://; an "
        + "authorId that is neither an active member of this blog nor who the post is already by, or one from an author that "
        + "is not who the post is already by, since an author cannot move a byline and sends none on a new post; more than 20 categories or 50 tags, an id that is not one of this blog's words of that kind, or the same "
        + "word twice; a recipe card naming a recipe that is not this blog's own; a featuredImage or pinnableImage with no "
        + "mediaId or an all-zero one, or with alt longer than 500 characters or not on one line; a photo the post does not name already - in its "
        + "body or as either image - that is not one this blog can use - unknown, another blog's, not ready yet, or refused, "
        + "one answer - at its place (featuredImage.mediaId, pinnableImage.mediaId, body.doc.content[2].attrs.mediaId, "
        + "body.doc.content[3].attrs.images[1].mediaId); and anything in the body the block "
        + "schema refuses - an unknown node, mark, or attribute, a block "
        + "where it may not stand, marks repeated or out of order, a link that is not https, http, or mailto, a video not on "
        + "YouTube or Vimeo, or a post past its size limits.";

    private const string Replayed =
        "This answer is replayed for the key it was given, so send the save again with a new Idempotency-Key once what it "
        + "names is put right - a photo that has become ready included.";

    private const string Invalid = "validation-failed: " + Fields + " " + WordGone + " " + Replayed + " " + KeyInvalid;

    private const string Binder =
        "A body whose JSON cannot be read at all is refused before any of this: a value of the wrong JSON kind "
        + "(\"type\": 5, \"content\": {}, \"version\": \"1\"), a broken character in text, or JSON that is not well formed. "
        + "Key case, key order, white space, and a repeated key (the last wins) are settled by the reader, so what is "
        + "stored is the canonical form of the post, not the bytes that were sent.";

    /// <summary>
    /// Creates a post as a draft no reader has seen, by the caller unless a byline was sent, filed under the categories and
    /// tags sent, and keeps its first version in the post's history. Send no web address to have one made from the title.
    /// </summary>
    [HttpPost(List)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostCreate)]
    [EndpointDescription(
        "Send no web address and one is made from the title, counting up until a free one is found; an address that is sent "
        + "is never moved. Send no authorId and the post is the caller's own, because a post somebody writes is theirs; an "
        + "owner or editor may name any active member of the blog instead, as post-authors lists them. If this answer is lost, a retry with the same "
        + "Idempotency-Key gets it again; a retry without one creates a second post, at the next free web address. List the "
        + "blog's posts to find the first. " + Binder)]
    [ProducesResponseType<PostDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = Invalid)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = SlugTaken + " " + KeyInUse)]
    public Task<IActionResult> Create(string siteSlug, PostContent content, CancellationToken cancellationToken) =>
        ForAccount(
            account => posts.CreateAsync(account, siteSlug, content, cancellationToken),
            result => CreatedOr(result, post => $"/{ApiSurfaces.AdminV1Route}/sites/{siteSlug}/posts/{post.Id:D}"));

    /// <summary>
    /// The blog's posts, most recently saved first, a page at a time: the posts that are not deleted, or the trash,
    /// narrowed by status, by whether the caller wrote them, by words in the title, and by where they stand with the blog's
    /// reviewers, all at once. An author's list holds their own posts whatever they ask for.
    /// </summary>
    [HttpGet(List)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostRead)]
    [EndpointDescription(
        "A post saved while the list is being paged moves to the top of it, so it may be missed or shown twice; nothing "
        + "else moves. A cursor names a position in the list it came from and nothing else - not a site, and not who may "
        + "read it - so send the same deleted, status, mine, search, and review with it. review=submitted is the posts "
        + "waiting for an editor or owner to approve or return them.")]
    [ProducesResponseType<PostSummaryPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: limit is not a whole number from 1 to 100; cursor is not one this list wrote, or "
            + "names a different list; status is not one of the five; review is not none, submitted, or returned; deleted "
            + "or mine is not true or false; or search is "
            + "longer than 100 characters once trimmed, or holds a line break or a character we cannot use. errors names "
            + "which.")]
    public Task<IActionResult> ListPosts(
        string siteSlug,
        [FromQuery, Description("How many posts at most, 1 to 100. Missing means 50.")] int? limit,
        [FromQuery, Description("The nextCursor of the page before, as given, with the same filters; missing for the first page.")] string? cursor,
        [FromQuery, Description("True for the posts in the trash; missing or false for the posts that are not deleted.")] bool? deleted,
        [FromQuery, Description("Only the posts with this status: draft, scheduled, publishing, published, or unpublished. Missing for any.")] PostStatus? status,
        [FromQuery, Description("True for only the posts the caller is the author of; missing or false for the blog's.")] bool? mine,
        [FromQuery, Description("Text the title contains, as typed, ignoring case and accents; up to 100 characters. Missing or blank for any title.")] string? search,
        [FromQuery, Description("Only the posts that stand so with the blog's reviewers: none, submitted (waiting for review), or returned. Missing for any.")] PostReviewState? review,
        CancellationToken cancellationToken) =>
        ForAccount(
            account => posts.ListAsync(
                account,
                siteSlug,
                new ListPostsQuery(limit, cursor, deleted, status, mine, search, review),
                cancellationToken),
            OkOr);

    /// <summary>
    /// The post's working copy, whole - its words, who it is by, and the categories and tags it is filed under - with the
    /// version to send back with the next save. A post in the trash reads like any other, with the day it was deleted on
    /// it.
    /// </summary>
    [HttpGet(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [EnableRateLimiting(ApiRateLimits.PostRead)]
    [ProducesResponseType<PostDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    public Task<IActionResult> Get(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        CancellationToken cancellationToken) =>
        ForAccount(account => posts.GetAsync(account, siteSlug, new PostId(postId), cancellationToken), OkOr);

    /// <summary>
    /// Replaces the post's working copy with the whole post sent, if it is still the version the caller read, and keeps a
    /// version in its history. Anything left out is cleared, so send the whole post, as it was read. What readers see
    /// changes only when the post is published.
    /// </summary>
    [HttpPut(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostSave)]
    [EndpointDescription(
        "Send the whole post back as it was read, authorId included: for an owner or an editor a save with no authorId "
        + "clears the byline on purpose, while an author's save leaves the byline as it stands and is refused if it would "
        + "move it. Send an Idempotency-Key with every save: a retry with the same key gets the first answer back. Without "
        + "one, a retry is safe anyway, because sending exactly what the post already holds saves nothing and answers 200 "
        + "with its current version, whatever version was sent. Send the version from the answer with the next save. "
        + "revision says what the save did to the post's history: a version was kept, the save belongs with the last one, "
        + "or the words were already kept. " + Binder)]
    [ProducesResponseType<PostDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: version is missing or not one a post gave, or content is missing; otherwise "
            + Fields + " " + WordGone + " " + Replayed + " " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-changed: the post was changed since this version was read - by someone else, or by this save's "
            + "own first attempt when it was retried without its key; nothing was saved - read it again and try again with "
            + "a new Idempotency-Key, since this answer is replayed for the old one. "
            + "post-deleted: the post is in the trash, whatever the save holds; put it back first. "
            + SlugTaken + " " + KeyInUse)]
    public Task<IActionResult> Update(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        UpdatePostRequest request,
        CancellationToken cancellationToken) =>
        ForAccount(account => posts.UpdateAsync(account, siteSlug, new PostId(postId), request, cancellationToken), OkOr);

    /// <summary>
    /// Puts the post in the trash and frees its web address. Its words, its history, and the words it is filed under are
    /// kept, and putting it back is one request. Deleting a post that is in the trash changes nothing.
    /// </summary>
    [HttpDelete(One)]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostSave)]
    [EndpointDescription(
        "The post goes to the trash: nothing of it is lost, and its web address is free for another post. It is taken out "
        + "of review, and putting it back does not submit it again. Safe to retry: "
        + "deleting a post that is in the trash changes nothing and answers 204 again.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblems.ContentType, Description = KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-not-draft: readers see the post, or soon will - published, on its way, or set for later - so it "
            + "is unpublished, or its scheduled time cancelled, before it is deleted. " + KeyInUse)]
    public Task<IActionResult> Delete(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        CancellationToken cancellationToken) =>
        ForAccount(account => posts.DeleteAsync(account, siteSlug, new PostId(postId), cancellationToken), NoContentOr);

    /// <summary>
    /// Takes the post out of the trash, with the words and the filing it had, at its own web address or at another, and
    /// answers with the post as it now stands. Putting back a post that is not in the trash changes nothing.
    /// </summary>
    [HttpPost(One + "/restore")]
    [Authorize(Policy = SitePolicies.SiteAuthor)]
    [Idempotent]
    [EnableRateLimiting(ApiRateLimits.PostSave)]
    [EndpointDescription(
        "The post comes back with the words and the filing it had, and the answer is the post as it now stands - its "
        + "slug above all, which the put-back may have had to settle. Its address was freed when it went to the trash, so "
        + "send nothing to have it back at its own; send slug to put it back at that address, which is never moved for you; "
        + "or send deriveSlug true to have the first free address counting up from its own - its own, then -2, -3 - passing "
        + "over the words the blog keeps for its own pages, the addresses its posts hold, and the ones its redirects lead "
        + "from. Send one or the other, not both; deriveSlug false says nothing, exactly as leaving it out does. A post "
        + "that was published before owes a redirect from the address readers were last shown, and leaves it behind when "
        + "it is next published, not here. A put-back that lands somewhere new changed one of the post's words, so "
        + "revision says what it kept of it, as a save's answer does; one that comes back where it was keeps nothing. "
        + "Safe to retry: putting back a post that is not in the trash changes nothing, whatever the body asks for, and "
        + "answers the post again. " + Binder)]
    [ProducesResponseType<PostDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed, at slug: a web address that is not 1 to 100 lower-case letters, digits, and "
            + "single hyphens, or that is one the blog keeps for its own pages; both a slug and deriveSlug, since one "
            + "address is settled, by you or by us, never both; or - for a put-back that asked us to settle one - every "
            + "address along the post's own already taken, which asks for one of your own. Send a corrected put-back with "
            + "a new Idempotency-Key, since this answer is replayed for the old one. " + KeyInvalid)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ApiProblems.ContentType, Description = PostMissing)]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "post-slug-taken: another post holds the web address this one asked for - the address it had, when "
            + "the put-back asked for nothing, or the one it sent. Nothing in the trash is edited, so put it back at "
            + "another address instead, or move that other post to a different address - or delete it - and then put this "
            + "one back; either way send the new put-back with a new Idempotency-Key, since this answer is replayed for "
            + "the old one. " + KeyInUse)]
    public Task<IActionResult> Restore(
        string siteSlug,
        [Description(PostIdDescription)] Guid postId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RestorePostRequest? request,
        CancellationToken cancellationToken) =>
        ForAccount(account => posts.RestoreAsync(account, siteSlug, new PostId(postId), request, cancellationToken), OkOr);

    private async Task<IActionResult> ForAccount<TResult>(
        Func<AccountId, Task<TResult>> call,
        Func<TResult, IActionResult> map) =>
        User.TryGetAccountId(out var account) ? map(await call(account)) : Challenge();
}
