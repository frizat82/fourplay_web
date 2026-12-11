using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;

namespace FourPlayWebApp.Server.Services;

public class NflCurrentWeekService(ILeagueRepository repo, [FromKeyedServices(CurrentWeekClock.Key)] TimeProvider timeProvider) : INflCurrentWeekService {
    public async Task<NflWeekInfo> GetCurrentWeekAsync() {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var configs = await repo.GetNflSeasonWeekConfigsAsync();

        // frizat-9xg: most recent week whose own spread grab has passed, unless we're within
        // 1 day of the next week's spread grab — see SeasonWindowResolver for the shared
        // NFL/CFB logic (applies identically across a season boundary, no special case here).
        var resolved = SeasonWindowResolver.ResolveCurrentWeek(Windows(configs), now)
            ?? throw new InvalidOperationException("No NflSeasonWeekConfig rows exist — cannot resolve a current week.");

        var config = configs.First(c => c.Season == resolved.Season
            && c.WeekStartDatetime == resolved.Start && c.WeekEndDatetime == resolved.End);
        return ToWeekInfo(config);
    }

    public async Task<NflWeekInfo?> GetFirstUnfinishedWeekAsync(int season) {
        var configs = await repo.GetNflSeasonWeekConfigsAsync();
        var resolved = SeasonWindowResolver.FirstUnfinishedWeek(Windows(configs), season, timeProvider.GetUtcNow().UtcDateTime);
        return resolved is { } w ? ToWeekInfo(configs.First(c => c.Season == w.Season && c.WeekStartDatetime == w.Start && c.WeekEndDatetime == w.End)) : null;
    }

    private static IEnumerable<SeasonWindowResolver.WeekWindow> Windows(IEnumerable<Models.Data.NflSeasonWeekConfig> configs) =>
        configs.Select(WeekWindow);

    /// <summary>A week's row as the resolver sees it; the NFL twin of CfbCurrentSlateService.BuildSlateWindows.</summary>
    public static SeasonWindowResolver.WeekWindow WeekWindow(Models.Data.NflSeasonWeekConfig c) =>
        new(c.Season, c.WeekStartDatetime, c.WeekEndDatetime, c.SpreadLockDatetime);

    public async Task<bool> IsSeasonActiveAsync() {
        var configs = await repo.GetNflSeasonWeekConfigsAsync();
        var windows = configs.Select(c => new SeasonWindowResolver.Window(c.Season, c.WeekStartDatetime, c.WeekEndDatetime));
        return SeasonWindowResolver.IsSeasonActive(windows, timeProvider.GetUtcNow().UtcDateTime);
    }

    private static NflWeekInfo ToWeekInfo(Models.Data.NflSeasonWeekConfig cfg) {
        return new NflWeekInfo(cfg.WeekId, cfg.Season, cfg.IsPostSeason, cfg.WeekLabel, cfg.ScoringFormat, cfg.SpreadLockDatetime, cfg.RequiredPicks);
    }
}
