using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Server.Auth;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Dtos;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Claims;

namespace FourPlayWebApp.Server.Controllers;
[Authorize]
[ApiController]
[Route("api/[controller]/{leagueId:int}")]
public class LeaderboardController(
    ILeaderboardService nflLeaderboardService,
    ICfbLeaderboardService cfbLeaderboardService,
    ILeagueRepository leagueRepository,
    IMemoryCache memoryCache)
    : ControllerBase {
    [HttpGet("leaderboard/{seasonYear:long}")]
    public async Task<ActionResult<List<LeaderboardDto>>> GetLeaderboard(int leagueId, long seasonYear) {
        var callerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        if (!User.IsInRole(AppRoles.Administrator) && !await leagueRepository.UserExistsInLeagueAsync(callerId, leagueId))
            return Forbid();
        var scoreboard = await memoryCache.GetOrCreateAsync(LeagueCacheKeys.Leaderboard(leagueId, seasonYear), async entry => {
            LeagueCacheKeys.Track(memoryCache, entry, leagueId, seasonYear);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            var leagueInfo = await leagueRepository.GetLeagueInfoAsync(leagueId);
            return leagueInfo.LeagueType switch {
                LeagueType.Nfl => await nflLeaderboardService.BuildLeaderboard(leagueId, seasonYear),
                LeagueType.Cfb => await cfbLeaderboardService.BuildLeaderboard(leagueId, (int)seasonYear),
                var sport => throw Sports.Unsupported(sport, "leaderboard"),
            };
        });
        if (scoreboard == null) return NotFound();
        var scoreboardDto = scoreboard.Select(m => new LeaderboardDto {
            UserId = m.User.Id,
            UserName = m.User.UserName ?? m.User.NormalizedUserName ?? string.Empty,
            Total = m.Total,
            WeekResults = m.WeekResults,
            Rank = m.Rank
        }).ToList();
        return Ok(scoreboardDto);
    }
}
