using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Tests.Posts;

// PP6.1a (POST-002, MED-001): where a body names photos, and what it is told about the ones its site may not use - each at
// the JSON path the block reader gives that very place, one message whatever is wrong with the id, and no more of them than
// the reader reports of its own.
public sealed class BlockReferencesTests
{
    private static readonly Guid Good = Guid.NewGuid();
    private static readonly Guid Bad = Guid.NewGuid();

    [Fact]
    public void Each_photo_is_named_once_in_the_order_a_reader_meets_them()
    {
        var third = Guid.NewGuid();
        var body = Body(Image(Good), new GalleryBlock([Photo(Bad), Photo(Good)]), Image(third), Image(Bad));

        Assert.Equal([Good, Bad, third], BlockReferences.Media(body));
        Assert.Empty(BlockReferences.Media(Body(Paragraph())));
    }

    [Fact]
    public void Every_place_that_names_an_unusable_photo_is_told_under_the_prefix()
    {
        var body = Body(Paragraph(), Image(Bad), Image(Good), new GalleryBlock([Photo(Good), Photo(Bad)]), Image(Bad));

        var errors = PostImages.None.Unknown(body, new HashSet<Guid> { Good }, "content.");

        Assert.Equal(
            [
                "content.body.doc.content[1].attrs.mediaId",
                "content.body.doc.content[3].attrs.images[1].mediaId",
                "content.body.doc.content[4].attrs.mediaId",
            ],
            errors.Keys);
        Assert.All(errors.Values, messages => Assert.Equal([PostMessages.UnknownPhoto], messages));
        Assert.Empty(PostImages.None.Unknown(body, new HashSet<Guid> { Good, Bad }, "content."));
    }

    // The reader gives a photo's id these very paths, so a blogger is taken to the same place whichever check refused it.
    [Fact]
    public void The_places_are_the_readers_own()
    {
        var (_, failures) = BlockDocumentReaderTests.Read(BlockDocumentReaderTests.Doc(
            BlockDocumentReaderTests.Image("not-an-id"),
            BlockDocumentReaderTests.Gallery(BlockDocumentReaderTests.Id1, "not-an-id")));

        var places = BlockReferences.UnknownPhotoPlaces(
            Body(Image(Bad), new GalleryBlock([Photo(Good), Photo(Bad)])),
            new HashSet<Guid> { Good },
            string.Empty);

        Assert.Equal(failures.Select(f => f.Path), places);
    }

    // No schema lets a callout hold a photo. If one ever did, the check would still find it.
    [Fact]
    public void A_photo_inside_a_callout_is_never_a_way_past_the_check()
    {
        var body = Body(new CalloutBlock(CalloutKind.Note, [Paragraph(), Image(Bad)]));

        Assert.Equal([Bad], BlockReferences.Media(body));
        Assert.Equal(
            ["doc.content[0].content[1].attrs.mediaId"],
            BlockReferences.UnknownPhotoPlaces(body, new HashSet<Guid>(), string.Empty));
    }

    [Fact]
    public void No_more_are_told_than_the_reader_reports()
    {
        var body = Body([.. Enumerable.Range(0, BlockDocumentLimits.MaxReportedFailures + 5).Select(_ => Image(Guid.NewGuid()))]);

        var errors = PostImages.None.Unknown(body, new HashSet<Guid>(), string.Empty);

        Assert.Equal(BlockDocumentLimits.MaxReportedFailures, errors.Count);
        Assert.Equal("body.doc.content[0].attrs.mediaId", errors.Keys.First());
        Assert.Equal($"body.doc.content[{BlockDocumentLimits.MaxReportedFailures - 1}].attrs.mediaId", errors.Keys.Last());
    }

    // The cap is on what is told, never on what is judged: a bad photo after any number of good ones is still found.
    [Fact]
    public void A_bad_photo_past_the_cap_of_good_ones_is_still_told()
    {
        var past = BlockDocumentLimits.MaxReportedFailures + 5;
        var body = Body([.. Enumerable.Repeat(Image(Good), past), Image(Bad)]);

        Assert.Equal([$"body.doc.content[{past}].attrs.mediaId"], PostImages.None.Unknown(body, new HashSet<Guid> { Good }, string.Empty).Keys);
        Assert.Equal([$"doc.content[{past}].attrs.mediaId"], BlockReferences.UnknownPhotoPlaces(body, new HashSet<Guid> { Good }, string.Empty));
    }

    private static BlockDocument Body(params Block[] blocks) => new(blocks);

    private static ParagraphBlock Paragraph() => new([new TextRun("Zest first.", null, false, false)]);

    private static ImageBlock Image(Guid id) => new(Photo(id));

    private static BlockImage Photo(Guid id) => new(id, "A lemon tart");
}
