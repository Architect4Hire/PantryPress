using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP6.7 (MED-004): where a post names a photo, as the uses index holds it, which is pure. A working copy names a photo as each
// image and once in its body however many times it appears; a published revision names everything it shows readers, as
// one place; and a write of one kind of place never touches the other's rows. PostPhotoUsesIndexTests holds the facades to it.
public sealed class PostPhotoUsePlacesTests
{
    private static readonly Guid One = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Two = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid Three = Guid.Parse("30000000-0000-0000-0000-000000000003");

    [Fact]
    public void A_working_copy_names_each_image_and_its_bodys_photos_once()
    {
        var body = new BlockDocument(
        [
            new ImageBlock(new BlockImage(One, "Tart")),
            new GalleryBlock([new BlockImage(Two, "Slice"), new BlockImage(One, "Tart again")]),
            new ParagraphBlock([new TextRun($"See {Three:D}", $"https://example.com/{Three:D}", false, false)]),
        ]);

        var placed = PostPhotoUsePlaces.WorkingCopy(new PostImages(new PostImage(One, "Tart"), new PostImage(Two, "Pin")), body);

        Assert.Equal(
            new[]
            {
                new PostPhotoPlacement(One, PostPhotoPlace.FeaturedImage),
                new PostPhotoPlacement(Two, PostPhotoPlace.PinnableImage),
                new PostPhotoPlacement(One, PostPhotoPlace.Body),
                new PostPhotoPlacement(Two, PostPhotoPlace.Body),
            }.ToHashSet(),
            placed);
    }

    [Fact]
    public void A_post_that_names_no_photo_has_no_places()
    {
        Assert.Empty(PostPhotoUsePlaces.WorkingCopy(PostImages.None, new BlockDocument([new ParagraphBlock([])])));
    }

    // Everything a published revision shows - the body's photos and both images - is one place, Published, each photo once.
    [Fact]
    public void A_published_revision_names_what_it_shows_as_published()
    {
        var words = PostSnapshot.Of(PostRows.NewPost());
        var shown = PostPhotoUsePlaces.Published(new PublishedPostSnapshot(
            words,
            [],
            [],
            [],
            [One, Two],
            new PostImages(new PostImage(Two, "Featured"), new PostImage(Three, "Pin"))));

        Assert.Equal(
            new[] { One, Two, Three }.Select(id => new PostPhotoPlacement(id, PostPhotoPlace.Published)).ToHashSet(),
            shown);

        // A format 2 revision holds no images, which reads as neither.
        Assert.Equal(
            [new PostPhotoPlacement(One, PostPhotoPlace.Published)],
            PostPhotoUsePlaces.Published(new PublishedPostSnapshot(words, [], [], [], [One], PostImages.None)));
    }

    // A save writes the working copy's places and leaves the published ones; a publish the reverse.
    [Fact]
    public void A_write_of_one_kind_of_place_leaves_the_others_rows()
    {
        var existing = new[]
        {
            new PostPhotoPlacement(One, PostPhotoPlace.Body),
            new PostPhotoPlacement(Two, PostPhotoPlace.FeaturedImage),
            new PostPhotoPlacement(One, PostPhotoPlace.Published),
        };

        var save = PostPhotoUsePlaces.Plan(
            existing,
            new HashSet<PostPhotoPlacement> { new(One, PostPhotoPlace.Body), new(Three, PostPhotoPlace.Body) },
            PostPhotoUsePlaces.WorkingCopyPlaces);
        Assert.Equal([new PostPhotoPlacement(Three, PostPhotoPlace.Body)], save.Add);
        Assert.Equal([new PostPhotoPlacement(Two, PostPhotoPlace.FeaturedImage)], save.Remove);

        var takenDown = PostPhotoUsePlaces.Plan(existing, new HashSet<PostPhotoPlacement>(), PostPhotoUsePlaces.PublishedPlaces);
        Assert.Empty(takenDown.Add);
        Assert.Equal([new PostPhotoPlacement(One, PostPhotoPlace.Published)], takenDown.Remove);

        // Nothing changed is nothing written.
        var same = PostPhotoUsePlaces.Plan(existing, new HashSet<PostPhotoPlacement> { new(One, PostPhotoPlace.Published) }, PostPhotoUsePlaces.PublishedPlaces);
        Assert.Empty(same.Add);
        Assert.Empty(same.Remove);
    }

    [Fact]
    public void A_write_never_names_a_place_outside_its_kind()
    {
        Assert.Throws<ArgumentException>(() => PostPhotoUsePlaces.Plan(
            [],
            new HashSet<PostPhotoPlacement> { new(One, PostPhotoPlace.Published) },
            PostPhotoUsePlaces.WorkingCopyPlaces));
    }

    // The stored numbers never change, and each maps to the wire's own name.
    [Fact]
    public void Each_place_keeps_its_number_and_is_told_by_its_wire_name()
    {
        Assert.Equal([1, 2, 3, 4], Enum.GetValues<PostPhotoPlace>().Select(p => (int)p));
        Assert.Equal(
            [PhotoUsePlace.FeaturedImage, PhotoUsePlace.PinnableImage, PhotoUsePlace.Body, PhotoUsePlace.Published],
            Enum.GetValues<PostPhotoPlace>().Select(PostPhotoUsePlaces.Told));
    }
}
