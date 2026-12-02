using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP6.1b (POST-004, MED-001): which photos a post names, its featured and pinnable images with its body's, and where each is
// told when the blog may not use it - the images first, as the editor lays them out, each id once, and no more told than the
// reader reports of its own, counted after the filter. Pure; the row keeps an image's id and words together.
public sealed class PostImagesTests
{
    private static readonly Guid Featured = Guid.NewGuid();
    private static readonly Guid Pinnable = Guid.NewGuid();
    private static readonly Guid InBody = Guid.NewGuid();

    [Fact]
    public void The_images_come_first_then_the_bodys_photos_each_once()
    {
        var images = new PostImages(new PostImage(Featured, "A slice"), new PostImage(Pinnable, "Pin it"));
        var body = Body(Image(InBody), Image(Featured), new GalleryBlock([Photo(Pinnable), Photo(InBody)]));

        Assert.Equal([Featured, Pinnable, InBody], images.Media(body));
        Assert.Equal([Pinnable, Featured], new PostImages(null, new PostImage(Pinnable, string.Empty)).Media(Body(Image(Featured))));
        Assert.Equal([InBody], PostImages.None.Media(Body(Image(InBody))));
        Assert.Empty(PostImages.None.Media(Body(Paragraph())));

        // Both images may be one photo: it is named once.
        Assert.Equal([Featured], new PostImages(new PostImage(Featured, "A"), new PostImage(Featured, "B")).Media(Body(Paragraph())));
    }

    [Fact]
    public void Each_unusable_photo_is_told_at_its_own_place_under_the_prefix()
    {
        var images = new PostImages(new PostImage(Featured, "A slice"), new PostImage(Pinnable, "Pin it"));
        var body = Body(Image(InBody), Image(Featured));

        Assert.Equal(
            ["content.featuredImage.mediaId", "content.pinnableImage.mediaId", "content.body.doc.content[0].attrs.mediaId", "content.body.doc.content[1].attrs.mediaId"],
            images.UnknownPlaces(body, new HashSet<Guid>(), "content."));
        Assert.Equal(["pinnableImage.mediaId"], images.UnknownPlaces(body, new HashSet<Guid> { Featured, InBody }, string.Empty));
        Assert.Empty(images.UnknownPlaces(body, new HashSet<Guid> { Featured, Pinnable, InBody }, string.Empty));

        var errors = images.Unknown(body, new HashSet<Guid> { InBody }, "content.");
        Assert.Equal(["content.featuredImage.mediaId", "content.pinnableImage.mediaId", "content.body.doc.content[1].attrs.mediaId"], errors.Keys);
        Assert.All(errors.Values, messages => Assert.Equal([PostMessages.UnknownPhoto], messages));
    }

    // The two images count toward the cap like any other place, and the cap is on what is told, never on what is judged.
    [Fact]
    public void The_images_count_toward_what_is_told()
    {
        var images = new PostImages(new PostImage(Featured, "A slice"), null);
        var body = Body([.. Enumerable.Range(0, BlockDocumentLimits.MaxReportedFailures).Select(_ => Image(Guid.NewGuid()))]);

        var errors = images.Unknown(body, new HashSet<Guid>(), string.Empty);

        Assert.Equal(BlockDocumentLimits.MaxReportedFailures, errors.Count);
        Assert.Equal("featuredImage.mediaId", errors.Keys.First());
        Assert.Equal($"body.doc.content[{BlockDocumentLimits.MaxReportedFailures - 2}].attrs.mediaId", errors.Keys.Last());
        Assert.Equal(BlockDocumentLimits.MaxReportedFailures + 1, images.UnknownPlaces(body, new HashSet<Guid>(), string.Empty).Count);
    }

    [Fact]
    public void A_post_keeps_each_image_with_its_words_and_clears_them_together()
    {
        var post = PostRows.NewDraft();
        Assert.Equal(PostImages.None, post.Images());

        var images = new PostImages(new PostImage(Featured, " A slice "), new PostImage(Pinnable, string.Empty));
        post.SetImages(images);

        Assert.Equal(images, post.Images());
        Assert.Equal(
            (new MediaAssetId(Featured), " A slice ", new MediaAssetId(Pinnable), string.Empty),
            (post.FeaturedImageId!.Value, post.FeaturedImageAlt, post.PinnableImageId!.Value, post.PinnableImageAlt));

        post.SetImages(images with { Featured = null });
        Assert.Equal((null, null), (post.FeaturedImageId, post.FeaturedImageAlt));
        Assert.Equal(images.Pinnable, post.Images().Pinnable);
    }

    private static BlockDocument Body(params Block[] blocks) => new(blocks);

    private static ParagraphBlock Paragraph() => new([new TextRun("Zest first.", null, false, false)]);

    private static ImageBlock Image(Guid id) => new(Photo(id));

    private static BlockImage Photo(Guid id) => new(id, "A lemon tart");
}
