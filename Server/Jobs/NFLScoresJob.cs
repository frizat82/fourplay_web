using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Helpers.Extensions;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using Quartz;
using Serilog;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// Saves NFL final scores. How is ScoresJobBase's, shared with CfbScoresJob. Weeks come from the
/// control table and are fetched by its date windows — never ESPN's own week=N bucketing.
/// </summary>
[DisallowConcurrentExecution]
public class NflScoresJob(
    INflLiveScoreFetcher fetcher,
    ILeagueRepository leagueRepository,
    INflCurrentWeekService currentWeekService,
    IEspnCacheService espnCacheService,
    IWeekResultNotificationService weekResultNotificationService) : ScoresJobBase<NflSeasonWeekConfig, NflScores> {

    protected override async Task<(int Season, List<NflSeasonWeekConfig> Weeks)> WeeksToFetchAsync(bool currentWeekOnly) {
        var configs = await leagueRepository.GetNflSeasonWeekConfigsAsync();

        // Copy every season's weeks into NflWeeks first: DB only, so neither the off-season nor
        // ESPN being down should stop it.
        if (configs.Count > 0) {
            await leagueRepository.UpsertNflWeeksAsync(configs.Select(c => new NflWeeks {
                NflWeek = c.WeekId,
                Season = c.Season,
                StartDate = c.WeekStartDatetime,
                EndDate = c.WeekEndDatetime,
            }).ToList());
        }

        if (!await currentWeekService.IsSeasonActiveAsync()) {
            Log.Information("NflScoresJob: no season currently active");
            return (0, []);
        }

        // A run FinalScoresWatcher queued needs the week the game just ended in, plus the one
        // before: NFL weeks meet mid-day, so a boundary game matches both and the earlier must claim it.
        var current = await currentWeekService.GetCurrentWeekAsync();
        return (current.Season, configs
            .Where(c => c.Season == current.Season
                && (!currentWeekOnly || c.WeekId == current.WeekId || c.WeekId == current.WeekId - 1))
            .ToList());
    }

    protected override string Describe(NflSeasonWeekConfig week) => $"{week.Season} week {week.WeekId}";

    protected override Task<EspnScores?> FetchAsync(NflSeasonWeekConfig week) => fetcher.FetchForWeekAsync(week);

    protected override IEnumerable<NflScores> FinalScores(Event[] events, NflSeasonWeekConfig week) =>
        events.SelectMany(e => e.Competitions, (e, c) => new CompetitionBySeason { Id = int.Parse(e.Id), Season = e.Season, Competition = c })
            .ParseCompetitionToNflScore(week.WeekId);

    protected override Task SaveAsync(List<NflScores> scores) => leagueRepository.UpsertNflScoresAsync(scores);

    protected override void InvalidateCache(List<NflScores> scores) {
        foreach (var (season, week) in scores.Select(s => (s.Season, s.NflWeek)).Distinct())
            espnCacheService.InvalidateWeekCache(season, week);
    }

    protected override Task CheckWeekResultsAsync(int season) => weekResultNotificationService.CheckNflWeekResultsAsync(season);
}
