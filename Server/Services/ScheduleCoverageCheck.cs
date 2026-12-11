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
/// can't change, so it's never re-checked (or re-alerted on). One check for every sport: each
/// sport only says how to read its rows and how ESPN lists and places its postseason games.
/// </summary>
public sealed class ScheduleCoverageCheck(
    IEspnApiService nflApi, INflLiveScoreFetcher nflFetcher,
    ICfbApiService cfbApi, ICfbLiveScoreFetcher cfbFetcher, TimeProvider time) {
    /// <summary>What differs per sport; everything else is <see cref="CheckAsync{T}"/>.</summary>
    private sealed record Sport<T>(
        string Name,
        Func<T, int> Season,
        Func<IEnumerable<T>, IEnumerable<(T Row, SeasonWindowResolver.WeekWindow Window)>> Windows,
        Func<T, string> WeekLabel,
        Func<T, bool> IsPostseason,
        // Every postseason game ESPN lists for the season (null: ESPN didn't answer).
        Func<int, IReadOnlyList<T>, Task<IEnumerable<Event>?>> ListPostseasonAsync,
        // One round's games, as production places them.
        Func<T, Task<EspnScores?>> FetchRoundAsync);

    public Task<IReadOnlyList<string>> CheckNflAsync(IEnumerable<NflSeasonWeekConfig> weeks) =>
        CheckAsync(new Sport<NflSeasonWeekConfig>("NFL", w => w.Season,
            rows => rows.Select(w => (w, NflCurrentWeekService.WeekWindow(w))),
            w => w.WeekLabel,
            w => w.WeekType == WeekType.Playoff,
            // The whole postseason span, so a game in a gap between weeks is listed too.
            async (_, playoffs) => (await nflApi.GetScoresByDateRangeAsync(
                DateOnly.FromDateTime(playoffs.Min(w => w.WeekStartDatetime)),
                DateOnly.FromDateTime(playoffs.Max(w => w.WeekEndDatetime)), postSeason: true))?.Events,
            nflFetcher.FetchForWeekAsync), weeks);

    public Task<IReadOnlyList<string>> CheckCfbAsync(IEnumerable<CfbSeasonWeekConfig> slates) {
        // ESPN has one CFP list for every season it holds: fetched once, only if a season needs it.
        Task<EspnScores?>? cfpGames = null;
        return CheckAsync(new Sport<CfbSeasonWeekConfig>("CFB", s => s.Season,
            rows => CfbCurrentSlateService.BuildSlateWindows(rows).Select(sw => (sw.Slate, sw.Window)),
            s => s.WeekLabel,
            CfbSlateHelpers.IsCfpSlate,
            async (season, _) => (await (cfpGames ??= cfbApi.GetCfpGamesAsync()))?.Events?.Where(g => g.Season?.Year == season),
            s => cfbFetcher.FetchForSlateAsync(s, isCurrentSlate: false)), slates);
    }

    private async Task<IReadOnlyList<string>> CheckAsync<T>(Sport<T> sport, IEnumerable<T> rows) {
        var now = time.GetUtcNow().UtcDateTime;
        var problems = new List<string>();
        foreach (var season in rows.GroupBy(sport.Season)) {
            var windows = sport.Windows(season).ToList();
            if (windows.Max(w => w.Window.End) <= now) continue;
            string Label(T row) => $"{sport.Name} {season.Key} {sport.WeekLabel(row)}";

            problems.AddRange(ControlTableSchedule.Validate(windows.Select(w => new ControlTableSchedule.Round(Label(w.Row), w.Window))));

            var postseason = season.Where(sport.IsPostseason).ToList();
            if (postseason.Count == 0) continue;
            var listed = await sport.ListPostseasonAsync(season.Key, postseason);
            if (listed is null) {
                problems.Add($"Couldn't check the {sport.Name} {season.Key} postseason: ESPN didn't answer");
                continue;
            }
            var rounds = new List<(string, IEnumerable<Event>)>();
            foreach (var round in postseason)
                rounds.Add((Label(round), (await sport.FetchRoundAsync(round))?.Events ?? []));
            problems.AddRange(ControlTableSchedule.FindMisplacedGames(listed, rounds));
        }
        return problems;
    }
}
