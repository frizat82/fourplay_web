using FourPlayWebApp.Shared.Models.Data;
using Microsoft.EntityFrameworkCore;

namespace FourPlayWebApp.Server.Services.Repositories;

/// <summary>How LeagueRepository (NFL) and CfbRepository (CFB) save rows a job may already have saved.</summary>
internal static class Upserts {
    /// <summary>Inserts new rows and updates existing ones in place. The caller saves.</summary>
    /// <param name="existingRows">Just the rows that could collide with <paramref name="items"/>.</param>
    public static async Task UpsertByKeyAsync<TEntity, TKey>(
        DbSet<TEntity> dbSet,
        List<TEntity> items,
        Func<TEntity, TKey> keySelector,
        IQueryable<TEntity> existingRows,
        Action<TEntity, TEntity> applyUpdate)
        where TEntity : class
        where TKey : notnull {
        var existingMap = await existingRows.ToDictionaryAsync(keySelector);
        foreach (var item in items) {
            if (!existingMap.TryGetValue(keySelector(item), out var existing))
                dbSet.Add(item);
            else
                applyUpdate(existing, item);
        }
    }

    /// <summary>
    /// Updates a stored spread from a later fetch. The odds freeze once real (non-zero) values are
    /// in — a posted line must not move after people have picked against it (live incident
    /// 2026-09-19). The kickoff keeps refreshing: a flexed or delayed game's real start is what
    /// locks picks and decides whether the whole week has started (frizat-tf1). DateCreated stays:
    /// it's when the line was first posted.
    /// </summary>
    public static void RefreshSpread(IOddsRow existing, IOddsRow fetched) {
        existing.AwayTeam = fetched.AwayTeam;
        existing.GameTime = fetched.GameTime;
        if (existing.HomeTeamSpread != 0 || existing.AwayTeamSpread != 0) return;
        if (fetched.HomeTeamSpread == 0 && fetched.AwayTeamSpread == 0) return;
        existing.HomeTeamSpread = fetched.HomeTeamSpread;
        existing.AwayTeamSpread = fetched.AwayTeamSpread;
        existing.OverUnder      = fetched.OverUnder;
    }
}
