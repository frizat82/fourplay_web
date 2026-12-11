using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-fcx.4: the men's NCAA Tournament from ESPN. groups=100 is ESPN's NCAA Tournament group:
/// only tournament games (no NIT/CBI on the same days), each naming its region and round. ESPN
/// answers single-day dates= queries (frizat-4gn), on Eastern days, so a window is fetched one day
/// at a time, each through the day cache. ESPN numbers the season by its end year (the 2027
/// tournament is ESPN's season 2027; our Season 2026).
/// </summary>
// dayCache: optional so tests that don't care can omit it (every day then goes to the HttpClient).
public class CbbApiService(HttpClient httpClient, ILogger<CbbApiService> logger, EspnDayCache? dayCache = null) : ICbbApiService {
    private readonly EspnScoreboardReader _reader = new(httpClient, logger, dayCache, nameof(CbbApiService));

    public Task<EspnScores?> GetTournamentGamesAsync(DateOnly startDate, DateOnly endDate) =>
        EspnDateRangeFetcher.FetchRangeAsync(startDate, endDate, date =>
            _reader.GetAsync($"/apis/site/v2/sports/basketball/mens-college-basketball/scoreboard?dates={date:yyyyMMdd}&groups=100&limit=200"));
}
