using FourPlayWebApp.Shared.Models.Data.Dtos;
using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using NSubstitute;
using Quartz;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// CFP week=999/date-filter and ranked-team-filter behavior is tested directly in
/// CfbLiveScoreFetcherTests (frizat-703.6) — this file only tests what CfbSpreadJob does with
/// whatever the fetcher returns: filter to scheduled-only, fetch odds, save.
/// </summary>
public class CfbSpreadJobTests
{
    private readonly ICfbLiveScoreFetcher _fetcher;
    private readonly IEspnCoreOddsService _oddsService;
    private readonly ICfbRepository _repo;
    private readonly ICfbCurrentSlateService _currentSlateService;
    private readonly IJobExecutionContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly IJobObserverService _observer;
    private readonly ISpreadsPostedNotificationService _spreadsPosted = Substitute.For<ISpreadsPostedNotificationService>();

    // Fixed, controlled "now" — not tied to the real wall clock, so lock-time boundary tests are
    // deterministic regardless of when the suite actually runs.
    private static readonly DateTimeOffset FakeNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime PastLockTime = FakeNow.UtcDateTime.AddDays(-1);
    private static readonly DateTime FutureLockTime = FakeNow.UtcDateTime.AddDays(1);

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider {
        public override DateTimeOffset GetUtcNow() => now;
    }

    public CfbSpreadJobTests()
    {
        _fetcher = Substitute.For<ICfbLiveScoreFetcher>();
        _oddsService = Substitute.For<IEspnCoreOddsService>();
        _repo = Substitute.For<ICfbRepository>();
        _currentSlateService = Substitute.For<ICfbCurrentSlateService>();
        _context = Substitute.For<IJobExecutionContext>();
        _timeProvider = new FakeTimeProvider(FakeNow);
        _observer = Substitute.For<IJobObserverService>();

        _context.MergedJobDataMap.Returns(new JobDataMap());
        var jobDetail = Substitute.For<IJobDetail>();
        jobDetail.Key.Returns(new JobKey("CfbSpreadJob-test"));
        _context.JobDetail.Returns(jobDetail);
    }

    private CfbSpreadJob BuildJob() => new(_fetcher, _oddsService, _repo, _currentSlateService, _timeProvider, _observer, _spreadsPosted);

    private static CfbSeasonWeekConfig BuildSlate(int slateId = 1) => new()
    {
        Id = slateId, Season = 2025, IvLeagueWeekNumber = 1, InScopeIvLeague = true,
        WeekLabel = "Week 1", WeekStartDate = new DateOnly(2025, 12, 19),
        WeekEndDate   = new DateOnly(2025, 12, 20),

        ScoringFormat = ScoringFormat.Standard,
    };

    // Wires a CfbSeasonWeekConfig entity as "the current slate" — both the CfbSlateInfo the current-slate
    // service resolves to and the full entity GetSlateByIdAsync returns, matching how the job
    // now actually looks up its target slate (mirrors NflSpreadJob's single-week scope).
    private void SetCurrentSlate(CfbSeasonWeekConfig slate, DateTime? lockDatetime = null)
    {
        _currentSlateService.GetCurrentSlateAsync().Returns(new CfbSlateInfo(
            slate.Id, slate.Season, slate.SlateNumber, slate.WeekLabel,
            slate.WeekStartDate, slate.WeekEndDate, lockDatetime ?? PastLockTime, slate.IsPostSeason, slate.RequiredPicks));
        _repo.GetSlateByIdAsync(slate.Id).Returns(slate);
    }

    private static EspnScores BuildScoreboard(
        string eventId = "401677183",
        string homeAbbr = "ORE", string awayAbbr = "OSU",
        TypeName status = TypeName.StatusScheduled,
        DateTimeOffset? date = null,
        int? homeRank = null, int? awayRank = null)
    {
        var competition = new Competition {
            Date = date ?? new DateTimeOffset(2025, 12, 19, 18, 0, 0, TimeSpan.Zero), // Friday
            Competitors = [
                new Competitor { HomeAway = HomeAway.Home, Score = 0, Team = new EspnTeam { Abbreviation = homeAbbr }, Records = [],
                    CuratedRank = homeRank is { } hr ? new CuratedRankInfo { Current = hr } : null },
                new Competitor { HomeAway = HomeAway.Away,  Score = 0, Team = new EspnTeam { Abbreviation = awayAbbr }, Records = [],
                    CuratedRank = awayRank is { } ar ? new CuratedRankInfo { Current = ar } : null },
            ],
            Status = new EspnStatus { Type = new StatusType { Name = status, Description = status switch {
                TypeName.StatusFinal => Description.Final,
                TypeName.StatusHalftime => Description.Halftime,
                TypeName.StatusInProgress => Description.InProgress,
                TypeName.StatusScheduled => Description.Scheduled,
                _ => Description.EndOfPeriod,
            } } },
            Odds = [],
        };
        return new EspnScores {
            Season = new Season { Year = 2025, Type = 3 },
            Week = new Week { Number = 1 },
            Events = [new Event { Id = eventId, Season = new Season { Year = 2025, Type = 3 }, Week = new Week { Number = 1 }, Competitions = [competition] }],
        };
    }

    private static EspnCoreOddsItem BuildOdds(string homeSpread = "-7.5", string awaySpread = "+7.5", double ou = 52.5) =>
        new() {
            HomeTeamOdds = new EspnCoreTeamOdds { Current = new EspnCoreTeamOddsDetail { PointSpread = new EspnCorePointSpread { American = homeSpread } } },
            AwayTeamOdds = new EspnCoreTeamOdds { Current = new EspnCoreTeamOddsDetail { PointSpread = new EspnCorePointSpread { American = awaySpread } } },
            OverUnder = ou,
            Provider = new EspnCoreOddsProvider { Name = "ESPN BET" },
        };

    [Fact]
    public async Task Execute_WhenNoCurrentSlate_DoesNothing()
    {
        _currentSlateService.GetCurrentSlateAsync().Returns((CfbSlateInfo?)null);

        await BuildJob().Execute(_context);

        await _fetcher.DidNotReceive().FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>());
    }

    // The current slate always comes from the same in-scope rows the repository serves, so its row
    // missing is a real fault: the run fails (and alerts) instead of recording a quiet success.
    [Fact]
    public async Task Execute_WhenTheCurrentSlatesRowIsMissing_ThrowsAndFetchesNothing()
    {
        SetCurrentSlate(BuildSlate());
        _repo.GetSlateByIdAsync(Arg.Any<int>()).Returns((CfbSeasonWeekConfig?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _fetcher.DidNotReceiveWithAnyArgs().FetchForSlateAsync(default!, default);
        await _observer.DidNotReceiveWithAnyArgs().RecordJobSuccessAsync(default!, default!);
    }

    [Fact]
    public async Task Execute_WhenFetcherReturnsNull_ThrowsAndSavesNoSpreads()
    {
        // frizat-4gn: a totally failed ESPN fetch past lock time is a genuine anomaly, not a
        // quiet no-op — this is the exact silent failure that shipped a real week with zero CFB
        // spreads and no alert (the fetcher itself now retries range-then-day-by-day before ever
        // returning null, so reaching this means both mechanisms failed). Throwing lets the
        // existing JobFailureAlertListener/Discord alert pipeline actually fire.
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns((EspnScores?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _repo.DidNotReceive().UpsertAsync(Arg.Any<IEnumerable<CfbSpreads>>());
    }

    // Same as NflSpreadJobTests: when ESPN refused us, the job-failure alert says so.
    [Fact]
    public async Task Execute_WhenESPNRefusesUs_TheFailureSaysSo()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(_ => {
            FourPlayWebApp.Server.Services.EspnDayCache.ReportStatus(System.Net.HttpStatusCode.Forbidden);
            return Task.FromResult<EspnScores?>(null);
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        Assert.Contains("ESPN refused our requests (HTTP 403)", ex.Message);
    }

    [Fact]
    public async Task Execute_FetchesSpreadForScheduledGame_SavesSpread()
    {
        var slate = BuildSlate();
        SetCurrentSlate(slate);
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard());
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        await BuildJob().Execute(_context);

        await _repo.Received(1).UpsertAsync(
            Arg.Is<IEnumerable<CfbSpreads>>(s => s.Count() == 1));
    }

    [Fact]
    public async Task Execute_ParsesSpreadsCorrectly()
    {
        var slate = BuildSlate();
        SetCurrentSlate(slate);
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeAbbr: "ORE", awayAbbr: "OSU"));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds("-7.5", "+7.5", 52.5));

        IEnumerable<CfbSpreads>? saved = null;
        await _repo.UpsertAsync(Arg.Do<IEnumerable<CfbSpreads>>(s => saved = s));

        await BuildJob().Execute(_context);

        var spread = saved!.First();
        Assert.Equal("ORE", spread.HomeTeam);
        Assert.Equal("OSU", spread.AwayTeam);
        Assert.Equal(-7.5,  spread.HomeTeamSpread);
        Assert.Equal(7.5,   spread.AwayTeamSpread);
        Assert.Equal(52.5,  spread.OverUnder);
        Assert.Equal(slate.Id, spread.CfbSlateId);
    }

    [Fact]
    public async Task Execute_WhenOddsUnavailable_SkipsGameAndThrowsSinceNoSpreadsSaved()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard());
        _oddsService.GetCfbEventsWithOddsAsync(Arg.Any<int>(), 100).Returns((EspnCoreOddsItem?)null);
        _oddsService.GetCfbEventsWithOddsAsync(Arg.Any<int>()).Returns((EspnCoreOddsApiResponse?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _repo.DidNotReceive().UpsertAsync(Arg.Any<IEnumerable<CfbSpreads>>());
    }

    [Fact]
    public async Task Execute_SkipsGame_WhenNotScheduled_AndThrowsSinceNoSpreadsSaved()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(status: TypeName.StatusFinal));

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _repo.DidNotReceive().UpsertAsync(Arg.Any<IEnumerable<CfbSpreads>>());
    }

    // ── IsLeagueEligible + CfbRanking persistence (frizat-9m0) ─────────────────

    private static CfbSeasonWeekConfig BuildCfpSlate(int slateId = 2) => new()
    {
        Id = slateId, Season = 2025, IvLeagueWeekNumber = 15, InScopeIvLeague = true,
        WeekLabel = "CFP First Round", WeekStartDate = new DateOnly(2025, 12, 19), WeekEndDate = new DateOnly(2025, 12, 20),
        WeekType = WeekType.Playoff, ScoringFormat = ScoringFormat.Divisional, RequiredPicks = 3,
    };

    [Fact]
    public async Task Execute_RegularSeason_RankedAndNotMidweek_SavesEligibleTrue()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeRank: 5, awayRank: 99)); // Friday
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbSpreads>? saved = null;
        await _repo.UpsertAsync(Arg.Do<IEnumerable<CfbSpreads>>(s => saved = s));

        await BuildJob().Execute(_context);

        Assert.True(saved!.Single().IsLeagueEligible);
    }

    [Fact]
    public async Task Execute_RegularSeason_BothUnranked_SavesEligibleFalse()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeRank: 99, awayRank: 99));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbSpreads>? saved = null;
        await _repo.UpsertAsync(Arg.Do<IEnumerable<CfbSpreads>>(s => saved = s));

        await BuildJob().Execute(_context);

        Assert.False(saved!.Single().IsLeagueEligible);
    }

    [Fact]
    public async Task Execute_RegularSeason_RankedButMidweek_SavesEligibleFalse()
    {
        var tuesdayEt = new DateTimeOffset(2025, 9, 30, 23, 0, 0, TimeSpan.Zero); // Tue 7pm ET
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeRank: 5, awayRank: 99, date: tuesdayEt));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbSpreads>? saved = null;
        await _repo.UpsertAsync(Arg.Do<IEnumerable<CfbSpreads>>(s => saved = s));

        await BuildJob().Execute(_context);

        Assert.False(saved!.Single().IsLeagueEligible);
    }

    [Fact]
    public async Task Execute_CfpSlate_BothUnranked_SavesEligibleTrueRegardless()
    {
        SetCurrentSlate(BuildCfpSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeRank: 99, awayRank: 99));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbSpreads>? saved = null;
        await _repo.UpsertAsync(Arg.Do<IEnumerable<CfbSpreads>>(s => saved = s));

        await BuildJob().Execute(_context);

        Assert.True(saved!.Single().IsLeagueEligible);
    }

    [Fact]
    public async Task Execute_PersistsRankingOnlyForTheRankedCompetitor()
    {
        // "Rankings" now means one row per (season, week, ranked team) — CuratedRank=99 (ESPN's
        // unranked sentinel) is not a rank, so it's never persisted at all, not even as a row.
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeAbbr: "ORE", awayAbbr: "OSU", homeRank: 3, awayRank: 99));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbRanking>? saved = null;
        await _repo.AddRankingsAsync(Arg.Do<IEnumerable<CfbRanking>>(r => saved = r));

        await BuildJob().Execute(_context);

        var rankings = saved!.ToList();
        Assert.Single(rankings);
        Assert.Equal("ORE", rankings[0].TeamAbbreviation);
        Assert.Equal(3, rankings[0].CuratedRank);
    }

    [Fact]
    public async Task Execute_ScheduledUnrankedTeam_ClearsItsEarlierRankForThatWeek()
    {
        // Same rule as CfbRankingCaptureJob (shared CfbRankingExtractor): a team that has dropped
        // out of the poll must not keep the rank an earlier capture stored for this week.
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeAbbr: "ORE", awayAbbr: "OSU", homeRank: 3, awayRank: 99));
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        IEnumerable<CfbUnrankedSighting>? cleared = null;
        await _repo.RemoveRankingsAsync(Arg.Do<IEnumerable<CfbUnrankedSighting>>(u => cleared = u));

        await BuildJob().Execute(_context);

        Assert.Equal("OSU", cleared!.Single().TeamAbbreviation);
    }

    [Fact]
    public async Task Execute_PersistsRanking_EvenWhenOddsUnavailableAndRunThrows()
    {
        // frizat-4gn: rankings are a genuinely separate concern from spreads — a run that ends up
        // with zero spreads (and now throws for that) must still have persisted whatever rankings
        // it DID get, rather than losing that partial success just because the overall run is
        // also flagged as needing attention.
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(homeRank: 3, awayRank: 99));
        _oddsService.GetCfbEventsWithOddsAsync(Arg.Any<int>(), 100).Returns((EspnCoreOddsItem?)null);
        _oddsService.GetCfbEventsWithOddsAsync(Arg.Any<int>()).Returns((EspnCoreOddsApiResponse?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _repo.Received(1).AddRankingsAsync(Arg.Is<IEnumerable<CfbRanking>>(r => r.Count() == 1));
    }

    // -----------------------------------------------------------------------
    // Lock-time write guard (frizat-pxy follow-on): no automated or manual write
    // before the current slate's SpreadLockDatetime, unless explicitly forced via JobDataMap.
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Execute_LockTimeInFuture_NoForce_SkipsWithoutFetching()
    {
        SetCurrentSlate(BuildSlate(), FutureLockTime);

        await BuildJob().Execute(_context);

        await _fetcher.DidNotReceive().FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>());
        await _repo.DidNotReceive().UpsertAsync(Arg.Any<IEnumerable<CfbSpreads>>());
    }

    [Fact]
    public async Task Execute_WhenSlateHasNoMatchingConfig_PropagatesException()
    {
        // CfbCurrentSlateService now throws if a slate has no matching CfbSeasonWeekConfig row —
        // SpreadLockDatetime is a required column, so "missing config" is a data-integrity bug,
        // not an expected "not configured yet" state to silently skip.
        _currentSlateService.GetCurrentSlateAsync()
            .Returns(Task.FromException<CfbSlateInfo?>(new InvalidOperationException("no matching config")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));
    }

    [Fact]
    public async Task Execute_LockTimeInFuture_Forced_WritesAnyway()
    {
        SetCurrentSlate(BuildSlate(), FutureLockTime);
        var forceMap = new JobDataMap();
        forceMap.Put("force", true);
        _context.MergedJobDataMap.Returns(forceMap);
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard());
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        await BuildJob().Execute(_context);

        await _repo.Received(1).UpsertAsync(Arg.Is<IEnumerable<CfbSpreads>>(s => s.Count() == 1));
    }

    [Fact]
    public async Task Execute_LockTimeInPast_NoForce_WritesNormally()
    {
        var slate = BuildSlate();
        SetCurrentSlate(slate); // defaults to PastLockTime
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard());
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        await BuildJob().Execute(_context);

        await _repo.Received(1).UpsertAsync(Arg.Is<IEnumerable<CfbSpreads>>(s => s.Count() == 1));
    }

    // -----------------------------------------------------------------------
    // "Spreads are up" push
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Execute_WhenSpreadsSaved_NotifiesThatTheSlatesSpreadsAreUp()
    {
        var slate = BuildSlate();
        SetCurrentSlate(slate);
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard());
        _oddsService.GetCfbEventsWithOddsAsync(401677183, 100).Returns(BuildOdds());

        await BuildJob().Execute(_context);

        await _spreadsPosted.Received(1).NotifyAsync(LeagueType.Cfb, 2025, slate.SlateNumber, "Week 1", PastLockTime);
    }

    [Fact]
    public async Task Execute_WhenNoSpreadsSaved_DoesNotNotify()
    {
        SetCurrentSlate(BuildSlate());
        _fetcher.FetchForSlateAsync(Arg.Any<CfbSeasonWeekConfig>(), Arg.Any<bool>()).Returns(BuildScoreboard(status: TypeName.StatusFinal));

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildJob().Execute(_context));

        await _spreadsPosted.DidNotReceiveWithAnyArgs().NotifyAsync(default, default, default, default!, default);
    }
}
