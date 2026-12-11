using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-hfv: checks each sport's control table against ESPN's real schedule, for every season
/// that isn't over yet: its rows meet <see cref="ControlTableSchedule.Validate"/>, and every
/// postseason game ESPN lists lands in exactly one round, placed by the production fetchers.
/// Run by the CI contract tests (on the shipped rows) and daily in prod by ScheduleCheckJob (on
/// prod's rows, which CI can't see). Returns problems; empty when sound. A season that's over
/// can't change, so it's never re-checked (or re-alerted on).
/// </summary>
public sealed class ScheduleCoverageCheck(
    IEspnApiService nflApi, INflLiveScoreFetcher nflFetcher,
    ICfbApiService cfbApi, ICfbLiveScoreFetcher cfbFetcher, TimeProvider time) {
    public async Task<IReadOnlyList<string>> CheckNflAsync(IReadOnlyCollection<NflSeasonWeekConfig> weeks) {
        var problems = new List<string>();
        foreach (var season in Unfinished(weeks, w => w.Season, w => w.WeekEndDatetime)) {
            problems.AddRange(ControlTableSchedule.Validate(
                season.Select(w => new ControlTableSchedule.Round(Label("NFL", w.Season, w.WeekLabel), NflCurrentWeekService.WeekWindow(w)))));

            var playoffs = season.Where(w => w.WeekType == WeekType.Playoff).ToList();
            if (playoffs.Count == 0) continue;
            // Every postseason game ESPN lists across the whole span, gaps between weeks included.
            var listed = await nflApi.GetScoresByDateRangeAsync(
                DateOnly.FromDateTime(playoffs.Min(w => w.WeekStartDatetime)), DateOnly.FromDateTime(playoffs.Max(w => w.WeekEndDatetime)), postSeason: true);
            if (listed?.Events is null) {
                problems.Add($"Couldn't check the NFL {season.Key} postseason: ESPN didn't answer");
                continue;
            }
            var rounds = new List<(string, IEnumerable<Event>)>();
            foreach (var week in playoffs)
                rounds.Add((Label("NFL", week.Season, week.WeekLabel), (await nflFetcher.FetchForWeekAsync(week))?.Events ?? []));
            problems.AddRange(ControlTableSchedule.FindMisplacedGames(listed.Events, rounds));
        }
        return problems;
    }

    public async Task<IReadOnlyList<string>> CheckCfbAsync(IReadOnlyCollection<CfbSeasonWeekConfig> slates) {
        var problems = new List<string>();
        EspnScores? cfpGames = null; // ESPN's one CFP list, fetched only if a season needs it
        foreach (var season in Unfinished(slates, s => s.Season, s => s.EndUtc)) {
            problems.AddRange(ControlTableSchedule.Validate(CfbCurrentSlateService.BuildSlateWindows(season)
                .Select(sw => new ControlTableSchedule.Round(Label("CFB", sw.Slate.Season, sw.Slate.WeekLabel), sw.Window))));

            var cfpRounds = season.Where(CfbSlateHelpers.IsCfpSlate).ToList();
            if (cfpRounds.Count == 0) continue;
            cfpGames ??= await cfbApi.GetCfpGamesAsync();
            if (cfpGames?.Events is null) {
                problems.Add($"Couldn't check the CFB {season.Key} playoff: ESPN didn't answer");
                continue;
            }
            var rounds = new List<(string, IEnumerable<Event>)>();
            foreach (var slate in cfpRounds)
                rounds.Add((Label("CFB", slate.Season, slate.WeekLabel), (await cfbFetcher.FetchForSlateAsync(slate, isCurrentSlate: false))?.Events ?? []));
            problems.AddRange(ControlTableSchedule.FindMisplacedGames(cfpGames.Events.Where(g => g.Season?.Year == season.Key), rounds));
        }
        return problems;
    }

    private IEnumerable<IGrouping<int, T>> Unfinished<T>(IEnumerable<T> rows, Func<T, int> season, Func<T, DateTime> end) {
        var now = time.GetUtcNow().UtcDateTime;
        return rows.GroupBy(season).Where(s => s.Max(end) > now);
    }

    private static string Label(string sport, int season, string weekLabel) => $"{sport} {season} {weekLabel}";
}
