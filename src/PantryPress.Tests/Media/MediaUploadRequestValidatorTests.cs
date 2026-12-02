using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.Validation;

namespace PantryPress.Tests.Media;

// PP6.2: an upload's file name, before a byte of the file is read. Every name the table would refuse (PP6.1's check: a slash
// either way, nothing but spaces) is refused here first, in plain words at fileName, so no request ever meets the database's
// own check; and so is what no name should hold: a control character, a line break, text turned around, half a surrogate pair.
public sealed class MediaUploadRequestValidatorTests
{
    private const char Rlo = (char)0x202E;
    private const char LoneHigh = (char)0xD83C;
    private const char LoneLow = (char)0xDF4B;

    public static TheoryData<string?, string> Refused => new()
    {
        { null, "Give the photo's file name." },
        { string.Empty, "Give the photo's file name." },
        { "   ", "Give the photo's file name." },
        { "\t", "Give the photo's file name." },
        { new string('a', MediaLimits.MaxFileNameLength - 3) + ".jpg", "That file name is too long." },
        { "../../etc/passwd.jpg", "without the folder it's in" },
        { "photos/IMG_0042.jpg", "without the folder it's in" },
        { @"C:\fakepath\IMG_0042.jpg", "without the folder it's in" },
        { @"..\IMG_0042.jpg", "without the folder it's in" },
        { "IMG\0.jpg", "a character we can't keep" },
        { "IMG_0042\r\n.jpg", "a character we can't keep" },
        { "IMG_\u001b[31m.jpg", "a character we can't keep" },
        { "IMG_0042" + (char)0x2028 + ".jpg", "a character we can't keep" },
        { "IMG_0042" + (char)0x2029 + ".jpg", "a character we can't keep" },
        { "photo" + Rlo + "gpj.exe", "a character we can't keep" },
        { "photo" + (char)0x2066 + "gpj.exe", "a character we can't keep" },
        { "photo" + (char)0x200F + ".jpg", "a character we can't keep" },
    };

    public static TheoryData<string> Kept => new()
    {
        "IMG_0042.jpg",
        "a",
        "  lemon tart  .HEIC",
        "photo.jpg.exe",
        "..",
        "tarte au citron, été.jpg",
        "full-width slash \uFF0F is a character, not a folder.jpg",
        "no extension at all",
        new string('a', MediaLimits.MaxFileNameLength),
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_name_that_is_no_name_is_refused_at_its_field(string? name, string message)
    {
        var error = await new MediaUploadRequestValidator().CheckAsync(new MediaUploadRequest(name), CancellationToken.None);

        Assert.NotNull(error);
        Assert.Equal("validation-failed", error.Code);
        var field = Assert.Single(error.Fields);
        Assert.Equal("fileName", field.Key);
        Assert.Contains(message, Assert.Single(field.Value), StringComparison.Ordinal);
    }

    // Half of a surrogate pair, anywhere: a fact, not theory data, because a test runner writes theory data out as text,
    // which no encoder can do with half a pair - it would arrive as a replacement character and test nothing.
    [Fact]
    public async Task Half_a_surrogate_pair_is_refused_anywhere_in_a_name()
    {
        string[] names =
        [
            "tart" + LoneHigh + ".jpg", "tart" + LoneLow + ".jpg", "tart.jpg" + LoneHigh, LoneLow + "tart.jpg",
            "tart" + LoneLow + LoneHigh + ".jpg",
        ];
        foreach (var name in names)
        {
            var error = await new MediaUploadRequestValidator().CheckAsync(new MediaUploadRequest(name), CancellationToken.None);

            Assert.NotNull(error);
            Assert.Contains("a character we can't keep", Assert.Single(error.Fields["fileName"]), StringComparison.Ordinal);
        }

        Assert.Null(await new MediaUploadRequestValidator().CheckAsync(
            new MediaUploadRequest("Kuchen " + LoneHigh + LoneLow + ".png"),
            CancellationToken.None));
    }

    [Theory]
    [MemberData(nameof(Kept))]
    public async Task A_name_is_kept_exactly_as_the_device_called_it(string name) =>
        Assert.Null(await new MediaUploadRequestValidator().CheckAsync(new MediaUploadRequest(name), CancellationToken.None));

    // The longest name the column holds goes through, and one more character is refused: the validator answers before the
    // table could.
    [Fact]
    public async Task The_limit_is_the_columns()
    {
        var validator = new MediaUploadRequestValidator();

        Assert.Null(await validator.CheckAsync(new MediaUploadRequest(new string('b', MediaLimits.MaxFileNameLength)), CancellationToken.None));
        Assert.NotNull(await validator.CheckAsync(new MediaUploadRequest(new string('b', MediaLimits.MaxFileNameLength + 1)), CancellationToken.None));
    }
}
