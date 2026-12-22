using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using Quartz;
using Serilog;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>Saves CFB final scores. How is ScoresJobBase's, shared with NflScoresJob.</summary>
[DisallowConcurrentExecution]
public class CfbScoresJob(ICfbLiveScoreFetcher fetcher, ICfbRepository repo, ICfbCacheService cfbCacheService,
    ICfbCurrentSlateService currentSlateService, IWeekResultNotificationService weekResultNotificationService)
    : ScoresJobBase<CfbSeasonWeekConfig, CfbScores> {
    // CFB seasons run Aug–Jan; the season year is the calendar year the fall games start.
    private static int Season => DateTime.UtcNow.Month >= 8 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year - 1;

    // Quartz builds a new job for each run, so this is one run's answer.
    private int? _currentSlateId;

    protected override async Task<(int Season, List<CfbSeasonWeekConfig> Weeks)> WeeksToFetchAsync(bool currentWeekOnly) {
        var season = Season;
        var slates = (await repo.GetSlatesForSeasonAsync(season)).ToList();
        // Next season's slates are seeded while this one is still off-season.
        var windows = slates.Select(s => new SeasonWindowResolver.Window(s.Season, s.StartUtc, s.EndUtc));
        if (!SeasonWindowResolver.IsSeasonActive(windows, DateTime.UtcNow)) {
            Log.Information("CfbScoresJob: season {Season} not currently active", season);
            return (season, []);
        }

        _currentSlateId = (await currentSlateService.GetCurrentSlateAsync())?.Id;
        // A run FinalScoresWatcher queued needs only the slate the game just ended in (slates are
        // whole days, so unlike NFL's weeks two never share a game). Between slates, read them all.
        return (season, currentWeekOnly && _currentSlateId is not null
            ? slates.Where(s => s.Id == _currentSlateId).ToList()
            : slates);
    }

    protected override string Describe(CfbSeasonWeekConfig slate) => $"slate {slate.Id}";

    protected override Task<EspnScores?> FetchAsync(CfbSeasonWeekConfig slate) =>
        fetcher.FetchForSlateAsync(slate, isCurrentSlate: slate.Id == _currentSlateId);

    protected override IEnumerable<CfbScores> FinalScores(Event[] events, CfbSeasonWeekConfig slate) {
        foreach (var evt in events) {
            var comp = evt.Competitions.FirstOrDefault();
            if (comp is null || comp.Status.Type.Name != TypeName.StatusFinal) continue;

            var home = comp.Competitors.FirstOrDefault(c => c.HomeAway == HomeAway.Home);
            var away = comp.Competitors.FirstOrDefault(c => c.HomeAway == HomeAway.Away);
            if (home is null || away is null) continue;

            yield return new CfbScores {
                CfbSlateId          = slate.Id,
                HomeTeam            = home.Team.Abbreviation,
                AwayTeam            = away.Team.Abbreviation,
                HomeTeamScore       = (int)home.Score,
                AwayTeamScore       = (int)away.Score,
                GameStatus          = comp.Status.Type.Name,
                GameTime            = comp.Date,
                WeatherDisplayValue = evt.Weather?.DisplayValue,
                WeatherConditionId  = evt.Weather?.ConditionId,
                WeatherTemperatureF = evt.Weather?.Temperature,
            };
        }
    }

    protected override Task SaveAsync(List<CfbScores> scores) => repo.UpsertCfbScoresAsync(scores);

    protected override void InvalidateCache(List<CfbScores> scores) {
        foreach (var slateId in scores.Select(s => s.CfbSlateId).Distinct())
            cfbCacheService.InvalidateSlateCache(slateId);
    }

    protected override Task CheckWeekResultsAsync(int season) => weekResultNotificationService.CheckCfbWeekResultsAsync(season);
}
