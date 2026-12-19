using System.Net;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;
using NSubstitute;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// frizat-hfv: the check the daily prod job and the CI contract tests share. ESPN is substituted
// here; ControlTableScheduleContractTests runs the same check against live ESPN.
public class ScheduleCoverageCheckTests {
    // During the CFP and the day before the NFL's Wild Card: both postseasons are within a week.
    private static readonly DateTimeOffset InPostseason = new(2027, 1, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly IEspnApiService _nflApi = Substitute.For<IEspnApiService>();
    private readonly INflLiveScoreFetcher _nflFetcher = Substitute.For<INflLiveScoreFetcher>();
    private readonly ICfbApiService _cfbApi = Substitute.For<ICfbApiService>();
    private readonly ICfbLiveScoreFetcher _cfbFetcher = Substitute.For<ICfbLiveScoreFetcher>();

    private ScheduleCoverageCheck Check(DateTimeOffset? now = null) =>
        new(_nflApi, _nflFetcher, _cfbApi, _cfbFetcher, new FakeTimeProvider(now ?? InPostseason));

    private static Event Game(string id, DateTime kickoff, int season) => new() {
        Id = id,
        Date = kickoff,
        Season = new Season { Year = season },
        Competitions = [new Competition { Id = id, Date = kickoff }],
    };

    private static EspnScores Scores(params Event[] games) => new() { Events = games };

    // What the ESPN services do on a failed response: report it to the caller's failure scope.
    private static EspnScores? Fails(HttpStatusCode status = HttpStatusCode.ServiceUnavailable) {
        EspnDayCache.ReportStatus(status);
        return null;
    }

    private static CfbSeasonWeekConfig Slate(string label, DateOnly start, DateOnly end, int season = 2026) => new() {
        Season = season, WeekLabel = label, WeekType = WeekType.Playoff, ScoringFormat = ScoringFormat.Divisional,
        InScopeIvLeague = true, IvLeagueWeekNumber = 15, IsPostSeason = true, RequiredPicks = 3,
        WeekStartDate = start, WeekEndDate = end,
        SpreadLockDatetime = start.ToDateTime(new TimeOnly(14, 0), DateTimeKind.Utc),
    };

    private static NflSeasonWeekConfig Week(string label, DateTime start, DateTime end, int season = 2026) => new() {
        Season = season, WeekLabel = label, WeekType = WeekType.Playoff, ScoringFormat = ScoringFormat.Divisional,
        WeekStartDatetime = start, WeekEndDatetime = end, SpreadLockDatetime = start.AddDays(3),
        IsPostSeason = true, RequiredPicks = 3, InScopeIvLeague = true,
    };

    private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static readonly NflSeasonWeekConfig WildCard = Week("Wild Card Weekend", Utc(2027, 1, 13, 5), Utc(2027, 1, 20, 4, 59));
    private static readonly NflSeasonWeekConfig Divisional = Week("Divisional Round", Utc(2027, 1, 21, 5), Utc(2027, 1, 27, 4, 59));

    // ---- CFB ----

    [Fact]
    public async Task Cfb_IsSound_WhenEveryCfpGameIsInItsRound() {
        var semi = Game("1", Utc(2027, 1, 15, 0, 30), 2026);
        var slate = Slate("CFP Semifinals", new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 18));
        _cfbApi.GetCfpGamesAsync().Returns(Scores(semi));
        _cfbFetcher.FetchForSlateAsync(slate, false).Returns(Scores(semi));

        Assert.Empty(await Check().CheckCfbAsync([slate]));
    }

    [Fact]
    public async Task Cfb_FlagsACfpGameOutsideEveryRound() {
        // The 2027 title game against the row as first shipped: kickoff 1/26 00:30Z, round ends 1/25.
        var title = Game("401874322", Utc(2027, 1, 26, 0, 30), 2026);
        var slate = Slate("CFP National Championship", new DateOnly(2027, 1, 19), new DateOnly(2027, 1, 25));
        _cfbApi.GetCfpGamesAsync().Returns(Scores(title));
        _cfbFetcher.FetchForSlateAsync(slate, false).Returns(Scores());

        var problem = Assert.Single(await Check().CheckCfbAsync([slate]));
        Assert.Contains("401874322", problem);
    }

    [Fact]
    public async Task Cfb_SkipsASeasonThatIsOver() {
        // Last season's rows: a game outside them and a lock outside its round, neither checked.
        var oldGame = Game("9", Utc(2026, 1, 21, 0, 30), 2025);
        var old = Slate("CFP National Championship", new DateOnly(2026, 1, 13), new DateOnly(2026, 1, 19), season: 2025);
        old.SpreadLockDatetime = Utc(2025, 12, 1);
        _cfbApi.GetCfpGamesAsync().Returns(Scores(oldGame));

        Assert.Empty(await Check().CheckCfbAsync([old]));
        await _cfbFetcher.DidNotReceiveWithAnyArgs().FetchForSlateAsync(default!, default);
    }

    [Fact]
    public async Task Cfb_FlagsOverlappingRoundsInASeasonThatIsNotOver() {
        var semis = Slate("CFP Semifinals", new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 19));
        var title = Slate("CFP National Championship", new DateOnly(2027, 1, 19), new DateOnly(2027, 1, 26));
        _cfbApi.GetCfpGamesAsync().Returns(Scores());

        var problem = Assert.Single(await Check().CheckCfbAsync([semis, title]));
        Assert.Contains("overlaps", problem);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ESPN")]
    [InlineData(HttpStatusCode.Forbidden, EspnDayCache.RefusedMessage)]
    public async Task Cfb_SaysSo_WhenEspnFails(HttpStatusCode status, string expected) {
        var slate = Slate("CFP Semifinals", new DateOnly(2027, 1, 12), new DateOnly(2027, 1, 18));
        _cfbApi.GetCfpGamesAsync().Returns(_ => Fails(status));

        Assert.Contains(expected, Assert.Single(await Check().CheckCfbAsync([slate])));
    }

    // ---- NFL ----

    [Fact]
    public async Task Nfl_FlagsAPostseasonGameInAGapBetweenWeeks() {
        var inGap = Game("77", Utc(2027, 1, 20, 23), 2026); // between the two weeks
        var placed = Game("78", Utc(2027, 1, 16, 21), 2026);
        _nflApi.GetScoresByDateRangeAsync(default, default, default).ReturnsForAnyArgs(Scores(inGap, placed));
        _nflFetcher.FetchForWeekAsync(WildCard).Returns(Scores(placed));
        _nflFetcher.FetchForWeekAsync(Divisional).Returns(Scores());

        var problem = Assert.Single(await Check().CheckNflAsync([WildCard, Divisional]));
        Assert.Contains("77", problem);
    }

    // A game ESPN moves just outside the rows (a Super Bowl pushed back a week, a Wild Card game a
    // day early) is still listed, so it's flagged rather than never seen.
    [Fact]
    public async Task Nfl_ListsGamesBeyondThePostseasonRows() {
        await Check().CheckNflAsync([WildCard, Divisional]);

        await _nflApi.Received(1).GetScoresByDateRangeAsync(new DateOnly(2027, 1, 6), new DateOnly(2027, 2, 10), true);
    }

    [Fact]
    public async Task Nfl_NoPostseasonGamesListedYet_IsNotAProblem() {
        // ESPN answers, but with no postseason games: the range fetch returns null.
        _nflApi.GetScoresByDateRangeAsync(default, default, default).ReturnsForAnyArgs((EspnScores?)null);

        Assert.Empty(await Check().CheckNflAsync([WildCard]));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ESPN")]
    [InlineData(HttpStatusCode.Forbidden, EspnDayCache.RefusedMessage)]
    public async Task Nfl_SaysSo_WhenEspnFails(HttpStatusCode status, string expected) {
        _nflApi.GetScoresByDateRangeAsync(default, default, default).ReturnsForAnyArgs(_ => Fails(status));

        Assert.Contains(expected, Assert.Single(await Check().CheckNflAsync([WildCard])));
    }

    [Fact]
    public async Task Nfl_ARoundFetchFailing_IsReportedAsEspnFailing_NotAsMisplacedGames() {
        var game = Game("78", Utc(2027, 1, 16, 21), 2026);
        _nflApi.GetScoresByDateRangeAsync(default, default, default).ReturnsForAnyArgs(Scores(game));
        _nflFetcher.FetchForWeekAsync(WildCard).Returns(_ => Fails());

        var problem = Assert.Single(await Check().CheckNflAsync([WildCard]));
        Assert.Contains("ESPN", problem);
        Assert.DoesNotContain("no round", problem);
    }

    [Fact]
    public async Task Nfl_AsksEspnOnlyInTheWeekBeforeThePostseason() {
        var eightDaysOut = new DateTimeOffset(2027, 1, 5, 5, 0, 0, TimeSpan.Zero); // Wild Card starts 1/13 05:00Z

        Assert.Empty(await Check(eightDaysOut).CheckNflAsync([WildCard, Divisional]));
        await _nflApi.DidNotReceiveWithAnyArgs().GetScoresByDateRangeAsync(default, default, default);
    }

    [Fact]
    public async Task Nfl_OnlyChecksPlayoffWeeks_AndNoEspnCallWhenNoPostseasonIsLeft() {
        var regular = Week("Week 18", Utc(2027, 1, 5, 5), Utc(2027, 1, 12, 4, 59));
        regular.WeekType = WeekType.RegularSeason;
        var oldSuperBowl = Week("Super Bowl LX", Utc(2026, 2, 3, 5), Utc(2026, 2, 10, 4, 59), season: 2025);

        Assert.Empty(await Check().CheckNflAsync([regular, oldSuperBowl]));
        await _nflApi.DidNotReceiveWithAnyArgs().GetScoresByDateRangeAsync(default, default, default);
    }

    [Fact]
    public async Task Nfl_ValidatesEveryRowOfASeasonThatIsNotOver() {
        var week18 = Week("Week 18", Utc(2027, 1, 12, 5), Utc(2027, 1, 19, 4, 59));
        week18.WeekType = WeekType.RegularSeason;
        week18.SpreadLockDatetime = Utc(2026, 12, 1); // before its own week

        Assert.Contains("Week 18", Assert.Single(await Check().CheckNflAsync([week18])));
    }
}
