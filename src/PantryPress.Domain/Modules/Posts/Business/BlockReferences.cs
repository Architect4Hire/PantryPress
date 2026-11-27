using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The things a post's body points at by id (PP5.6): the recipes its cards name, and the photos its images and galleries
/// name. The reader checks a card is a well-formed id and nothing more (POST-002; PP5.2); that each one is the site's own
/// is the save's, and this is how a save finds them. Pure, and it walks a document the reader has already returned, so
/// every nesting it meets is one the schema allows.
/// </summary>
internal static class BlockReferences
{
    /// <summary>
    /// Every recipe a card in <paramref name="document"/> names, in the order a reader meets them, each once. The reader
    /// already refuses the same recipe twice in one post, so this is a set in practice as well as in name.
    /// </summary>
    public static IReadOnlyList<Guid> Recipes(BlockDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var found = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var card in Walk(document.Blocks).OfType<RecipeCardBlock>())
        {
            if (seen.Add(card.RecipeId))
            {
                found.Add(card.RecipeId);
            }
        }

        return found;
    }

    /// <summary>
    /// Every photo an image or a gallery in <paramref name="document"/> names, in order, each once. Nothing checks these
    /// against the site's own media yet: the media library arrives with PP6.1, and until it does a photo's id names no row
    /// at all (PP5.8 picks from it, PP6.1 is the first prompt that can check one).
    /// </summary>
    public static IReadOnlyList<Guid> Media(BlockDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var found = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var photo in Walk(document.Blocks).SelectMany(Photos))
        {
            if (seen.Add(photo.MediaId))
            {
                found.Add(photo.MediaId);
            }
        }

        return found;
    }

    /// <summary>
    /// The field errors for every recipe card in <paramref name="document"/> naming a recipe that is not one of
    /// <paramref name="owned"/> - unknown, or another site's: one message each, at the JSON path of the card that names it
    /// under <paramref name="prefix"/>, so a blogger is told which card and an id says nothing about whose it is.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> UnknownRecipes(
        BlockDocument document,
        IReadOnlySet<Guid> owned,
        string prefix)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(owned);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var i = 0; i < document.Blocks.Count; i++)
        {
            // Only a top-level block can be a recipe card: a callout holds paragraphs and lists alone (POST-002), so the
            // path a blogger is given is the one the editor can take them to.
            if (document.Blocks[i] is RecipeCardBlock card && !owned.Contains(card.RecipeId))
            {
                errors[$"{prefix}doc.content[{i}].attrs.recipeId"] = [PostMessages.UnknownRecipe];
            }
        }

        return errors;
    }

    private static IEnumerable<BlockImage> Photos(Block block) => block switch
    {
        ImageBlock image => [image.Image],
        GalleryBlock gallery => gallery.Images,
        _ => [],
    };

    // Every block of the document, the ones inside a callout included; a list item's own blocks hold none of these, and a
    // callout is the only block the schema lets hold others.
    private static IEnumerable<Block> Walk(IReadOnlyList<Block> blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;
            if (block is CalloutBlock callout)
            {
                foreach (var inside in Walk(callout.Content))
                {
                    yield return inside;
                }
            }
        }
    }
}
