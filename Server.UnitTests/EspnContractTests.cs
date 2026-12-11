using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Shared.Helpers.Extensions;
using Microsoft.Extensions.Logging;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// frizat-703.5: contract tests against the REAL ESPN + odds APIs (no mocks, real network).
/// Proves our DTOs/parsers still match ESPN's actual wire shape, not just our frozen fixtures.
/// Runs in every CI build (ci.yml's backend `dotnet test`), so ESPN wire-shape drift fails the
/// build the day it happens (frizat-iwi). They used to run only in a weekly, separate workflow
/// that sat red for a month unnoticed. The "Contract" trait stays so they can still be run
/// alone: `dotnet test --filter Category=Contract`.
///
/// Consolidates two pre-existing untagged live-API tests (EspnApiServiceIntegrationTests,
/// EspnCoreOddsServiceLiveApiTests) that were previously running in every default `dotnet test`
/// with a hardcoded 2024 season and a pinned event ID — both removed here in favor of
/// data-tolerant assertions that don't rot as ESPN's historical data ages.
/// </summary>
[Trait("Category", "Contract")]
public class EspnContractTests
{
    // NFL's fixed 32-team universe — ground truth for the zero-unmapped-abbreviation check.
    private static readonly HashSet<string> KnownNflAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "ARI", "ATL", "BAL", "BUF", "CAR", "CHI", "CIN", "CLE", "DAL", "DEN", "DET", "GB",
        "HOU", "IND", "JAC", "KC", "LAC", "LAR", "LV", "MIA", "MIN", "NE", "NO", "NYG",
        "NYJ", "PHI", "PIT", "SEA", "SF", "TB", "TEN", "WAS",
    };

    // Same hosts and User-Agent as production: both come from EspnHttpClients, the one
    // configuration Program.cs registers all three ESPN clients with.
    private static HttpClient BuildEspnHttpClient(Action<HttpClient> configure) {
        // These run in every CI build now (frizat-iwi) — cap a slow ESPN well below the 100s default.
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        configure(client);
        return client;
    }

    internal static EspnApiService BuildEspnApiService(EspnDayCache? dayCache = null) =>
        new(BuildEspnHttpClient(EspnHttpClients.ConfigureScoreboard),
            new LoggerFactory().CreateLogger<EspnApiService>(), dayCache);

    internal static CfbApiService BuildCfbApiService(EspnDayCache? dayCache = null) =>
        new(BuildEspnHttpClient(EspnHttpClients.ConfigureScoreboard),
            new LoggerFactory().CreateLogger<CfbApiService>(), dayCache);

    internal static CbbApiService BuildCbbApiService(EspnDayCache? dayCache = null) =>
        new(BuildEspnHttpClient(EspnHttpClients.ConfigureScoreboard),
            new LoggerFactory().CreateLogger<CbbApiService>(), dayCache);

    // frizat-fcx.4: the 2026 men's tournament, Thursday's Round of 64 (16 games). groups=100 must
    // return only tournament games, in ESPN's wire shape.
    [Fact]
    public async Task CbbScoreboard_TournamentDay_ReturnsOnlyThatDaysTournamentGames()
    {
        var scores = await BuildCbbApiService().GetTournamentGamesAsync(new DateOnly(2026, 3, 19), new DateOnly(2026, 3, 19));

        Assert.NotNull(scores?.Events);
        Assert.Equal(16, scores!.Events!.Length);
        Assert.All(scores.Events, e => {
            Assert.Equal(3, e.Season.Type); // postseason
            Assert.Equal(2026, e.Season.Year);
            Assert.Equal(2, e.Competitions.Single().Competitors.Length);
        });
    }

    // The 2026 title game (MICH vs CONN, tipped 2026-04-07T00:50Z): DraftKings (provider 100) odds.
    [Fact]
    public async Task CbbOdds_TitleGame_DeserializesRealWireShape()
    {
        var odds = await BuildOddsService().GetCbbEventsWithOddsAsync(401856600, 100);

        Assert.NotNull(odds);
        Assert.Equal(-6.5, odds!.Spread); // MICH -6.5, as ESPN listed it
    }

    private static EspnCoreOddsService BuildOddsService() =>
        new(BuildEspnHttpClient(EspnHttpClients.ConfigureOdds));

    [Fact]
    public async Task NflScoreboard_RecentRegularSeasonWeek_DeserializesRealWireShape()
    {
        // frizat-11t (NFL mirror): date-range now, not week=N — 2025 season Week 10's real window.
        var scores = await BuildEspnApiService().GetScoresByDateRangeAsync(
            new DateOnly(2025, 11, 6), new DateOnly(2025, 11, 12));

        Assert.NotNull(scores);
        Assert.NotEmpty(scores!.Events);
        Assert.NotEmpty(scores.Leagues!.First().Name);

        var competition = scores.Events.First().Competitions.First();
        var competitor = competition.Competitors.First();
        Assert.False(string.IsNullOrWhiteSpace(competitor.Team.Abbreviation));
        Assert.NotNull(competition.Status?.Type?.Name);
    }

    [Fact]
    public async Task NflScoreboard_PostseasonWeek_DeserializesRealWireShapeAndFlagsPostSeason()
    {
        // Wild Card round of the completed 2025 season.
        var scores = await BuildEspnApiService().GetScoresByDateRangeAsync(
            new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 13), postSeason: true);

        Assert.NotNull(scores);
        Assert.NotEmpty(scores!.Events);
        // Per-event, not scores.IsPostSeason(): since ~2026-09 ESPN's single-day (dates=YYYYMMDD)
        // responses omit the top-level `season` object, but every event still carries its own
        // season.type — which is what NflScoresJob/NFLSpreadJob actually persist (x.Season).
        Assert.All(scores.Events, e => Assert.True(e.IsPostSeason(), $"event {e.Id} not flagged postseason"));
    }

    [Fact]
    public async Task CfbScoreboard_RegularSeasonWeek_DeserializesRealWireShape()
    {
        // frizat-11t: date-range now, not week=N — 2025 season Week 10's real window (matches
        // DemoDataSeeder's CfbSeasonWeekConfig seed row for the same week).
        var scores = await BuildCfbApiService().GetScoresByDateRangeAsync(
            new DateOnly(2025, 10, 25), new DateOnly(2025, 11, 1));

        Assert.NotNull(scores);
        Assert.NotEmpty(scores!.Events);
        var competitor = scores.Events.First().Competitions.First().Competitors.First();
        Assert.False(string.IsNullOrWhiteSpace(competitor.Team.Abbreviation));
    }

    [Fact]
    public async Task CfbScoreboard_CfpWeek999Bucket_DeserializesRealWireShape()
    {
        var scores = await BuildCfbApiService().GetCfpGamesAsync();

        Assert.NotNull(scores);
        Assert.NotEmpty(scores!.Events);
        // The week=999 bucket spans every CFP round at once — confirm it isn't collapsed to one date.
        var distinctDates = scores.Events.Select(e => e.Date.Date).Distinct().Count();
        Assert.True(distinctDates > 1, "Expected the CFP bucket to span more than one date across rounds.");
    }

    [Fact]
    public async Task NflTeamAbbreviations_FullSeason_AllMapToKnown32TeamSet()
    {
        var espn = BuildEspnApiService();
        // frizat-11t (NFL mirror): date-range now, not a bare year — covers the full 2025
        // regular season plus its postseason, one call per season type (ESPN disambiguates by
        // seasontype, not by date range alone).
        var regular = await espn.GetScoresByDateRangeAsync(new DateOnly(2025, 9, 1), new DateOnly(2026, 1, 10));
        var postseason = await espn.GetScoresByDateRangeAsync(new DateOnly(2026, 1, 10), new DateOnly(2026, 2, 15), postSeason: true);
        Assert.NotNull(regular);
        Assert.NotNull(postseason);

        var seenAbbreviations = (regular!.Events ?? []).Concat(postseason!.Events ?? [])
            .SelectMany(e => e.Competitions)
            .SelectMany(c => c.Competitors)
            .Select(c => c.Team.Abbreviation)
            .Distinct()
            .ToList();

        var unmapped = seenAbbreviations.Where(a => !KnownNflAbbreviations.Contains(a)).ToList();
        Assert.True(unmapped.Count == 0,
            $"Unmapped NFL abbreviations found in live data: {string.Join(", ", unmapped)}");
    }

    [Fact]
    public async Task Odds_ForRealNflEvent_DeserializesRealWireShape()
    {
        var scores = await BuildEspnApiService().GetScoresByDateRangeAsync(new DateOnly(2025, 11, 6), new DateOnly(2025, 11, 12));
        Assert.NotNull(scores);
        var eventId = int.Parse(scores!.Events.First().Id);

        var odds = await BuildOddsService().GetEventsWithOddsAsync(eventId);

        Assert.NotNull(odds);
        Assert.NotNull(odds!.Items);
    }

    [Fact]
    public async Task Odds_ForUnknownProvider_ReturnsNullNotException()
    {
        var scores = await BuildEspnApiService().GetScoresByDateRangeAsync(new DateOnly(2025, 11, 6), new DateOnly(2025, 11, 12));
        Assert.NotNull(scores);
        var eventId = int.Parse(scores!.Events.First().Id);

        var odds = await BuildOddsService().GetEventsWithOddsAsync(eventId, providerId: -1);

        Assert.Null(odds);
    }
}
