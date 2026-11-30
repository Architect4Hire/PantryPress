using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;

namespace PantryPress.Domain.Modules.Accounts.Repositories;

/// <summary>
/// Accounts' display names by id, for <c>IAccountNames</c> (PP5.19): one untracked read of two columns, keyed by the ids
/// given, so nothing else about an account - its address above all - is loaded.
/// </summary>
internal sealed class AccountNameRepository(PantryPressDbContext db)
{
    public async Task<IReadOnlyDictionary<Guid, string>> FindAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var rows = await db.Set<ApplicationUser>()
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.DisplayName != null)
            .Select(u => new { u.Id, u.DisplayName })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => r.DisplayName!);
    }
}
