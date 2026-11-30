using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Accounts.Business;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.MigrationService;
using PantryPress.Tests.TwoSite;

namespace PantryPress.Tests.Persistence;

// PP5.19a: an account's display name against the schema the migration service applies. It comes back exactly, is none or
// not blank, is refused past its limit rather than cut, and rolling the migration back refuses while anyone has one.
[Trait("Category", "Integration")]
[Collection(MigratedDatabase.CollectionName)]
public sealed class AccountDisplayNameSchemaTests(MigratedDatabase database) : IAsyncLifetime
{
    private const int CheckViolation = 547;
    private const int RollbackRefused = 51028;

    private TwoSiteHarness _harness = null!;

    public async Task InitializeAsync() => _harness = await TwoSiteHarness.CreateAsync(database);

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public void The_column_holds_the_rules_limit_and_may_be_empty()
    {
        using var db = new PantryPressDesignTimeFactory().CreateDbContext([]);
        var name = db.Model.FindEntityType(typeof(ApplicationUser))!.FindProperty(nameof(ApplicationUser.DisplayName))!;

        Assert.True(name.IsNullable);
        Assert.Equal(DisplayNameRules.MaxLength, name.GetMaxLength());
        Assert.Empty(name.GetContainingIndexes());
    }

    [Theory]
    [InlineData("  Robin  O'Nuñez 🍋 ")]
    [InlineData("robin")]
    [InlineData(null)]
    public async Task A_name_comes_back_exactly(string? name)
    {
        var account = await AddAsync(name);

        await using var scope = _harness.Scope();
        Assert.Equal(
            name,
            await Db(scope).Set<ApplicationUser>().AsNoTracking().Where(u => u.Id == account.Value).Select(u => u.DisplayName).SingleAsync());
    }

    [Theory]
    [InlineData("N''")]
    [InlineData("N'   '")]
    public async Task A_blank_name_is_refused(string sql)
    {
        var account = await AddAsync("Robin");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(account, sql));

        Assert.Equal(CheckViolation, error.Number);
        Assert.Contains(ApplicationUserConfiguration.DisplayNameConstraintName, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_past_its_limit_is_refused_not_cut()
    {
        var account = await AddAsync(null);
        await UpdateAsync(account, $"REPLICATE(N'a', {DisplayNameRules.MaxLength})");

        var error = await Assert.ThrowsAsync<SqlException>(() => UpdateAsync(account, $"REPLICATE(N'a', {DisplayNameRules.MaxLength + 1})"));

        Assert.Contains(error.Number, new[] { 2628, 8152 });
    }

    // Both sides of the guard, inside transactions that are rolled back, so the shared database keeps its names.
    [Fact]
    public async Task Rolling_back_refuses_while_anyone_has_a_name()
    {
        var guard = Assert.IsType<SqlOperation>(new PantryPress.MigrationService.Migrations.AccountDisplayName().DownOperations[0]);
        Assert.Contains("[AspNetUsers] WITH (TABLOCKX, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        await AddAsync("Robin");

        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteSqlRawAsync(guard.Sql));
            Assert.Equal(RollbackRefused, error.Number);
            await transaction.RollbackAsync();
        }

        await using (var scope = _harness.Scope())
        {
            var db = Db(scope).Database;
            await using var transaction = await db.BeginTransactionAsync();
            await db.ExecuteSqlRawAsync("UPDATE [AspNetUsers] SET [DisplayName] = NULL");
            await db.ExecuteSqlRawAsync(guard.Sql);
            await transaction.RollbackAsync();
        }
    }

    private async Task<AccountId> AddAsync(string? name)
    {
        var account = TwoSiteHarness.NewAccount();
        await _harness.ChangeAsync(db => db.Add(AccountRows.NewAccount(account, name)));
        return account;
    }

    private async Task UpdateAsync(AccountId account, string sql)
    {
        await using var scope = _harness.Scope();
        await Db(scope).Database.ExecuteSqlRawAsync(
            string.Concat("UPDATE [AspNetUsers] SET [DisplayName] = ", sql, " WHERE [Id] = @id"),
            new SqlParameter("@id", account.Value));
    }

    private static PantryPressDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<PantryPressDbContext>();
}
