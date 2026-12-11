using FourPlayWebApp.Server.Services;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// SeasonWindowResolver is the shared, pure NFL/CFB season-resolution logic (frizat plan:
// wobbly-chasing-lynx) — replaces two independent hand-rolled implementations
// (NflCurrentWeekService's ??= fallback chain, CfbCurrentSlateService's hardcoded
// ConfiguredSeason hack) with one algorithm both sports call.
public class SeasonWindowResolverTests
{
    private static SeasonWindowResolver.Window Window(int season, DateTime start, DateTime end) =>
        new(season, start, end);

    private static SeasonWindowResolver.WeekWindow WeekWindow(int season, DateTime start, DateTime end, DateTime spreadLock) =>
        new(season, start, end, spreadLock);

    // -----------------------------------------------------------------------
    // ResolveCurrentWeek — week-level (frizat-9xg): "current" is the most recent window
    // whose own SpreadLockDatetime has passed (real odds/results exist), UNLESS we're
    // within 1 day of the NEXT window's own SpreadLockDatetime, in which case that next
    // window becomes current early — even before its own calendar Start, and even before
    // it has any odds posted yet (the frontend's SpreadRelease/selector fix handles that
    // display state). Applies identically whether "next" is a later week in the same
    // season or week 1 of a new season — no season-boundary special case.
    // -----------------------------------------------------------------------

    [Fact]
    public void ResolveCurrentWeek_ReturnsLastStartedWindow_WhenMoreThanOneDayBeforeNextSpreadLock()
    {
        var now = new DateTime(2026, 9, 12, 12, 0, 0, DateTimeKind.Utc); // 5 days before week 2's spread lock
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)), // started
            WeekWindow(2026, new DateTime(2026, 9, 15), new DateTime(2026, 9, 22), new DateTime(2026, 9, 17)), // not yet
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[0], result);
    }

    [Fact]
    public void ResolveCurrentWeek_ReturnsNextWindow_WhenWithinOneDayOfItsSpreadLock()
    {
        var now = new DateTime(2026, 9, 16, 12, 0, 0, DateTimeKind.Utc); // 12h before week 2's spread lock
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)),
            WeekWindow(2026, new DateTime(2026, 9, 15), new DateTime(2026, 9, 22), new DateTime(2026, 9, 17)), // early-activates
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[1], result);
    }

    [Fact]
    public void ResolveCurrentWeek_ReturnsNextWindow_ExactlyAtOneDayBoundary()
    {
        var nextSpreadLock = new DateTime(2026, 9, 17, 0, 0, 0, DateTimeKind.Utc);
        var now = nextSpreadLock.AddDays(-1); // exactly at the boundary — inclusive
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)),
            WeekWindow(2026, new DateTime(2026, 9, 15), new DateTime(2026, 9, 22), nextSpreadLock),
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[1], result);
    }

    [Fact]
    public void ResolveCurrentWeek_ReturnsLastStartedWindow_OneTickBeforeOneDayBoundary()
    {
        var nextSpreadLock = new DateTime(2026, 9, 17, 0, 0, 0, DateTimeKind.Utc);
        var now = nextSpreadLock.AddDays(-1).AddTicks(-1); // one tick short of the boundary
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)),
            WeekWindow(2026, new DateTime(2026, 9, 15), new DateTime(2026, 9, 22), nextSpreadLock),
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[0], result);
    }

    // 1.5 days before the next lock is no longer "early" — it was under the old 2-day rule.
    [Fact]
    public void ResolveCurrentWeek_StaysOnLastStartedWindow_OneAndAHalfDaysBeforeNextSpreadLock()
    {
        var now = new DateTime(2026, 9, 15, 12, 0, 0, DateTimeKind.Utc);
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)),
            WeekWindow(2026, new DateTime(2026, 9, 15), new DateTime(2026, 9, 22), new DateTime(2026, 9, 17)),
        };

        Assert.Equal(windows[0], SeasonWindowResolver.ResolveCurrentWeek(windows, now));
    }

    // Thanksgiving: NFL week 12 locks Wednesday (real 2026 prod rows), a day earlier than usual.
    // Under a 2-day lead the app moved to week 12 Monday morning, before week 11's Monday-night
    // game — so the live scoreboard stopped watching it and its final waited for the 1am backstop.
    // A week must stay current until its last game (Monday night) is over.
    [Fact]
    public void ResolveCurrentWeek_ThanksgivingWeek_StaysOnWeek11ThroughMondayNight()
    {
        var week11 = WeekWindow(2026, new DateTime(2026, 11, 17, 5, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 24, 4, 59, 59, DateTimeKind.Utc), new DateTime(2026, 11, 19, 15, 14, 59, DateTimeKind.Utc));
        var week12 = WeekWindow(2026, new DateTime(2026, 11, 24, 5, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 4, 59, 59, DateTimeKind.Utc), new DateTime(2026, 11, 25, 15, 0, 0, DateTimeKind.Utc));
        var windows = new[] { week11, week12 };

        var mondayNightKickoff = new DateTime(2026, 11, 24, 1, 15, 0, DateTimeKind.Utc); // Mon 8:15pm ET
        var mondayNightFinal = new DateTime(2026, 11, 24, 4, 30, 0, DateTimeKind.Utc);
        Assert.Equal(week11, SeasonWindowResolver.ResolveCurrentWeek(windows, mondayNightKickoff));
        Assert.Equal(week11, SeasonWindowResolver.ResolveCurrentWeek(windows, mondayNightFinal));
        // ...then week 12 the day before its own lock, Tuesday morning.
        Assert.Equal(week12, SeasonWindowResolver.ResolveCurrentWeek(windows, new DateTime(2026, 11, 24, 15, 0, 0, DateTimeKind.Utc)));
    }

    // FirstUnfinishedWeek: the week a league started now should begin with — the week still being
    // played, or the next one once it's over. A week lasts until its own End (Monday night), with
    // no early-activation lead: on the Tuesday after Monday night, "current" can still be the old
    // week (its next lock is days out), but the old week has nothing left to pick.
    [Fact]
    public void FirstUnfinishedWeek_IsTheWeekBeingPlayed_UntilItsEnd_ThenTheNextOne()
    {
        var week2 = WeekWindow(2026, new DateTime(2026, 9, 15, 5, 0, 0, DateTimeKind.Utc), new DateTime(2026, 9, 22, 4, 59, 59, DateTimeKind.Utc), new DateTime(2026, 9, 17, 14, 15, 0, DateTimeKind.Utc));
        var week3 = WeekWindow(2026, new DateTime(2026, 9, 22, 5, 0, 0, DateTimeKind.Utc), new DateTime(2026, 9, 29, 4, 59, 59, DateTimeKind.Utc), new DateTime(2026, 9, 24, 14, 15, 0, DateTimeKind.Utc));
        var windows = new[] { week3, week2 }; // order doesn't matter

        Assert.Equal(week2, SeasonWindowResolver.FirstUnfinishedWeek(windows, 2026, new DateTime(2026, 9, 21, 2, 0, 0, DateTimeKind.Utc))); // Monday night
        var tuesday = new DateTime(2026, 9, 22, 14, 0, 0, DateTimeKind.Utc);
        Assert.Equal(week2, SeasonWindowResolver.ResolveCurrentWeek(windows, tuesday)); // still "current"...
        Assert.Equal(week3, SeasonWindowResolver.FirstUnfinishedWeek(windows, 2026, tuesday)); // ...but over
    }

    [Fact]
    public void FirstUnfinishedWeek_OnlyLooksAtTheRequestedSeason_AndIsNullOnceItsOver()
    {
        var last2025 = WeekWindow(2025, new DateTime(2026, 2, 3), new DateTime(2026, 2, 10), new DateTime(2026, 2, 5));
        var first2026 = WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 10));
        var now = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Null(SeasonWindowResolver.FirstUnfinishedWeek([last2025, first2026], 2025, now));
        Assert.Equal(first2026, SeasonWindowResolver.FirstUnfinishedWeek([last2025, first2026], 2026, now));
    }

    [Fact]
    public void ResolveCurrentWeek_SeasonBoundaryTransition_BehavesIdenticallyToInSeasonTransition()
    {
        // Real prod shape: 2025 season's last window (Super Bowl) ended months ago; 2026
        // week 1's spread lock is still >1 day out — must show 2025's last window, exactly
        // like an ordinary in-season week-to-week gap. No season-aware branching.
        var now = new DateTime(2026, 8, 27, 12, 0, 0, DateTimeKind.Utc);
        var windows = new[]
        {
            WeekWindow(2025, new DateTime(2026, 2, 3), new DateTime(2026, 2, 10), new DateTime(2026, 2, 5)), // last started
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9)), // 13 days out
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[0], result);

        // Now within 1 day of the new season's week 1 spread lock — same rule flips it over.
        var closeNow = new DateTime(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(windows[1], SeasonWindowResolver.ResolveCurrentWeek(windows, closeNow));
    }

    // frizat-tf2: DemoDataSeeder.DemoFrozenNow must resolve against the real, migration-seeded
    // NflSeasonWeekConfigs/CfbSeasonWeekConfigs calendars the same way it would for a real user
    // checking in right after the seeded Super Bowl/Championship — never rolling over into the
    // real next season the demo seeder never populates, no matter how far past that season's
    // real spread-lock date the actual wall clock has moved. Checked against both sports' real
    // migration-seeded values (20260727164222_AddNflSeasonWeekConfig.cs and its CFB equivalent)
    // since each sport's own real calendar could independently break this invariant.
    [Fact]
    public void ResolveCurrentWeek_DemoFrozenNow_StaysOnSeededWeek_NotRealSeasonRollover()
    {
        var nflWindows = new[]
        {
            WeekWindow(2025, new DateTime(2026, 2, 3), new DateTime(2026, 2, 10), new DateTime(2026, 2, 8, 13, 30, 0, DateTimeKind.Utc)), // seeded Super Bowl
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9, 14, 20, 0, DateTimeKind.Utc)), // real 2026 Week 1 — unseeded in demo
        };
        Assert.Equal(2025, SeasonWindowResolver.ResolveCurrentWeek(nflWindows, DemoDataSeeder.DemoFrozenNow.UtcDateTime)!.Value.Season);

        var cfbWindows = new[]
        {
            WeekWindow(2025, new DateTime(2026, 1, 13), new DateTime(2026, 1, 20), new DateTime(2026, 1, 19, 14, 30, 0, DateTimeKind.Utc)), // seeded CFP Championship
            WeekWindow(2026, new DateTime(2026, 8, 27), new DateTime(2026, 9, 3), new DateTime(2026, 9, 3, 12, 0, 0, DateTimeKind.Utc)), // real 2026 Week 1 — unseeded in demo
        };
        Assert.Equal(2025, SeasonWindowResolver.ResolveCurrentWeek(cfbWindows, DemoDataSeeder.DemoFrozenNow.UtcDateTime)!.Value.Season);
    }

    // frizat-tf2: the replay row's window fields (DemoDataSeeder.SeedReplayGameSpreadAsync) are
    // anchored to DemoFrozenNow, not real time — this proves that anchoring actually makes the
    // replay window win over BOTH the regular demo Super Bowl window and the real, unseeded 2026
    // season window, the same way it must for the plain demo-mode case.
    [Fact]
    public void ResolveCurrentWeek_NflDemoFrozenNow_PrefersReplayWindow_OverBothDemoSuperBowlAndRealNextSeason()
    {
        var windows = new[]
        {
            WeekWindow(2025, new DateTime(2026, 2, 3), new DateTime(2026, 2, 10), new DateTime(2026, 2, 8, 13, 30, 0, DateTimeKind.Utc)), // seeded Super Bowl
            WeekWindow(2026, DemoDataSeeder.DemoFrozenNow.AddHours(-2).UtcDateTime, DemoDataSeeder.DemoFrozenNow.AddDays(1).UtcDateTime, DemoDataSeeder.DemoFrozenNow.AddHours(-1).UtcDateTime), // replay row
            WeekWindow(2026, new DateTime(2026, 9, 8), new DateTime(2026, 9, 15), new DateTime(2026, 9, 9, 14, 20, 0, DateTimeKind.Utc)), // real 2026 Week 1 — unseeded in demo/replay
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, DemoDataSeeder.DemoFrozenNow.UtcDateTime);

        Assert.Equal(windows[1], result);
    }

    // frizat-g0s: rounds with no spare day between them (the NCAA Tournament: Round of 64 Thu-Fri,
    // Round of 32 locking Saturday morning). The 1-day head start alone would move "current" to the
    // Round of 32 on Friday morning, while Friday's 16 Round of 64 games were still to be played.
    // The head start must wait for the previous round to end.
    [Fact]
    public void ResolveCurrentWeek_BackToBackRounds_StaysOnTheRoundBeingPlayed_UntilItEnds()
    {
        var roundOf64 = WeekWindow(2026,
            new DateTime(2027, 3, 18, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 3, 20, 10, 0, 0, DateTimeKind.Utc).AddTicks(-1),
            new DateTime(2027, 3, 18, 10, 0, 0, DateTimeKind.Utc));
        var roundOf32 = WeekWindow(2026,
            new DateTime(2027, 3, 20, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 3, 22, 10, 0, 0, DateTimeKind.Utc).AddTicks(-1),
            new DateTime(2027, 3, 20, 10, 0, 0, DateTimeKind.Utc));
        var windows = new[] { roundOf64, roundOf32 };

        // Fri 3/19, 10 PM ET: a Round of 64 game tipping now, within a day of the Round of 32 lock.
        Assert.Equal(roundOf64, SeasonWindowResolver.ResolveCurrentWeek(windows, new DateTime(2027, 3, 20, 2, 0, 0, DateTimeKind.Utc)));
        // Sat 3/20, just before 6 AM ET: the last Round of 64 game long over, but the round hasn't ended yet.
        Assert.Equal(roundOf64, SeasonWindowResolver.ResolveCurrentWeek(windows, roundOf64.End.AddTicks(-1)));
        // At the Round of 64's End (a poller wake point, SeasonWindowResolver.ChangePoints), the Round of 32 takes over.
        Assert.Equal(roundOf32, SeasonWindowResolver.ResolveCurrentWeek(windows, roundOf64.End));
    }

    [Fact]
    public void ResolveCurrentWeek_ReturnsSoonestUpcoming_WhenNothingHasEverStarted()
    {
        // Bootstrap case (app's very first-ever season, before any spread has ever been
        // grabbed) — preserves the original "soonest upcoming" fallback regardless of the
        // 1-day proximity rule, since there is no "last started" window to prefer instead.
        var now = new DateTime(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc);
        var windows = new[]
        {
            WeekWindow(2026, new DateTime(2026, 9, 10), new DateTime(2026, 9, 17), new DateTime(2026, 9, 11)), // soonest upcoming
            WeekWindow(2026, new DateTime(2026, 9, 17), new DateTime(2026, 9, 24), new DateTime(2026, 9, 18)),
        };

        var result = SeasonWindowResolver.ResolveCurrentWeek(windows, now);

        Assert.Equal(windows[0], result);
    }

    [Fact]
    public void ResolveCurrentWeek_ReturnsNull_WhenNoWindowsConfigured()
    {
        var result = SeasonWindowResolver.ResolveCurrentWeek([], DateTime.UtcNow);

        Assert.Null(result);
    }

    // -----------------------------------------------------------------------
    // IsSeasonActive — season-level: true within a season's overall span (earliest
    // window Start to latest window End, for that season), regardless of whether any
    // single week window is active at this exact instant.
    // -----------------------------------------------------------------------

    [Fact]
    public void IsSeasonActive_True_DuringAnInSeasonGapBetweenWeeks()
    {
        // The Tuesday between last Monday's game (window 1 already ended) and next
        // Thursday's kickoff (window 2 hasn't started) — no single Window is active, but
        // we are unambiguously still "in season."
        var now = new DateTime(2026, 9, 16, 12, 0, 0, DateTimeKind.Utc); // Wednesday
        var windows = new[]
        {
            Window(2026, new DateTime(2026, 9, 10), new DateTime(2026, 9, 15)), // ended Tue
            Window(2026, new DateTime(2026, 9, 17), new DateTime(2026, 9, 22)), // starts Thu
        };

        Assert.True(SeasonWindowResolver.IsSeasonActive(windows, now));
    }

    [Fact]
    public void IsSeasonActive_True_ExactlyAtSeasonSpanStart()
    {
        var start = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc);
        var windows = new[] { Window(2026, start, new DateTime(2026, 9, 20)) };

        Assert.True(SeasonWindowResolver.IsSeasonActive(windows, start));
    }

    [Fact]
    public void IsSeasonActive_True_ExactlyAtSeasonSpanEnd()
    {
        var end = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc);
        var windows = new[] { Window(2026, new DateTime(2026, 9, 10), end) };

        Assert.True(SeasonWindowResolver.IsSeasonActive(windows, end));
    }

    [Fact]
    public void IsSeasonActive_False_OneTickBeforeSeasonSpanStart()
    {
        var start = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc);
        var windows = new[] { Window(2026, start, new DateTime(2026, 9, 20)) };

        Assert.False(SeasonWindowResolver.IsSeasonActive(windows, start.AddTicks(-1)));
    }

    [Fact]
    public void IsSeasonActive_False_OneTickAfterSeasonSpanEnd()
    {
        var end = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc);
        var windows = new[] { Window(2026, new DateTime(2026, 9, 10), end) };

        Assert.False(SeasonWindowResolver.IsSeasonActive(windows, end.AddTicks(1)));
    }

    [Fact]
    public void IsSeasonActive_False_WellIntoTheOffSeason()
    {
        // This is the exact real bug: today (2026-08-24) is between the 2025 season's end
        // (its Super Bowl / championship, ~Feb 2026) and the 2026 season's start (~Sept
        // 2026) — the poller must not treat this as "in season."
        var now = new DateTime(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);
        var windows = new[]
        {
            Window(2025, new DateTime(2025, 9, 1), new DateTime(2026, 2, 8)),   // 2025 season, ended Feb 2026
            Window(2026, new DateTime(2026, 9, 10), new DateTime(2027, 2, 7)),  // 2026 season, not started
        };

        Assert.False(SeasonWindowResolver.IsSeasonActive(windows, now));
    }

    [Fact]
    public void IsSeasonActive_False_WhenNoWindowsConfigured()
    {
        Assert.False(SeasonWindowResolver.IsSeasonActive([], DateTime.UtcNow));
    }

    [Fact]
    public void IsSeasonActive_UsesPerSeasonSpan_NotGlobalSpanAcrossAllSeasons()
    {
        // A gap between two DIFFERENT seasons (the actual off-season) must read as
        // inactive even though it falls "between" the earliest and latest window overall
        // — the span must be computed per-season, not across the whole windows list.
        var now = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc); // deep off-season
        var windows = new[]
        {
            Window(2025, new DateTime(2025, 9, 1), new DateTime(2026, 2, 8)),
            Window(2026, new DateTime(2026, 9, 10), new DateTime(2027, 2, 7)),
        };

        Assert.False(SeasonWindowResolver.IsSeasonActive(windows, now));
    }

    // The pollers sleep between games, so they need to know every instant "current week" can flip:
    // each window's own start/end, its spread lock, and the early-activation point before it.
    [Fact]
    public void ChangePoints_AreEveryInstantTheCurrentWeekOrSeasonCanFlip() {
        var start = new DateTime(2026, 9, 22, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(7);
        var spreadLock = start.AddDays(1);
        Assert.Equal([spreadLock.AddDays(-1), start, spreadLock, end],
            SeasonWindowResolver.ChangePoints([WeekWindow(2026, start, end, spreadLock)]).Order());
    }

    // ...and between two consecutive change points, the resolved current week never changes.
    [Fact]
    public void ResolveCurrentWeek_OnlyChangesAtAChangePoint() {
        var windows = Enumerable.Range(0, 4).Select(i => {
            var start = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(7 * i);
            return WeekWindow(2026, start, start.AddDays(7), start.AddDays(2).AddHours(10));
        }).ToList();
        var points = SeasonWindowResolver.ChangePoints(windows).Order().ToList();

        for (var t = windows[0].Start.AddDays(-5); t < windows[^1].End.AddDays(5); t = t.AddHours(1)) {
            var before = SeasonWindowResolver.ResolveCurrentWeek(windows, t);
            var after = SeasonWindowResolver.ResolveCurrentWeek(windows, t.AddHours(1));
            if (before != after) Assert.Contains(points, p => p > t && p <= t.AddHours(1));
        }
    }
}
