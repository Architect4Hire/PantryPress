using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace PantryPress.Tests.TwoSite;

/// <summary>
/// A save whose statement reached the server and whose answer was then lost, once (PP5.5): <see cref="Configure"/> gives a
/// harness's context the interceptor and a strategy that retries exactly that fault once, so the retry's statement meets
/// the row its first attempt already wrote - which is what every "landed commit" answer in a unit of work is for.
/// <para>
/// It is aimed at one statement by a fragment of its text, for two reasons: EF Core opens no transaction for a save of one
/// statement, so a commit interceptor would never see it; and losing the answer of whatever ran first would lose a read's,
/// which retries harmlessly and proves nothing. The answer is lost before the context accepts its changes, so the retry
/// really does send the statement again.
/// </para>
/// </summary>
/// <param name="statement">Part of the statement to lose the answer of, such as <c>UPDATE [PostTerms]</c>.</param>
internal sealed class LandedSaveFault(string statement) : DbCommandInterceptor
{
    private bool _thrown;

    /// <summary>How many statements lost their answer: one, once the fault has fired.</summary>
    public int LostAnswers { get; private set; }

    public void Configure(DbContextOptionsBuilder options)
    {
        new SqlServerDbContextOptionsBuilder(options).ExecutionStrategy(d => new RetryOnce(d));
        options.AddInterceptors(this);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default) =>
        Lose(command) ? throw new Lost() : ValueTask.FromResult(result);

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default) =>
        Lose(command) ? throw new Lost() : ValueTask.FromResult(result);

    private bool Lose(DbCommand command)
    {
        if (_thrown || !command.CommandText.Contains(statement, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _thrown = true;
        LostAnswers++;
        return true;
    }

    private sealed class Lost() : Exception("A statement that ran, and whose answer was lost.");

    private sealed class RetryOnce(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, maxRetryCount: 1, maxRetryDelay: TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is Lost;
    }
}
