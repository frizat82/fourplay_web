using FourPlayWebApp.Server.Data;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Data.Dtos;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.EntityFrameworkCore;

namespace FourPlayWebApp.Server.Services.Repositories;

public class CfbPicksRepository(IDbContextFactory<ApplicationDbContext> dbFactory) : ICfbPicksRepository {
    public async Task<IEnumerable<CfbPicks>> GetUserPicksAsync(int leagueId, int cfbSlateId, string userId) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CfbPicks
            .Where(p => p.LeagueId == leagueId && p.CfbSlateId == cfbSlateId && p.UserId == userId)
            .ToListAsync();
    }

    public async Task<List<CfbPicks>> GetLeaguePicksForSeasonAsync(int leagueId, int season) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CfbPicks
            .AsNoTracking()
            .Where(p => p.LeagueId == leagueId && p.Season == season)
            .ToListAsync();
    }

    public async Task<List<CfbPicks>> GetCfbPicksForTeamsAsync(int season, int cfbSlateId, IReadOnlyCollection<string> teams) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CfbPicks
            .AsNoTracking()
            .Where(p => p.Season == season && p.CfbSlateId == cfbSlateId && teams.Contains(p.Team))
            .ToListAsync();
    }

    public async Task<List<string>> GetCfbPickUserIdsAsync(int leagueId, int cfbSlateId) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CfbPicks
            .Where(p => p.LeagueId == leagueId && p.CfbSlateId == cfbSlateId)
            .Select(p => p.UserId)
            .ToListAsync();
    }

    public async Task<IEnumerable<CfbPickDto>> GetAllPicksForSlateAsync(int leagueId, int cfbSlateId) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CfbPicks
            .Where(p => p.LeagueId == leagueId && p.CfbSlateId == cfbSlateId)
            .Join(db.Users, p => p.UserId, u => u.Id, (p, u) => new CfbPickDto {
                Id         = p.Id,
                UserId     = p.UserId,
                UserName   = u.UserName ?? string.Empty,
                LeagueId   = p.LeagueId,
                CfbSlateId = p.CfbSlateId,
                Team       = p.Team,
                PickType   = p.PickType,
                Season     = p.Season,
            })
            .ToListAsync();
    }

    public async Task AddPicksAsync(IEnumerable<CfbPicks> picks) {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.CfbPicks.AddRange(picks);
        await db.SaveChangesAsync();
    }

    public async Task<bool> TryAddPicksAsync(IEnumerable<CfbPicks> newPicks, string userId, int leagueId, int season, int cfbSlateId, int requiredPicks) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await PickConcurrencyGuard.TryAddAsync(db, PickLock(userId, leagueId, season, cfbSlateId),
            UsersPicks(db, userId, leagueId, season, cfbSlateId), newPicks.ToList(), requiredPicks);
    }

    public async Task<bool> TryRemovePickAsync(string userId, int leagueId, int season, int cfbSlateId, string team, PickType pickType) {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await PickConcurrencyGuard.TryRemoveAsync(db, PickLock(userId, leagueId, season, cfbSlateId),
            UsersPicks(db, userId, leagueId, season, cfbSlateId).Where(p => p.Team == team && p.PickType == pickType));
    }

    // An add and a remove for the same slate must take the same lock.
    private static string PickLock(string userId, int leagueId, int season, int cfbSlateId) => $"cfb:{userId}:{leagueId}:{season}:{cfbSlateId}";

    private static IQueryable<CfbPicks> UsersPicks(ApplicationDbContext db, string userId, int leagueId, int season, int cfbSlateId) =>
        db.CfbPicks.Where(p => p.UserId == userId && p.LeagueId == leagueId && p.Season == season && p.CfbSlateId == cfbSlateId);

    public async Task DeletePicksAsync(int leagueId, int cfbSlateId, string userId) {
        await using var db = await dbFactory.CreateDbContextAsync();
        var picks = await db.CfbPicks
            .Where(p => p.LeagueId == leagueId && p.CfbSlateId == cfbSlateId && p.UserId == userId)
            .ToListAsync();
        db.CfbPicks.RemoveRange(picks);
        await db.SaveChangesAsync();
    }
}
