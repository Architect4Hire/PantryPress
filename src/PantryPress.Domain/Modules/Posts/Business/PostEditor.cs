using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The rules of editing a post's working copy (POST-004, SITE-010; PP5.6), which the facade applies under the post's lock.
/// Pure: every decision is a function of what was read, the edit, and the time it was read at. Nothing here does I/O, so
/// whether an id names one of the site's words, and whether an address is free, are asked of the data layer and handed in.
/// </summary>
internal static class PostEditor
{
    /// <summary>
    /// Whether <paramref name="role"/> lets <paramref name="caller"/> reach a post whose author is
    /// <paramref name="author"/> (SITE-010): an Owner or Editor any of the site's posts, an Author only a post they are
    /// the author of. A post with no author - one the publishing API or an import made, or whose author's account is gone
    /// (PP19.11a) - is no Author's.
    /// <para>
    /// Reaching covers reading as well as changing, because an Author sees only their own posts: a post they may not
    /// change they may not read either, and is answered <c>PostErrors.PostNotFound</c>, so no refusal says a post is
    /// there.
    /// </para>
    /// </summary>
    public static bool Reaches(SiteRole role, AccountId caller, AccountId? author) =>
        role is SiteRole.Owner or SiteRole.Editor || (role == SiteRole.Author && author == caller);

    /// <summary>
    /// Whether <paramref name="role"/> lets a save say who a post is by (POST-004): an Owner or Editor may give a post to
    /// any active member of the blog, an Author may not, because the byline is also who the post belongs to and an Author would
    /// otherwise hand their own post away or take someone else's.
    /// </summary>
    public static bool MayNameAuthor(SiteRole role) => role is SiteRole.Owner or SiteRole.Editor;

    /// <summary>
    /// The author a save settles on, or null when the save may not move it. <paramref name="wanted"/> is what the save
    /// sent, and <paramref name="current"/> what the post holds - nothing at all for a post being
    /// <paramref name="creating"/>.
    /// </summary>
    public static bool TrySettleAuthor(
        SiteRole role,
        AccountId caller,
        AccountId? current,
        AccountId? wanted,
        bool creating,
        out AccountId? author)
    {
        // A post somebody writes is theirs: nobody makes one meaning it to carry no byline, and an Owner or Editor hands
        // it on, or clears it, with a save of its own. So this is the one place the caller is the answer.
        if (creating && wanted is null)
        {
            author = caller;
            return true;
        }

        if (MayNameAuthor(role))
        {
            author = wanted;
            return true;
        }

        // An Author's save leaves the byline exactly as it stands: sending their own id and sending nothing are the same
        // save, and anything else would hand their post away or take someone else's.
        if (wanted is null || wanted == current)
        {
            author = current;
            return true;
        }

        author = null;
        return false;
    }

    /// <summary>
    /// Writes <paramref name="edit"/>'s words into the working copy, under <paramref name="slug"/> - the address the save
    /// settled on, which the edit alone cannot decide. The status, the schedule, the first-published date, and the deleted
    /// date are never written here: no save moves where a post stands with its readers (PP5.14, PP5.16). The body goes
    /// through <see cref="Post.SetBody"/>, so what is stored is the canonical form and never a caller's bytes.
    /// </summary>
    public static void Apply(Post post, PostEdit edit, string slug, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(edit);
        post.Title = edit.Title;
        post.Slug = slug;
        post.Excerpt = edit.Excerpt;
        post.AuthorAccountId = edit.Author;
        post.SeoTitle = edit.SeoTitle;
        post.MetaDescription = edit.MetaDescription;
        post.CanonicalUrl = edit.CanonicalUrl;
        post.SetImages(edit.Images);
        post.SetBody(edit.Body);
        post.UpdatedAt = now;
    }

    /// <summary>
    /// Takes <paramref name="post"/> out of the trash at <paramref name="slug"/> - the address the put-back settled on
    /// (PP5.21), its own or another - and nothing else: not its words, not its byline, not what it is filed under, and not
    /// where it stands with its readers. Whether the post moved, and so whether the put-back owes a revision, is what it
    /// answers; putting back is not an edit, so <c>UpdatedAt</c> stays where the last save left it either way.
    /// </summary>
    public static bool PutBack(Post post, string slug)
    {
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(slug);
        var moved = !string.Equals(post.Slug, slug, StringComparison.Ordinal);
        post.Slug = slug;
        post.DeletedAt = null;
        return moved;
    }

    /// <summary>
    /// The rows that file <paramref name="post"/> under the words <paramref name="edit"/> names, in the blogger's order:
    /// the categories counted from 0, then the tags counted from 0, because a position belongs to a kind and the kind is
    /// the word's, not the row's (PP5.5).
    /// </summary>
    public static IReadOnlyList<PostTermLink> Filing(PostId post, PostEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var rows = new List<PostTermLink>(edit.Categories.Count + edit.Tags.Count);
        foreach (var kind in (IReadOnlyList<PostTermId>[])[edit.Categories, edit.Tags])
        {
            for (var position = 0; position < kind.Count; position++)
            {
                rows.Add(new PostTermLink { PostId = post, PostTermId = kind[position], Position = position });
            }
        }

        return rows;
    }

    /// <summary>
    /// The field errors for every category or tag id <paramref name="edit"/> names that is not one of the site's words of
    /// that kind - unknown, another site's, or a word of the other kind: one message, so an id says nothing about anything
    /// the caller cannot read. Keyed by the JSON path of the id under <paramref name="prefix"/>; empty when every word
    /// named is the site's own.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> UnknownTerms(
        PostEdit edit,
        IReadOnlySet<PostTermId> categories,
        IReadOnlySet<PostTermId> tags,
        string prefix)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(tags);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        Check(edit.Categories, categories, PostMessages.CategoryField, PostMessages.UnknownCategory);
        Check(edit.Tags, tags, PostMessages.TagField, PostMessages.UnknownTag);
        return errors;

        void Check(IReadOnlyList<PostTermId> named, IReadOnlySet<PostTermId> held, string field, string message)
        {
            for (var i = 0; i < named.Count; i++)
            {
                if (!held.Contains(named[i]))
                {
                    errors[$"{prefix}{field}[{i}]"] = [message];
                }
            }
        }
    }
}

/// <summary>
/// A post as a save means it, once every part of it has been read and checked: the blogger's text exactly as sent, the
/// body as the block schema read it, its featured and pinnable images (PP6.1b), and the words it is filed under as ids of
/// this site's own. The address is what the
/// caller chose, or null for one to be settled - derived from the title for a new post, kept as it is for a post that has
/// one.
/// </summary>
internal sealed record PostEdit(
    string Title,
    string? Slug,
    string? Excerpt,
    BlockDocument Body,
    AccountId? Author,
    string? SeoTitle,
    string? MetaDescription,
    string? CanonicalUrl,
    PostImages Images,
    IReadOnlyList<PostTermId> Categories,
    IReadOnlyList<PostTermId> Tags);
