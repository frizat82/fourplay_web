using System.Net;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.UnitTests.TestHelpers;
using FourPlayWebApp.Shared.Helpers;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// frizat-fcx.4: reading the men's NCAA Tournament from ESPN. Live ESPN shapes are covered in
// EspnContractTests.
public class CbbEspnTests {
    private static DateTime Utc(int month, int day, int hour, int minute = 0) => new(2027, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static Event Game(string id, DateTime tip) => new() {
        Id = id, Date = tip, Competitions = [new Competition { Id = id, Date = tip }],
    };

    // ---- FilterEventsToTimeWindow ----

    [Fact]
    public void TimeWindow_KeepsGamesTippingInsideIt_BothEndsIncluded_AndComparesTimesNotDates() {
        var start = Utc(3, 18, 10);
        var end = Utc(3, 20, 9, 59).AddSeconds(59);
        var games = new[] {
            Game("early", Utc(3, 18, 9, 59)),     // before the round starts
            Game("first", start),                 // exactly at the start
            Game("late", Utc(3, 20, 2, 30)),      // Fri 10:30 PM ET: a UTC-date filter would drop it from 3/18-3/19
            Game("last", end),                    // exactly at the end
            Game("saturday", Utc(3, 20, 16, 0)),  // Sat noon ET, next round: same UTC date as "late", still out
        };

        Assert.Equal(["first", "late", "last"], GameHelpers.FilterEventsToTimeWindow(games, start, end).Select(g => g.Id));
    }

    // ---- CbbApiService ----

    private static (CbbApiService sut, CapturingHandler handler) Build() {
        var handler = new CapturingHandler();
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://site.web.api.espn.com") };
        return (new CbbApiService(client, NullLogger<CbbApiService>.Instance), handler);
    }

    [Fact]
    public async Task Api_AsksForTournamentGames_OneEasternDayAtATime() {
        var (sut, handler) = Build();

        await sut.GetTournamentGamesAsync(new DateOnly(2027, 3, 18), new DateOnly(2027, 3, 20));

        Assert.Equal(3, handler.RequestUris.Count);
        Assert.All(handler.RequestUris, u => {
            Assert.Contains("/sports/basketball/mens-college-basketball/scoreboard", u.AbsolutePath);
            Assert.Contains("groups=100", u.Query);
        });
        Assert.Equal(["20270318", "20270319", "20270320"],
            handler.RequestUris.Select(u => u.Query.Split('&').Single(p => p.TrimStart('?').StartsWith("dates=")).Split('=')[1]));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public async Task Api_ReportsAFailedResponse_AndWhetherEspnRefusedUs(HttpStatusCode status, bool refused) {
        var (sut, handler) = Build();
        handler.StatusCode = status;
        using var failures = EspnDayCache.TrackFailures();

        await sut.GetTournamentGamesAsync(new DateOnly(2027, 3, 18), new DateOnly(2027, 3, 18));

        Assert.True(failures.AnyFailed);
        Assert.Equal(refused, failures.Refused);
    }

    // ---- CbbLiveScoreFetcher ----

    [Fact]
    public async Task Fetcher_PlacesARoundsGames_ByTipTime_IncludingLateTips() {
        var roundOf64 = new CbbSeasonWeekConfig {
            Season = 2026, IvLeagueWeekNumber = 1, WeekLabel = "Round of 64", WeekType = WeekType.Playoff,
            WeekStartDatetime = Utc(3, 18, 10), WeekEndDatetime = Utc(3, 20, 9, 59).AddSeconds(59), SpreadLockDatetime = Utc(3, 18, 10),
        };
        var api = Substitute.For<ICbbApiService>();
        api.GetTournamentGamesAsync(new DateOnly(2027, 3, 18), new DateOnly(2027, 3, 19)).Returns(new EspnScores {
            Events = [Game("thu", Utc(3, 18, 16, 15)), Game("fri-late", Utc(3, 20, 2, 30)), Game("sat-r32", Utc(3, 20, 16, 10))],
        });

        var games = await new CbbLiveScoreFetcher(api).FetchForRoundAsync(roundOf64);

        Assert.Equal(["thu", "fri-late"], games!.Events!.Select(g => g.Id));
    }

    [Fact]
    public async Task Fetcher_ReturnsNull_WhenEspnHasNothingForTheRound() {
        var api = Substitute.For<ICbbApiService>();
        api.GetTournamentGamesAsync(default, default).ReturnsForAnyArgs((EspnScores?)null);
        var round = new CbbSeasonWeekConfig { WeekStartDatetime = Utc(3, 18, 10), WeekEndDatetime = Utc(3, 20, 9, 59) };

        Assert.Null(await new CbbLiveScoreFetcher(api).FetchForRoundAsync(round));
    }

    // ---- Odds ----

    [Fact]
    public async Task Odds_AskEspnsMensCollegeBasketballLeague() {
        var handler = new CapturingHandler { ResponseBody = """{"count":0,"items":[]}""" };
        var odds = new EspnCoreOddsService(new HttpClient(handler) { BaseAddress = new Uri("http://sports.core.api.espn.com") });

        await odds.GetCbbEventsWithOddsAsync(401856600);
        await odds.GetCbbEventsWithOddsAsync(401856600, 100);

        Assert.Equal([
            "/v2/sports/basketball/leagues/mens-college-basketball/events/401856600/competitions/401856600/odds",
            "/v2/sports/basketball/leagues/mens-college-basketball/events/401856600/competitions/401856600/odds/100",
        ], handler.RequestUris.Select(u => u.AbsolutePath));
    }
}
