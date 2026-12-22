using Microsoft.EntityFrameworkCore;

namespace FourPlayWebApp.Server.Services.Repositories;

// Shared by LeagueRepository (NFL) and CfbPicksRepository (CFB) — see CLAUDE.md's
// no-duplicated-sport-logic rule. A user's own pick-cap check-and-insert (and the matching
// remove) must be atomic: reading "how many picks does this user have for this week/slate" and
// then writing are two separate steps, and two concurrent requests (a double-click, or two open
// tabs) can both read the same pre-write count and both pass the cap check. pg_advisory_xact_lock
// serializes writers sharing the same lock key for the lifetime of one transaction — scoped to a
// single (user, league, season, week/slate), so it never contends across different users or weeks.
//
// Postgres-only (hashtext + pg_advisory_xact_lock have no SQLite equivalent) — any test exercising
// this must run against real Postgres via Testcontainers, per CLAUDE.md's EF/Npgsql provider gotcha.
public static class PickConcurrencyGuard {
    public static async Task<T> RunLockedAsync<T>(DbContext db, string lockKey, Func<Task<T>> body) {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({lockKey}))");
        var result = await body();
        await transaction.CommitAsync();
        return result;
    }

    /// <summary>
    /// Saves <paramref name="newPicks"/> unless that would take the user past
    /// <paramref name="requiredPicks"/>. False = over the cap, nothing written.
    /// </summary>
    /// <param name="usersPicks">The user's picks in this league and week/slate.</param>
    public static async Task<bool> TryAddAsync<TPick>(DbContext db, string lockKey, IQueryable<TPick> usersPicks,
        IReadOnlyCollection<TPick> newPicks, int requiredPicks) where TPick : class {
        if (newPicks.Count == 0) return true;
        return await RunLockedAsync(db, lockKey, async () => {
            if (await usersPicks.CountAsync() + newPicks.Count > requiredPicks) return false;
            db.Set<TPick>().AddRange(newPicks);
            await db.SaveChangesAsync();
            return true;
        });
    }

    /// <summary>Removes the matching pick. False = there was none.</summary>
    public static Task<bool> TryRemoveAsync<TPick>(DbContext db, string lockKey, IQueryable<TPick> match) where TPick : class =>
        RunLockedAsync(db, lockKey, async () => {
            var pick = await match.FirstOrDefaultAsync();
            if (pick is null) return false;
            db.Set<TPick>().Remove(pick);
            await db.SaveChangesAsync();
            return true;
        });
}
