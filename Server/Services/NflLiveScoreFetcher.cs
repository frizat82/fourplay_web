using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Helpers;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

public class NflLiveScoreFetcher(IEspnApiService espnApi) : INflLiveScoreFetcher {
    public async Task<EspnScores?> FetchForWeekAsync(NflSeasonWeekConfig week) {
        var startDate = DateOnly.FromDateTime(week.WeekStartDatetime);
        var endDate = DateOnly.FromDateTime(week.WeekEndDatetime);

        return GameHelpers.Keep(await espnApi.GetScoresByDateRangeAsync(startDate, endDate, week.IsPostSeason),
            games => GameHelpers.FilterEventsToDateWindow(games, week.WeekStartDatetime, week.WeekEndDatetime));
    }
}
