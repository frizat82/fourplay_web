using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models.Enum;
using NSubstitute;
using Quartz;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// frizat-hfv: the daily prod job runs ScheduleCoverageCheck on prod's own rows and fails (so
// JobFailureAlertListener alerts the job-failure Discord channel) when anything's wrong.
public class ScheduleCheckJobTests {
    private readonly ILeagueRepository _leagueRepo = Substitute.For<ILeagueRepository>();
    private readonly ICfbRepository _cfbRepo = Substitute.For<ICfbRepository>();

    private ScheduleCheckJob Job() => new(_leagueRepo, _cfbRepo, new ScheduleCoverageCheck(
        Substitute.For<IEspnApiService>(), Substitute.For<INflLiveScoreFetcher>(),
        Substitute.For<ICfbApiService>(), Substitute.For<ICfbLiveScoreFetcher>(),
        new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero))));

    private static NflSeasonWeekConfig Week(string label, DateTime start, DateTime spreadLock) => new() {
        Season = 2026, WeekLabel = label, WeekType = WeekType.RegularSeason, ScoringFormat = ScoringFormat.Standard,
        WeekStartDatetime = start, WeekEndDatetime = start.AddDays(7).AddSeconds(-1), SpreadLockDatetime = spreadLock,
        RequiredPicks = 4, InScopeIvLeague = true,
    };

    private static CfbSeasonWeekConfig Slate(string label, DateOnly start, DateTime spreadLock) => new() {
        Season = 2026, WeekLabel = label, WeekType = WeekType.RegularSeason, ScoringFormat = ScoringFormat.Standard,
        IvLeagueWeekNumber = 15, InScopeIvLeague = true, RequiredPicks = 4,
        WeekStartDate = start, WeekEndDate = start.AddDays(6), SpreadLockDatetime = spreadLock,
    };

    private static readonly DateTime Week15Start = new(2026, 12, 15, 5, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Execute_Succeeds_WhenBothSportsAreSound() {
        _leagueRepo.GetNflSeasonWeekConfigsAsync().Returns([Week("Week 15", Week15Start, Week15Start.AddDays(2))]);
        _cfbRepo.GetAllSlatesAsync().Returns([Slate("Army-Navy", new DateOnly(2026, 12, 15), Week15Start.AddDays(2))]);

        await Job().Execute(Substitute.For<IJobExecutionContext>());
    }

    // One sport's check blowing up (an ESPN timeout, say) must not cost the other sport its check,
    // nor replace the problems already found with a bare exception message.
    [Fact]
    public async Task Execute_OneSportThrowing_StillChecksAndReportsTheOther() {
        _leagueRepo.GetNflSeasonWeekConfigsAsync().Returns<List<NflSeasonWeekConfig>>(_ => throw new TaskCanceledException("ESPN timed out"));
        _cfbRepo.GetAllSlatesAsync().Returns([Slate("Army-Navy", new DateOnly(2026, 12, 15), Week15Start.AddDays(30))]);

        var failure = await Assert.ThrowsAsync<JobExecutionException>(() => Job().Execute(Substitute.For<IJobExecutionContext>()));

        Assert.Contains("NFL check failed: ESPN timed out", failure.Message);
        Assert.Contains("CFB 2026 Army-Navy", failure.Message);
    }

    [Fact]
    public async Task Execute_Fails_NamingEveryProblem_FromBothSports() {
        _leagueRepo.GetNflSeasonWeekConfigsAsync().Returns([Week("Week 15", Week15Start, Week15Start.AddDays(-9))]);
        _cfbRepo.GetAllSlatesAsync().Returns([Slate("Army-Navy", new DateOnly(2026, 12, 15), Week15Start.AddDays(30))]);

        var failure = await Assert.ThrowsAsync<JobExecutionException>(() => Job().Execute(Substitute.For<IJobExecutionContext>()));

        Assert.Contains("NFL 2026 Week 15", failure.Message);
        Assert.Contains("CFB 2026 Army-Navy", failure.Message);
    }
}
