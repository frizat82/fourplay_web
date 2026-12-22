using FourPlayWebApp.Shared.Models.Data;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// The rules for adding, removing and revealing picks — one implementation for LeagueController
/// (NFL) and CfbPicksController (CFB), which only load their own rows and map them in. Everything
/// here runs off the stored kickoff times (GameTime), never live ESPN data. The pick cap is the
/// repositories' job: PickConcurrencyGuard checks it and saves in one step.
/// </summary>
public static class PickSubmission {
    /// <param name="NewPicks">What to save: the requested picks the user doesn't have yet.</param>
    /// <param name="Error">Why the whole request is refused, or null.</param>
    public sealed record Result(IReadOnlyList<PickRow> NewPicks, string? Error);

    /// <param name="spreads">The week's/slate's games with a posted spread.</param>
    /// <param name="excludedTeams">Teams whose game isn't offered to leagues (CFB only).</param>
    public static Result Check(IEnumerable<PickRow> requested, IEnumerable<PickRow> existing,
        IReadOnlyCollection<IOddsRow> spreads, DateTimeOffset now, IReadOnlySet<string>? excludedTeams = null) {
        // A pick is its team AND its type: Over/Under is always sent under the home team, so a
        // spread, an Over and an Under on one game can all carry the same team.
        var picks = requested.Distinct().ToList();
        var startedTeams = StartedTeams(spreads, now);
        // The Picks page never shows a game before its spread posts, so a team with none can only be
        // bad or forged input.
        var teamsWithSpread = Teams(spreads);
        foreach (var pick in picks) {
            if (startedTeams.Contains(pick.Team))
                return Refuse($"Pick rejected: {pick.Team}'s game has already kicked off.");
            if (excludedTeams?.Contains(pick.Team) == true)
                return Refuse($"Pick rejected: {pick.Team}'s game is not part of this league's slate.");
            if (!teamsWithSpread.Contains(pick.Team))
                return Refuse($"Pick rejected: no spread found for {pick.Team}.");
        }
        return new Result(picks.Except(existing).ToList(), null);

        static Result Refuse(string error) => new([], error);
    }

    /// <summary>Why a pick can't be removed any more, or null if it can.</summary>
    public static string? RemovalError(string team, IEnumerable<IOddsRow> spreads, DateTimeOffset now) =>
        StartedTeams(spreads, now).Contains(team) ? $"Pick cannot be removed: {team}'s game has already kicked off." : null;

    /// <summary>The picks a member may see: their own, and everyone's once that game has kicked off.</summary>
    public static List<TPick> VisibleTo<TPick>(string callerId, IEnumerable<TPick> picks, IEnumerable<IOddsRow> spreads,
        DateTimeOffset now, Func<TPick, string> userId, Func<TPick, string> team) {
        var startedTeams = StartedTeams(spreads, now);
        return picks.Where(p => userId(p) == callerId || startedTeams.Contains(team(p))).ToList();
    }

    private static HashSet<string> StartedTeams(IEnumerable<IOddsRow> spreads, DateTimeOffset now) =>
        Teams(spreads.Where(s => s.GameTime <= now));

    // Both sides: a pick can be on either, and a team plays at most once a week/slate.
    private static HashSet<string> Teams(IEnumerable<IOddsRow> spreads) =>
        spreads.SelectMany(s => new[] { s.HomeTeam, s.AwayTeam }).ToHashSet();
}
