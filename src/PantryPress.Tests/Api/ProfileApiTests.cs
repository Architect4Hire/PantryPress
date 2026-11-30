using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Modules.Accounts.Contracts;
using static PantryPress.Tests.Api.RegistrationApiTests;

namespace PantryPress.Tests.Api;

// PP5.19a (POST-004): an account's own name, over the API with the real account store.
[Collection(AccountApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ProfileApiTests(AccountApiFixture fixture)
{
    private const string Profile = "/api/v1/account/profile";

    [Fact]
    public async Task The_profile_needs_a_signed_in_caller()
    {
        await AssertProblemAsync(await fixture.Client().GetAsync(Profile), HttpStatusCode.Unauthorized, "sign-in-required");
        await AssertProblemAsync(
            await fixture.Client().PutAsJsonAsync(Profile, new SetAccountProfileRequest("Robin")),
            HttpStatusCode.Unauthorized,
            "sign-in-required");
    }

    [Fact]
    public async Task A_new_account_has_no_name()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());

        Assert.Null((await GetAsync(account)).DisplayName);
    }

    // Kept exactly as typed, spaces, case, and emoji included; changed; and cleared, by null and by leaving it out.
    [Fact]
    public async Task A_name_is_kept_as_typed_changed_and_cleared()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        const string name = "  Robin  O'Nuñez 🍋 ";

        Assert.Equal(name, (await SetAsync(account, name)).DisplayName);
        Assert.Equal(name, (await GetAsync(account)).DisplayName);

        // Case alone is a change of name.
        Assert.Equal("robin", (await SetAsync(account, "robin")).DisplayName);
        Assert.Equal("Robin", (await SetAsync(account, "Robin")).DisplayName);
        Assert.Equal("Robin", (await GetAsync(account)).DisplayName);

        Assert.Null((await SetAsync(account, null)).DisplayName);
        Assert.Null((await GetAsync(account)).DisplayName);

        await SetAsync(account, "Robin");
        using var empty = await fixture.Client(account).PutAsJsonAsync(Profile, new { });
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Null((await GetAsync(account)).DisplayName);
    }

    [Fact]
    public async Task A_name_that_cannot_be_kept_is_refused_at_its_field_and_nothing_moves()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        await SetAsync(account, "Robin");

        foreach (var name in new[] { " ", string.Empty, "Robin\nBaker", new string('a', 101) })
        {
            using var refused = await fixture.Client(account).PutAsJsonAsync(Profile, new SetAccountProfileRequest(name));

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal("validation-failed", problem.RootElement.GetProperty("code").GetString());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("displayName", out _), problem.RootElement.GetRawText());
        }

        Assert.Equal("Robin", (await GetAsync(account)).DisplayName);
    }

    // A body that is not a profile is refused before any of it is read.
    [Theory]
    [InlineData("{\"displayName\":5}")]
    [InlineData("{\"displayName\":[\"Robin\"]}")]
    [InlineData("null")]
    [InlineData("{")]
    public async Task A_body_that_is_not_a_profile_is_refused(string body)
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        await SetAsync(account, "Robin");

        using var refused = await fixture.Client(account).PutAsync(
            Profile,
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("Robin", (await GetAsync(account)).DisplayName);
    }

    // Two changes to one account at once: the second to save is told, and neither writes over the other.
    [Fact]
    public async Task A_change_that_lost_a_race_is_told()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        await using var scope = fixture.Api.Services.CreateAsyncScope();

        // Read in this scope before the other change lands, so what it saves from is stale.
        Assert.NotNull(await scope.ServiceProvider
            .GetRequiredService<PantryPress.Domain.Modules.Accounts.DataLayer.AccountsDataLayer>().FindAsync(account));
        await SetAsync(account, "Robin");

        var lost = await scope.ServiceProvider.GetRequiredService<IAccountProfileFacade>()
            .SetAsync(account, new SetAccountProfileRequest("Sam"), CancellationToken.None);

        Assert.Equal(AccountErrors.ChangedElsewhere, lost.Error);
        Assert.Equal("Robin", (await GetAsync(account)).DisplayName);
    }

    // A name is not a security change: the session it was set with, and every other, stands. A repeat writes nothing.
    [Fact]
    public async Task Setting_a_name_ends_no_session_and_a_repeat_saves_nothing()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        var stamp = await fixture.StampAsync(account);

        using var session = fixture.ForwardedClient(account, stamp);
        using var set = await session.PutAsJsonAsync(Profile, new SetAccountProfileRequest("Robin"));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(stamp, await fixture.StampAsync(account));
        using var other = fixture.ForwardedClient(account, stamp);
        using var read = await other.GetAsync(Profile);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var before = await ConcurrencyStampAsync(account);
        await SetAsync(account, "Robin");
        Assert.Equal(before, await ConcurrencyStampAsync(account));
        await SetAsync(account, "Robin B.");
        Assert.NotEqual(before, await ConcurrencyStampAsync(account));
    }

    // The account is the session's own: a name set by one is nobody else's, and nothing in the body can name another.
    [Fact]
    public async Task A_name_is_the_callers_own()
    {
        var one = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        var two = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        await SetAsync(one, "Robin");

        using var sent = await fixture.Client(two).PutAsJsonAsync(
            Profile,
            new { displayName = "Sam", id = one.Value, accountId = one.Value });

        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("Robin", (await GetAsync(one)).DisplayName);
        Assert.Equal("Sam", (await GetAsync(two)).DisplayName);
    }

    // An account closed as its request ran is told so, rather than named.
    [Fact]
    public async Task An_account_that_is_gone_is_not_found()
    {
        var gone = new AccountId(Guid.NewGuid());

        await AssertProblemAsync(await fixture.Client(gone).GetAsync(Profile), HttpStatusCode.NotFound, AccountErrors.AccountNotFound.Code);
        await AssertProblemAsync(
            await fixture.Client(gone).PutAsJsonAsync(Profile, new SetAccountProfileRequest("Robin")),
            HttpStatusCode.NotFound,
            AccountErrors.AccountNotFound.Code);
    }

    // What a profile answers with: the name, and nothing else of the account.
    [Fact]
    public async Task A_profile_answers_with_the_name_alone()
    {
        var account = await fixture.RegisterAsync(AccountApiFixture.NewEmail());

        using var answer = JsonDocument.Parse(await fixture.Client(account).GetStringAsync(Profile));

        Assert.Equal(["displayName"], answer.RootElement.EnumerateObject().Select(p => p.Name));
    }

    // Names by id (PP5.19): only of the ids asked about, none for an account with no name or no row, and a page at most.
    [Fact]
    public async Task Names_are_read_by_id_and_no_other_way()
    {
        var named = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        var nameless = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        var unasked = await fixture.RegisterAsync(AccountApiFixture.NewEmail());
        var nobody = new AccountId(Guid.NewGuid());
        await SetAsync(named, "Robin");
        await SetAsync(unasked, "Sam");

        var found = await fixture.WithServiceAsync<IAccountNames, IReadOnlyDictionary<AccountId, string>>(
            names => names.FindNamesAsync([named, named, nameless, nobody], CancellationToken.None));
        Assert.Equal([new KeyValuePair<AccountId, string>(named, "Robin")], found);

        var none = await fixture.WithServiceAsync<IAccountNames, IReadOnlyDictionary<AccountId, string>>(
            names => names.FindNamesAsync([], CancellationToken.None));
        Assert.Empty(none);

        var tooMany = Enumerable.Range(0, IAccountNames.MaxAccounts + 1).Select(_ => new AccountId(Guid.NewGuid())).ToList();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fixture.WithServiceAsync<IAccountNames, IReadOnlyDictionary<AccountId, string>>(
                names => names.FindNamesAsync(tooMany, CancellationToken.None)));
    }

    private async Task<AccountProfile> GetAsync(AccountId account) =>
        (await fixture.Client(account).GetFromJsonAsync<AccountProfile>(Profile))!;

    private async Task<AccountProfile> SetAsync(AccountId account, string? name)
    {
        using var response = await fixture.Client(account).PutAsJsonAsync(Profile, new SetAccountProfileRequest(name));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AccountProfile>())!;
    }

    private Task<string?> ConcurrencyStampAsync(AccountId account) =>
        fixture.WithAccountAsync(account, (_, user) => Task.FromResult(user.ConcurrencyStamp));
}
