using PantryPress.Domain.Modules.Accounts.Business;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Accounts.Validation;

namespace PantryPress.Tests.Accounts;

// PP5.19a (POST-004): what a display name may hold. Characters that cannot be seen in source are built from their numbers.
public sealed class DisplayNameRulesTests
{
    private static string Of(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    public static TheoryData<string> Allowed => new()
    {
        "Robin Baker",
        "  Robin  ",
        "O'Brien-Nuñez, Jr.",
        "美味しい",
        "Robin 🍋",

        // A family emoji is joined by zero-width joiners, which are kept beside something to see.
        Of(0x1F469, 0x200D, 0x1F373),

        // Right-to-left names, and the marks beside letters some scripts are written with, need no reordering mark.
        "رُبَيْن",
        Of(0x0627, 0x200C, 0x0644),
        Of(0x1100, 0x1161),
        new string('a', DisplayNameRules.MaxLength),
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void A_name_is_allowed(string name) => Assert.Null(Refusal(name));

    [Fact]
    public void No_name_is_allowed() => Assert.Null(Refusal(null));

    public static TheoryData<string, string> Refused => new()
    {
        { string.Empty, DisplayNameRules.Blank },
        { "   ", DisplayNameRules.Blank },
        { Of(0x00A0, 0x3000), DisplayNameRules.Blank },
        { Of(0x200B, 0x200D, 0xFEFF), DisplayNameRules.Blank },
        { Of(0xFE0F, 0x034F), DisplayNameRules.Blank },
        { Of(0x3164), DisplayNameRules.Blank },
        { Of(0x115F, 0x1160, 0xFFA0, 0x2800), DisplayNameRules.Blank },
        { "Robin" + Of(0x202A), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x202E) + "rekaB", DisplayNameRules.Unreadable },
        { "Robin" + Of(0x2066), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x2069), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x0A) + "Baker", DisplayNameRules.Unreadable },
        { "Robin" + Of(0x09) + "Baker", DisplayNameRules.Unreadable },
        { "Robin" + Of(0x00), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x85), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x2028), DisplayNameRules.Unreadable },
        { "Robin" + Of(0x2029), DisplayNameRules.Unreadable },
        { new string('a', DisplayNameRules.MaxLength + 1), DisplayNameRules.TooLong },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_name_is_refused(string name, string message) => Assert.Equal(message, Refusal(name));

    // Half of a surrogate pair, first or last, alone or reversed. Not theory data: xUnit cannot write one out.
    [Fact]
    public void Half_of_a_surrogate_pair_is_refused()
    {
        var pair = Of(0x1F34B);
        foreach (var name in new[] { "a" + pair[0], pair[1] + "a", $"{pair[1]}{pair[0]}", pair[0].ToString(), "a" + pair[0] + "b" })
        {
            Assert.Equal(DisplayNameRules.Unreadable, Refusal(name));
        }
    }

    private static string? Refusal(string? name)
    {
        var result = new SetAccountProfileRequestValidator().Validate(new SetAccountProfileRequest(name));
        if (result.IsValid)
        {
            return null;
        }

        var failure = Assert.Single(result.Errors);
        Assert.Equal(nameof(SetAccountProfileRequest.DisplayName), failure.PropertyName, ignoreCase: true);
        return failure.ErrorMessage;
    }
}
