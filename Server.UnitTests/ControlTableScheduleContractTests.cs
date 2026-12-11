using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// frizat-t6x: ESPN's real postseason schedules against the control-table rows the migrations ship,
/// through ScheduleCoverageCheck, the same check ScheduleCheckJob runs daily in prod. This is how
/// the 2027 CFP title game (kickoff 2027-01-26T00:30Z, Mon 7:30 PM ET) was found outside a round
/// that ended 1/25. Postseason only: the regular season would mean fetching every FBS game on
/// every PR.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Contract")]
public class ControlTableScheduleContractTests(PostgresFixture postgres) {
    // Live ESPN, production's clients and fetchers. One day cache per test (xUnit builds a class
    // instance per test): each day is requested once, whether to list games or to place them.
    private static ScheduleCoverageCheck LiveCheck() {
        var dayCache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System);
        var nflApi = EspnContractTests.BuildEspnApiService(dayCache);
        var cfbApi = EspnContractTests.BuildCfbApiService(dayCache);
        return new ScheduleCoverageCheck(nflApi, new NflLiveScoreFetcher(nflApi),
            cfbApi, new CfbLiveScoreFetcher(cfbApi, new ServiceCollection().BuildServiceProvider()), TimeProvider.System);
    }

    [Fact]
    public async Task EveryCfpGameOnEspn_LandsInExactlyOneCfpRound() {
        var slates = (await new CfbRepository(postgres.Factory()).GetAllSlatesAsync()).ToList();

        AssertSound(await LiveCheck().CheckCfbAsync(slates));
    }

    [Fact]
    public async Task EveryNflPostseasonGameOnEspn_LandsInExactlyOnePostseasonWeek() {
        await using var db = postgres.OpenDb();
        var weeks = await db.NflSeasonWeekConfigs.AsNoTracking().ToListAsync();

        AssertSound(await LiveCheck().CheckNflAsync(weeks));
    }

    private static void AssertSound(IReadOnlyList<string> problems) =>
        Assert.True(problems.Count == 0, string.Join("\n", problems));
}
