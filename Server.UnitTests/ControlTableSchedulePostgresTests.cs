using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// frizat-t6x: every control-table row the migrations ship meets the schedule rules, so a bad
/// schedule fails CI instead of reaching prod. Read from a really migrated database, through the
/// same readers production uses (CFB: only in-scope rows are slates). Rows that exist only in
/// prod (edited by hand, or seeded before the table had a migration) aren't here; the daily prod
/// check (frizat-hfv) covers those.
/// </summary>
[Collection(PostgresCollection.Name)]
public class ControlTableSchedulePostgresTests(PostgresFixture postgres) {
    [Fact]
    public async Task EveryShippedNflRow_MeetsTheScheduleRules() {
        await using var db = postgres.OpenDb();
        var rounds = (await db.NflSeasonWeekConfigs.AsNoTracking().ToListAsync())
            .Select(c => new ControlTableSchedule.Round($"NFL {c.Season} {c.WeekLabel}", NflCurrentWeekService.WeekWindow(c)))
            .ToList();

        AssertNoProblems(rounds);
    }

    [Fact]
    public async Task EveryShippedCfbSlate_MeetsTheScheduleRules() {
        var rounds = CfbCurrentSlateService.BuildSlateWindows(await new CfbRepository(postgres.Factory()).GetAllSlatesAsync())
            .Select(sw => new ControlTableSchedule.Round($"CFB {sw.Slate.Season} {sw.Slate.WeekLabel}", sw.Window))
            .ToList();

        AssertNoProblems(rounds);
    }

    private static void AssertNoProblems(List<ControlTableSchedule.Round> rounds) {
        Assert.NotEmpty(rounds);
        var problems = ControlTableSchedule.Validate(rounds);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
