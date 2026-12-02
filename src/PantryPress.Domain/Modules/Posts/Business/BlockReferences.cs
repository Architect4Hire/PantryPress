using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The things a post's body points at by id (PP5.6): the recipes its cards name, and the photos its images and galleries
/// name. The reader checks each is a well-formed id and nothing more (POST-002; PP5.2); that it is the site's own to use is
/// checked where a save, a restore, and a publish are made, and this is how they find them. Pure, and it walks a document
/// the reader has already returned, so every nesting it meets is one the schema allows.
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
    /// Every photo an image or a gallery in <paramref name="document"/> names, in order, each once: what a published revision
    /// freezes as the body's photos. Which photos a post names in all, its two images included, is
    /// <see cref="PostImages.Media"/>.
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

    /// <summary>
    /// The JSON path of every photo in <paramref name="document"/> that is not one of <paramref name="accepted"/> - unknown,
    /// another site's, not ready, or refused - under <paramref name="prefix"/>, in the order a reader meets them. Every photo
    /// is judged, however many there are. A post's own two images are <see cref="PostImages"/>'s, which tells these after
    /// them.
    /// </summary>
    public static IReadOnlyList<string> UnknownPhotoPlaces(
        BlockDocument document,
        IReadOnlySet<Guid> accepted,
        string prefix)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(accepted);
        return
        [
            .. PhotoPlaces(document.Blocks, $"{prefix}doc.content")
                .Where(place => !accepted.Contains(place.MediaId))
                .Select(place => place.Path),
        ];
    }

    // Every place Photos finds one, each with its path: the blocks inside a callout too, which hold no photo today, so a schema
    // that one day lets them is never a way past the check.
    private static IEnumerable<(Guid MediaId, string Path)> PhotoPlaces(IReadOnlyList<Block> blocks, string path)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var at = $"{path}[{i}]";
            switch (blocks[i])
            {
                case ImageBlock image:
                    yield return (image.Image.MediaId, $"{at}.attrs.mediaId");
                    break;
                case GalleryBlock gallery:
                    for (var g = 0; g < gallery.Images.Count; g++)
                    {
                        yield return (gallery.Images[g].MediaId, $"{at}.attrs.images[{g}].mediaId");
                    }

                    break;
                case CalloutBlock callout:
                    foreach (var inside in PhotoPlaces(callout.Content, $"{at}.content"))
                    {
                        yield return inside;
                    }

                    break;
            }
        }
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
