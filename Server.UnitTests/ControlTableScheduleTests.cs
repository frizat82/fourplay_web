using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Shared.Models;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// frizat-t6x: the rules every control table's rows must meet, and the "every game lands in
// exactly one round" check. The real rows and real ESPN schedules are checked against these in
// ControlTableSchedulePostgresTests and ControlTableScheduleContractTests.
public class ControlTableScheduleTests {
    private static ControlTableSchedule.Round Round(string label, DateTime start, DateTime end, DateTime spreadLock, int season = 2026) =>
        new(label, new SeasonWindowResolver.WeekWindow(season, start, end, spreadLock));

    private static DateTime Utc(int month, int day, int hour = 0) => new(2026, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static Event Game(string id, DateTime kickoff) => new() {
        Id = id,
        Date = kickoff,
        Competitions = [new Competition { Id = id, Date = kickoff }],
    };

    [Fact]
    public void Validate_AcceptsBackToBackRoundsWithLocksInsideThem() {
        var rounds = new[] {
            Round("Week 1", Utc(9, 1, 10), Utc(9, 8, 10).AddTicks(-1), Utc(9, 3, 10)),
            Round("Week 2", Utc(9, 8, 10), Utc(9, 15, 10).AddTicks(-1), Utc(9, 10, 10)),
        };

        Assert.Empty(ControlTableSchedule.Validate(rounds));
    }

    [Fact]
    public void Validate_FlagsOverlappingRounds() {
        var rounds = new[] {
            Round("Week 1", Utc(9, 1), Utc(9, 9), Utc(9, 3)),
            Round("Week 2", Utc(9, 8), Utc(9, 15), Utc(9, 10)),
        };

        var problem = Assert.Single(ControlTableSchedule.Validate(rounds));
        Assert.Contains("Week 1", problem);
        Assert.Contains("Week 2", problem);
    }

    [Fact]
    public void Validate_OnlyComparesRoundsWithinTheSameSeason() {
        var rounds = new[] {
            Round("2025 Super Bowl", Utc(9, 1), Utc(9, 9), Utc(9, 3), season: 2025),
            Round("2026 Week 1", Utc(9, 8), Utc(9, 15), Utc(9, 10), season: 2026),
        };

        Assert.Empty(ControlTableSchedule.Validate(rounds));
    }

    [Theory]
    [InlineData(-1)] // locks before its own round starts
    [InlineData(8)]  // locks after its own round has ended
    public void Validate_FlagsASpreadLockOutsideItsOwnRound(int lockDaysAfterStart) {
        var rounds = new[] { Round("Week 1", Utc(9, 8), Utc(9, 15).AddTicks(-1), Utc(9, 8).AddDays(lockDaysAfterStart)) };

        Assert.Contains("Week 1", Assert.Single(ControlTableSchedule.Validate(rounds)));
    }

    [Fact]
    public void FindMisplacedGames_IsEmpty_WhenEveryGameIsInExactlyOneRound() {
        var a = Game("1", Utc(12, 19, 1));
        var b = Game("2", Utc(12, 31, 1));

        Assert.Empty(ControlTableSchedule.FindMisplacedGames([a, b], [("First Round", [a]), ("Quarterfinals", [b])]));
    }

    [Fact]
    public void FindMisplacedGames_FlagsAGameInNoRound() {
        // The 2027 CFP title game's shape: kickoff 00:30Z the day after its round's last date.
        var title = Game("401", new DateTime(2027, 1, 26, 0, 30, 0, DateTimeKind.Utc));

        var problem = Assert.Single(ControlTableSchedule.FindMisplacedGames([title], [("Championship", [])]));
        Assert.Contains("401", problem);
        Assert.Contains("no round", problem);
    }

    [Fact]
    public void FindMisplacedGames_IgnoresAnEventWithNoCompetition() {
        // The NFL Pro Bowl: EspnApiService strips its AFC/NFC competition, so it isn't a game.
        var proBowl = Game("9", new DateTime(2026, 2, 4, 1, 0, 0, DateTimeKind.Utc));
        proBowl.Competitions = [];

        Assert.Empty(ControlTableSchedule.FindMisplacedGames([proBowl], [("Conference Championships", [])]));
    }

    [Fact]
    public void FindMisplacedGames_FlagsAGameInTwoRounds() {
        var game = Game("7", Utc(12, 8, 1));

        var problem = Assert.Single(ControlTableSchedule.FindMisplacedGames([game], [("Week 13", [game]), ("Week 14", [game])]));
        Assert.Contains("Week 13", problem);
        Assert.Contains("Week 14", problem);
    }
}
