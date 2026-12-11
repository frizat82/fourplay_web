using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// What every control table's rows must satisfy (NFL, CFB, and CBB to come), and the check that
/// every real ESPN game lands in exactly one round. One implementation for the CI tests and the
/// daily prod check (frizat-hfv), so they can't drift apart.
/// </summary>
public static class ControlTableSchedule {
    public readonly record struct Round(string Label, SeasonWindowResolver.WeekWindow Window);

    /// <summary>
    /// Problems with the rounds themselves; empty when the schedule is sound. Within a season no two
    /// rounds overlap, and each round's spread lock falls inside the round itself.
    /// </summary>
    public static IReadOnlyList<string> Validate(IEnumerable<Round> rounds) {
        var all = rounds.ToList();
        var problems = all
            .Where(r => r.Window.SpreadLockDatetime < r.Window.Start || r.Window.SpreadLockDatetime > r.Window.End)
            .Select(r => $"{r.Label}: spread lock {r.Window.SpreadLockDatetime:u} is outside the round ({r.Window.Start:u} to {r.Window.End:u})")
            .ToList();
        foreach (var season in all.GroupBy(r => r.Window.Season)) {
            var ordered = season.OrderBy(r => r.Window.Start).ToList();
            problems.AddRange(ordered.Zip(ordered.Skip(1))
                .Where(pair => pair.Second.Window.Start <= pair.First.Window.End)
                .Select(pair => $"{pair.First.Label} (ends {pair.First.Window.End:u}) overlaps {pair.Second.Label} (starts {pair.Second.Window.Start:u})"));
        }
        return problems;
    }

    /// <summary>
    /// Games that production would place in no round, or in more than one. <paramref name="rounds"/>
    /// are the games each round's own fetch returned. An event with no competition isn't a game: it
    /// is how EspnApiService leaves the Pro Bowl exhibition, and the round filters skip it too.
    /// </summary>
    public static IReadOnlyList<string> FindMisplacedGames(
        IEnumerable<Event> games, IEnumerable<(string Label, IEnumerable<Event> Games)> rounds) {
        var roundsByGame = rounds
            .SelectMany(r => r.Games.Select(g => (GameId: g.Id, r.Label)))
            .ToLookup(x => x.GameId, x => x.Label);
        return games
            .Where(g => g.Competitions is { Length: > 0 })
            .Select(g => (Game: g, Rounds: roundsByGame[g.Id].ToList()))
            .Where(x => x.Rounds.Count != 1)
            .Select(x => x.Rounds.Count == 0
                ? $"ESPN game {x.Game.Id} (kickoff {x.Game.Date:u}) is in no round"
                : $"ESPN game {x.Game.Id} (kickoff {x.Game.Date:u}) is in {x.Rounds.Count} rounds: {string.Join(", ", x.Rounds)}")
            .ToList();
    }
}
