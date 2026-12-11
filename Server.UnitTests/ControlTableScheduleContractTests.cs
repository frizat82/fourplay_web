using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Repositories;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// frizat-t6x: ESPN's real postseason schedules against the control-table rows the migrations ship.
/// Every game must land in exactly one round, placed by the production fetchers themselves, so a
/// row that would drop a game fails CI before it ships. This is how the 2027 CFP title game
/// (kickoff 2027-01-26T00:30Z, Mon 7:30 PM ET) was found outside a round that ended 1/25.
/// Both sports check every season that isn't over yet. Postseason only: the regular season would
/// mean fetching every FBS game on every PR. A Monday-night regular-season CFB game has the same
/// UTC-date exposure; the off-season move to UTC timestamps (frizat-9i0) removes it at the root.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Contract")]
public class ControlTableScheduleContractTests(PostgresFixture postgres) {
    // Per test (xUnit builds a class instance per test): each day is requested from ESPN once,
    // whether by the test listing games or by the fetcher placing them, as in production.
    private readonly EspnDayCache _dayCache = new(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System);

    [Fact]
    public async Task EveryCfpGameOnEspn_LandsInExactlyOneCfpRound() {
        var api = EspnContractTests.BuildCfbApiService(_dayCache);
        var fetcher = new CfbLiveScoreFetcher(api, new ServiceCollection().BuildServiceProvider());

        var listed = await api.GetCfpGamesAsync();
        Assert.True(listed?.Events is not null, "ESPN didn't answer the CFP schedule request");
        var cfpRounds = (await new CfbRepository(postgres.Factory()).GetAllSlatesAsync()).Where(CfbSlateHelpers.IsCfpSlate);

        foreach (var season in UnfinishedSeasons(cfpRounds, s => s.Season, s => s.EndUtc)) {
            var rounds = new List<(string, IEnumerable<Event>)>();
            foreach (var slate in season)
                rounds.Add(($"CFB {slate.Season} {slate.WeekLabel}", (await fetcher.FetchForSlateAsync(slate, isCurrentSlate: false))?.Events ?? []));

            AssertNoneMisplaced(listed!.Events!.Where(g => g.Season.Year == season.Key), rounds);
        }
    }

    [Fact]
    public async Task EveryNflPostseasonGameOnEspn_LandsInExactlyOnePostseasonWeek() {
        var api = EspnContractTests.BuildEspnApiService(_dayCache);
        var fetcher = new NflLiveScoreFetcher(api);

        await using var db = postgres.OpenDb();
        var postseasonWeeks = await db.NflSeasonWeekConfigs.AsNoTracking().Where(w => w.WeekType == WeekType.Playoff).ToListAsync();

        // One request per day, in sequence: ESPN has blocked us before, so this stays gentle.
        foreach (var season in UnfinishedSeasons(postseasonWeeks, w => w.Season, w => w.WeekEndDatetime)) {
            // Every postseason game ESPN lists across the whole span, gaps between weeks included,
            // then each week's own production fetch.
            var listed = await api.GetScoresByDateRangeAsync(
                DateOnly.FromDateTime(season.Min(w => w.WeekStartDatetime)), DateOnly.FromDateTime(season.Max(w => w.WeekEndDatetime)), postSeason: true);
            Assert.True(listed?.Events is not null, $"ESPN didn't answer the NFL {season.Key} postseason schedule request");
            var rounds = new List<(string, IEnumerable<Event>)>();
            foreach (var week in season)
                rounds.Add(($"NFL {week.Season} {week.WeekLabel}", (await fetcher.FetchForWeekAsync(week))?.Events ?? []));

            AssertNoneMisplaced(listed!.Events!, rounds);
        }
    }

    // A season whose last round has ended can't change, so it isn't re-fetched.
    private static IEnumerable<IGrouping<int, T>> UnfinishedSeasons<T>(IEnumerable<T> rounds, Func<T, int> season, Func<T, DateTime> end) =>
        rounds.GroupBy(season).Where(s => s.Max(end) > DateTime.UtcNow);

    private static void AssertNoneMisplaced(IEnumerable<Event> games, IEnumerable<(string Label, IEnumerable<Event> Games)> rounds) {
        var misplaced = ControlTableSchedule.FindMisplacedGames(games, rounds);
        Assert.True(misplaced.Count == 0, string.Join("\n", misplaced));
    }
}
