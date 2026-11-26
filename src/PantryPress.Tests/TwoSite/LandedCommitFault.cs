using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace PantryPress.Tests.TwoSite;

/// <summary>
/// A commit that reaches the server and then loses its answer once, as a dropped connection would (PP4.4):
/// <see cref="Configure"/> gives a harness's context the interceptor and a strategy that retries exactly that fault once,
/// so a facade's retry meets the rows its first attempt saved.
/// </summary>
internal sealed class LandedCommitFault : DbTransactionInterceptor
{
    /// <summary>How many commits were tried.</summary>
    public int Attempts { get; private set; }

    public void Configure(DbContextOptionsBuilder options)
    {
        new SqlServerDbContextOptionsBuilder(options).ExecutionStrategy(d => new RetryOnce(d));
        options.AddInterceptors(this);
    }

    /// <summary>Loses the first commit's answer after the server has taken it, so its rows are there on the retry.</summary>
    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        ++Attempts == 1 ? throw new Lost() : Task.CompletedTask;

    private sealed class Lost() : Exception("A commit that landed, and whose answer was lost.");

    private sealed class RetryOnce(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, maxRetryCount: 1, maxRetryDelay: TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is Lost;
    }
}
