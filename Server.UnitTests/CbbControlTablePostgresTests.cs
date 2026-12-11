using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// frizat-fcx.1: the men's basketball control table as the migration ships it, on real Postgres.
/// </summary>
[Collection(PostgresCollection.Name)]
public class CbbControlTablePostgresTests(PostgresFixture postgres) {
    private static DateTime Utc(int month, int day, int hour, int minute = 0) => new(2027, month, day, hour, minute, 0, DateTimeKind.Utc);

    private async Task<List<CbbSeasonWeekConfig>> RowsAsync() {
        await using var db = postgres.OpenDb();
        return await db.CbbSeasonWeekConfigs.AsNoTracking().Where(r => r.Season == 2026).ToListAsync();
    }

    private static SeasonWindowResolver.WeekWindow Window(CbbSeasonWeekConfig r) =>
        new(r.Season, r.WeekStartDatetime, r.WeekEndDatetime, r.SpreadLockDatetime);

    [Fact]
    public async Task The2027Tournament_HasItsSixRounds_WithTheirPickCounts() {
        var rounds = (await RowsAsync()).Where(r => r.InScopeIvLeague).OrderBy(r => r.IvLeagueWeekNumber)
            .Select(r => (r.IvLeagueWeekNumber, r.WeekLabel, r.ScoringFormat, r.RequiredPicks)).ToList();

        Assert.Equal([
            (1, "Round of 64", ScoringFormat.Standard, 4),
            (2, "Round of 32", ScoringFormat.Standard, 4),
            (3, "Sweet 16", ScoringFormat.Standard, 4),
            (4, "Elite 8", ScoringFormat.Conference, 2),
            (5, "Final Four", ScoringFormat.Conference, 2),
            (6, "Championship", ScoringFormat.Final, 1),
        ], rounds);
    }

    [Fact]
    public async Task EveryShippedRow_MeetsTheScheduleRules_AndEveryBoundaryIsAt10Z() {
        var rows = await RowsAsync();

        Assert.NotEmpty(rows);
        var problems = ControlTableSchedule.Validate(rows.Select(r => new ControlTableSchedule.Round($"CBB {r.Season} {r.WeekLabel}", Window(r))));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // Contiguous, starting at 10:00Z each: no gaps between rows (the gaps between rounds are rows).
        var ordered = rows.OrderBy(r => r.WeekStartDatetime).ToList();
        Assert.All(ordered, r => Assert.Equal(new TimeOnly(10, 0), TimeOnly.FromDateTime(r.WeekStartDatetime)));
        Assert.All(ordered.Zip(ordered.Skip(1)), p => Assert.Equal(p.Second.WeekStartDatetime, p.First.WeekEndDatetime.AddSeconds(1)));
    }

    // The round being played stays current until it ends, late tips included (frizat-g0s), using
    // the in-scope rounds the way the CFB resolver does.
    [Theory]
    [InlineData(3, 19, 16, 15, "Round of 64")]  // Fri 3/19 12:15 PM ET, first Friday tip
    [InlineData(3, 20, 2, 30, "Round of 64")]   // Fri 3/19 10:30 PM ET, a late Round of 64 tip
    [InlineData(3, 20, 10, 0, "Round of 32")]   // Sat 3/20 6:00 AM ET
    [InlineData(3, 27, 2, 35, "Sweet 16")]      // Fri 3/26 10:35 PM ET, a late Sweet 16 tip
    [InlineData(4, 4, 1, 20, "Final Four")]     // Sat 4/3 9:20 PM ET, the second semifinal
    [InlineData(4, 6, 0, 50, "Championship")]   // Mon 4/5 8:50 PM ET, the title game
    public async Task TheCurrentRound_IsTheOneBeingPlayed(int month, int day, int hour, int minute, string expected) {
        var rounds = (await RowsAsync()).Where(r => r.InScopeIvLeague).ToList();
        var windows = rounds.Select(Window).ToList();

        var current = SeasonWindowResolver.ResolveCurrentWeek(windows, Utc(month, day, hour, minute));

        Assert.Equal(expected, rounds[windows.IndexOf(current!.Value)].WeekLabel);
    }

    [Theory]
    [InlineData("Standard", 3, true, 1, "Playoff", true)]       // picks don't match the format
    [InlineData("Standard", 4, false, 1, "Playoff", true)]      // a numbered round must be in scope
    [InlineData("Standard", 4, true, null, "Playoff", true)]    // an in-scope round needs a number
    [InlineData("Standard", 4, true, 1, "Playoff", false)]      // a playoff round is postseason
    [InlineData("None", 0, true, 1, "Playoff", true)]           // an in-scope round asks for 1-4 picks
    public async Task TheDatabase_RejectsABadRow(string format, int picks, bool inScope, int? number, string weekType, bool postseason) {
        await using var db = postgres.OpenDb();
        var bad = $"""
            INSERT INTO "CbbSeasonWeekConfigs" ("Season", "IvLeagueWeekNumber", "WeekLabel", "WeekType", "ScoringFormat", "InScopeIvLeague",
                "WeekStartDatetime", "WeekEndDatetime", "SpreadLockDatetime", "IsPostSeason", "RequiredPicks")
            VALUES (1999, {(number is null ? "NULL" : number.ToString())}, 'Bad', '{weekType}', '{format}', {inScope},
                '1999-03-18 10:00Z', '1999-03-20 09:59:59Z', '1999-03-18 10:00Z', {postseason}, {picks})
            """;

        // A check constraint, specifically: not any error (a typo'd statement would also throw).
        var violation = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(bad));
        Assert.Equal(PostgresErrorCodes.CheckViolation, violation.SqlState);
        Assert.StartsWith("CK_CbbSeasonWeekConfigs_", violation.ConstraintName);
    }
}
