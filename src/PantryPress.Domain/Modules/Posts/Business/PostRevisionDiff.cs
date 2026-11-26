using System.Text.Json;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// What changed between two versions of a post (POST-003; PP5.4). Pure and deterministic: the same two snapshots always
/// compare the same way, so a comparison can be golden-tested and cached.
/// <para>
/// Fields are compared exactly - nothing trimmed, no case folded - because the blogger's wording is the thing being
/// compared. The body is compared block by block: two blocks are the same block when their canonical JSON is the same
/// (<see cref="BlockDocumentJson"/>), which compares a whole block - its text, marks, links, and attributes - without any
/// rule of its own to drift from the schema. A longest-common-subsequence match then says which blocks stayed, which
/// arrived, and which went, and a block edited in place comes out as the one that went followed by the one that arrived.
/// Pairing those, and comparing words inside a block, is the screen's (PP5.12).
/// </para>
/// </summary>
internal static class PostRevisionDiff
{
    // The envelope BlockDocumentJson writes around a document, and a node's children: how a single block is taken back out
    // of the one-block document the writer gives.
    private const string Envelope = BlockDocumentSchema.Doc;

    private const string NodeContent = "content";

    public static PostContentDiff Compare(PostSnapshot from, PostSnapshot to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return new PostContentDiff(Fields(from, to), Blocks(from.Body.Blocks, to.Body.Blocks));
    }

    private static IReadOnlyList<PostFieldComparison> Fields(PostSnapshot from, PostSnapshot to) =>
    [
        Field(PostField.Title, from.Title, to.Title),
        Field(PostField.Slug, from.Slug, to.Slug),
        Field(PostField.Excerpt, from.Excerpt, to.Excerpt),
        Field(PostField.SeoTitle, from.SeoTitle, to.SeoTitle),
        Field(PostField.MetaDescription, from.MetaDescription, to.MetaDescription),
        Field(PostField.CanonicalUrl, from.CanonicalUrl, to.CanonicalUrl),
    ];

    private static PostFieldComparison Field(PostField field, string? from, string? to) =>
        new(field, from, to, !string.Equals(from, to, StringComparison.Ordinal));

    private static IReadOnlyList<PostBlockChange> Blocks(IReadOnlyList<Block> from, IReadOnlyList<Block> to)
    {
        var before = Nodes(from);
        var after = Nodes(to);

        // The ends almost always match - a post is edited in the middle - and trimming them keeps the table below small
        // for the common edit. Both lists are capped at BlockDocumentLimits.MaxTopLevelBlocks, so the worst case is
        // bounded whatever the edit.
        var prefix = 0;
        while (prefix < before.Length && prefix < after.Length && Same(before[prefix].Key, after[prefix].Key))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < before.Length - prefix
            && suffix < after.Length - prefix
            && Same(before[^(suffix + 1)].Key, after[^(suffix + 1)].Key))
        {
            suffix++;
        }

        var changes = new List<PostBlockChange>(before.Length + after.Length);
        for (var i = 0; i < prefix; i++)
        {
            changes.Add(new PostBlockChange(PostBlockChangeKind.Unchanged, after[i].Node, i, i));
        }

        Middle(before, after, prefix, suffix, changes);

        for (var i = 0; i < suffix; i++)
        {
            var fromIndex = before.Length - suffix + i;
            var toIndex = after.Length - suffix + i;
            changes.Add(new PostBlockChange(PostBlockChangeKind.Unchanged, after[toIndex].Node, fromIndex, toIndex));
        }

        return changes;
    }

    private static void Middle(
        (string Key, JsonElement Node)[] before,
        (string Key, JsonElement Node)[] after,
        int prefix,
        int suffix,
        List<PostBlockChange> changes)
    {
        var na = before.Length - suffix - prefix;
        var nb = after.Length - suffix - prefix;
        if (na == 0 && nb == 0)
        {
            return;
        }

        // common[i, j] is the longest run of blocks that both lists still share, counting from i in the older and j in the
        // newer. Walking it forwards gives the one diff this method ever gives for the same two lists.
        var common = new int[na + 1, nb + 1];
        for (var i = na - 1; i >= 0; i--)
        {
            for (var j = nb - 1; j >= 0; j--)
            {
                common[i, j] = Same(before[prefix + i].Key, after[prefix + j].Key)
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var (a, b) = (0, 0);
        while (a < na || b < nb)
        {
            if (a < na && b < nb && Same(before[prefix + a].Key, after[prefix + b].Key))
            {
                changes.Add(new PostBlockChange(PostBlockChangeKind.Unchanged, after[prefix + b].Node, prefix + a, prefix + b));
                a++;
                b++;
            }
            else if (a < na && (b == nb || common[a + 1, b] >= common[a, b + 1]))
            {
                // What went comes before what arrived in its place, so a block edited in place reads as one change.
                changes.Add(new PostBlockChange(PostBlockChangeKind.Removed, before[prefix + a].Node, prefix + a, null));
                a++;
            }
            else
            {
                changes.Add(new PostBlockChange(PostBlockChangeKind.Added, after[prefix + b].Node, null, prefix + b));
                b++;
            }
        }
    }

    // One block as the editor writes it, which is both its identity here and what the comparison carries: the canonical
    // bytes of a one-block document, taken back out of the envelope. A single block is a document the schema allows (a
    // test checks every kind), so the writer that stores a body writes it, and no second spelling of a block can exist -
    // to compare against, or to hand a screen.
    private static (string Key, JsonElement Node)[] Nodes(IReadOnlyList<Block> blocks) =>
        [.. blocks.Select(block =>
        {
            using var document = JsonDocument.Parse(BlockDocumentJson.WriteUtf8(new BlockDocument([block])));
            var node = document.RootElement
                .GetProperty(Envelope)
                .GetProperty(NodeContent)[0]
                .Clone();
            return (node.GetRawText(), node);
        })];

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.Ordinal);
}

/// <summary>A comparison's two halves, as <see cref="PostRevisionDiff"/> works them out, before either side is named.</summary>
internal sealed record PostContentDiff(IReadOnlyList<PostFieldComparison> Fields, IReadOnlyList<PostBlockChange> Blocks);
