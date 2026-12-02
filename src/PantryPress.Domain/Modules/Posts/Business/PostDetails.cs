using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post's row as a caller reads it (PP5.6): the answers the facade builds, in one place, so a post read on its own and
/// a post in the list never disagree about a field they share. Pure.
/// </summary>
internal static class PostDetails
{
    /// <summary>
    /// The whole post, with what its author is called, the words it is filed under, and what the save that answered with
    /// it did to its history.
    /// </summary>
    public static PostDetail From(
        Post post,
        string? authorName,
        IReadOnlyList<PostTermRef> categories,
        IReadOnlyList<PostTermRef> tags,
        PostRevisionSaved? revision)
    {
        ArgumentNullException.ThrowIfNull(post);
        var images = post.Images();
        return new PostDetail(
            post.Id.Value,
            PostVersion.Write(post.Version),
            post.Title,
            post.Slug,
            post.Excerpt,
            Body(post.Body),
            post.AuthorAccountId?.Value,
            authorName,
            post.SeoTitle,
            post.MetaDescription,
            post.CanonicalUrl,
            images.Featured,
            images.Pinnable,
            post.Status,
            post.ScheduledAt,
            post.FirstPublishedAt,
            post.UpdatedOn,
            post.DeletedAt,
            post.ReviewState,
            post.ReviewNote,
            post.ReviewChangedAt,
            categories,
            tags,
            post.CreatedAt,
            post.UpdatedAt,
            revision);
    }

    /// <summary>One post as the editor's list shows it: no body, and none of the words it is filed under.</summary>
    public static PostSummary Summary(PostListed post, string? authorName)
    {
        ArgumentNullException.ThrowIfNull(post);
        return new PostSummary(
            post.Id.Value,
            PostVersion.Write(post.Version),
            post.Title,
            post.Slug,
            post.Excerpt,
            post.AuthorAccountId?.Value,
            authorName,
            post.Status,
            post.ScheduledAt,
            post.FirstPublishedAt,
            post.UpdatedOn,
            post.DeletedAt,
            post.Review,
            post.ReviewChangedAt,
            post.CreatedAt,
            post.UpdatedAt);
    }

    /// <summary>
    /// The stored body as an answer carries it: the canonical JSON exactly as the row holds it, parsed and no more, so what
    /// the editor loads is byte for byte what every revision's hash was taken of. Cloned, so it outlives the document it
    /// was parsed from. A row that is not the canonical writer's output is impossible - only <c>Post.SetBody</c> writes
    /// one - so anything else here is a bug and throws, as reading a stored body does (PP5.4).
    /// </summary>
    public static JsonElement Body(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        using var document = JsonDocument.Parse(stored);
        return document.RootElement.Clone();
    }
}
