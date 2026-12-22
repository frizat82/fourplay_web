using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Shared.Helpers;

public static class GameHelpers {
    // Shared by NflLiveScoreFetcher and CfbLiveScoreFetcher — defense in depth on top of each
    // fetcher's own dates= query param (frizat-11t): don't fully trust ESPN to honor a date range
    // perfectly either (e.g. a timezone-boundary edge case on a late West Coast kickoff). One
    // implementation instead of drifting per-sport copies of the same boundary check.
    public static Event[] FilterEventsToDateWindow(IEnumerable<Event> events, DateTime start, DateTime end) =>
        events.Where(e => {
            var comp = e.Competitions.FirstOrDefault();
            return comp is not null && comp.Date.Date >= start.Date && comp.Date.Date <= end.Date;
        }).ToArray();

    public static EspnScores WithEvents(EspnScores source, Event[] events) => new() {
        Leagues = source.Leagues,
        Season  = source.Season,
        Week    = source.Week,
        Events  = events,
    };

    // Abbreviation -> ESPN's full team name ("BUFF" -> "Buffalo Bulls") from a scoreboard.
    public static Dictionary<string, string> GetTeamDisplayNames(EspnScores? scores) =>
        (scores?.Events ?? [])
            .SelectMany(e => e.Competitions ?? [])
            .SelectMany(c => c.Competitors ?? [])
            .Where(c => c.Team?.Abbreviation is not null && !string.IsNullOrWhiteSpace(c.Team.DisplayName))
            .GroupBy(c => c.Team.Abbreviation)
            .ToDictionary(g => g.Key, g => g.First().Team.DisplayName!);

    public static string GetAwayTeamAbbr(Competition competition) => GetTeamAbbr(GetAwayTeam(competition));
    public static string GetHomeTeamAbbr(Competition competition) => GetTeamAbbr(GetHomeTeam(competition));
    public static Competitor GetAwayTeam(Competition competition) => competition.Competitors.First(x => x.HomeAway == HomeAway.Away);
    public static Competitor GetHomeTeam(Competition competition) => competition.Competitors.First(x => x.HomeAway == HomeAway.Home);
    public static bool IsGameStarted(Competition competition) => competition.Status.Type.Name != TypeName.StatusScheduled;

    // GameTime-based sibling of IsGameStarted(Competition) above — for CfbSpreads/NflSpreads rows,
    // which have no live ESPN status to check. Used by CfbLeaderboardService/LeaderboardService to
    // tell a terminal MissingPicks (every game for the week/slate has already kicked off) apart
    // from a still-open picking window (MissingGameResults) — same GameTime <= now boundary
    // PickSubmission already enforces for locking individual picks.
    // frizat-8y6: .All() is vacuously true on an empty sequence — a week/slate with literally no
    // games (spreads not released yet) must never read as "already started" (that flips a
    // genuinely not-yet-open picking window into a terminal MissingPicks loss). Require at least
    // one real game before concluding anything has started.
    public static bool AllGamesStarted(IEnumerable<DateTimeOffset> gameTimes, DateTimeOffset now) {
        var times = gameTimes as ICollection<DateTimeOffset> ?? gameTimes.ToList();
        return times.Count > 0 && times.All(t => t <= now);
    }

    // Shared by LeaderboardService.CalculatePicks (NFL week) and CfbLeaderboardService.EvaluateSlate
    // (CFB slate number) — a league's configured StartWeek (LeagueJuiceMapping.StartWeek, frizat-o3x)
    // excludes every week/slate before it from that league's season entirely. One predicate so both
    // sides can never drift on the boundary (e.g. off-by-one between "< " and "<=").
    public static bool IsWeekExcludedFromSeason(int week, int startWeek) => week < startWeek;

    // Shared by LeagueController.AddPicks and CfbPicksController.AddPicks (frizat-u66) — was two
    // byte-identical guard blocks, one per controller, differing only in which week/slate number
    // got passed in. Takes `startWeek` as a nullable int (not the LeagueJuiceMapping entity
    // itself) since that entity lives in Server.Models.Data, which Shared can't reference — a
    // missing mapping fails open via the `?? 1` default (StartWeek's own EF default), matching
    // every league that predates this feature.
    public static string? ValidateWeekNotExcluded(int week, int? startWeek) {
        var effectiveStartWeek = startWeek ?? 1;
        return IsWeekExcludedFromSeason(week, effectiveStartWeek)
            ? $"Picks aren't accepted before this league's configured Start Week ({effectiveStartWeek})."
            : null;
    }

    public static bool IsGameOver(Competition competition) => competition.Status.Type.Name == TypeName.StatusFinal;
    public static string GetTeamAbbr(Competitor competitor) => competitor.Team.Abbreviation;
}
