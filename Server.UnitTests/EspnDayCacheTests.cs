using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Shared.Models;
using Microsoft.Extensions.Caching.Memory;

namespace FourPlayWebApp.Server.UnitTests;

// ESPN only answers single-day scoreboard queries now, so a week/slate window is one request per
// day — and the pollers re-fetch the window every 15s during games. A
// day only changes while it has games still to finish, so each day's response is cached for as
// long as it can't change. NFL and CFB share this cache; the ESPN-reading jobs bypass it.
public class EspnDayCacheTests {
    private static readonly DateTimeOffset Now = new(2026, 9, 27, 18, 0, 0, TimeSpan.Zero);

    internal static Event Game(DateTimeOffset kickoff, TypeName status) => new() {
        Id = kickoff.Ticks.ToString() + status,
        Date = kickoff,
        Competitions = [new Competition {
            Date = kickoff,
            Competitors = [],
            Status = new EspnStatus { Type = new StatusType {
                Name = status,
                Completed = status == TypeName.StatusFinal,
                Description = status switch {
                    TypeName.StatusFinal => Description.Final,
                    TypeName.StatusScheduled => Description.Scheduled,
                    _ => Description.InProgress,
                },
            } },
        }],
    };

    internal static EspnScores Day(params Event[] games) => new() { Events = games };

    [Fact]
    public void ADayThatFinishedLongAgo_IsCachedForHours() =>
        Assert.Equal(EspnDayCache.SettledTtl, EspnDayCache.TtlFor(Day(Game(Now.AddHours(-20), TypeName.StatusFinal)), Now));

    // Final is final: no re-checks for post-final corrections (the scores job reads ESPN fresh anyway).
    [Fact]
    public void ADayThatJustFinished_IsSettled() =>
        Assert.Equal(EspnDayCache.SettledTtl,
            EspnDayCache.TtlFor(Day(Game(Now.AddHours(-8), TypeName.StatusFinal), Game(Now.AddHours(-4), TypeName.StatusFinal)), Now));

    // A game in progress past the usual window (delay, OT) keeps its day live until it goes final.
    [Fact]
    public void ADayWithAnOverlongGame_StaysLive() =>
        Assert.Equal(EspnDayCache.LiveTtl, EspnDayCache.TtlFor(Day(Game(Now.AddHours(-5), TypeName.StatusInProgress)), Now));

    [Fact]
    public void ADayWithAGameOn_IsCachedForLessThanOneFastPoll() {
        var day = Day(Game(Now.AddHours(-5), TypeName.StatusFinal), Game(Now.AddHours(-1), TypeName.StatusInProgress));
        Assert.Equal(EspnDayCache.LiveTtl, EspnDayCache.TtlFor(day, Now));
        Assert.True(EspnDayCache.LiveTtl < EspnPollCadence.FastPollInterval);
    }

    [Fact]
    public void ADayOfUpcomingGames_IsCachedUntilItsFirstKickoff_Capped() {
        Assert.Equal(TimeSpan.FromHours(2),
            EspnDayCache.TtlFor(Day(Game(Now.AddHours(2), TypeName.StatusScheduled), Game(Now.AddHours(5), TypeName.StatusScheduled)), Now));
        Assert.Equal(EspnDayCache.SettledTtl, EspnDayCache.TtlFor(Day(Game(Now.AddDays(3), TypeName.StatusScheduled)), Now));
    }

    // Kickoff time has passed but ESPN still says scheduled: a delayed start is live...
    [Fact]
    public void AScheduledGameJustPastItsKickoff_CountsAsLive() =>
        Assert.Equal(EspnDayCache.LiveTtl, EspnDayCache.TtlFor(Day(Game(Now.AddMinutes(-5), TypeName.StatusScheduled)), Now));

    // ...but a postponed/canceled game (ESPN keeps those "scheduled") hours past kickoff isn't —
    // otherwise its whole day would be refetched every poll for the rest of the season.
    [Fact]
    public void AGameStillScheduledLongAfterKickoff_DoesNotKeepItsDayLive() =>
        Assert.Equal(EspnDayCache.SettledTtl,
            EspnDayCache.TtlFor(Day(Game(Now.AddHours(-20), TypeName.StatusFinal), Game(Now.AddHours(-20), TypeName.StatusScheduled)), Now));

    [Fact]
    public void ADayWithNoGames_IsRecheckedEveryFewPolls() =>
        Assert.Equal(EspnDayCache.EmptyTtl, EspnDayCache.TtlFor(Day(), Now));

    [Fact]
    public async Task GetOrFetchAsync_ServesACachedDay_AndNeverCachesAFailedOrMalformedFetch() {
        var cache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), new FakeTimeProvider(Now));
        var calls = 0;
        Task<EspnScores?> Fetch() { calls++; return Task.FromResult<EspnScores?>(Day(Game(Now.AddHours(-20), TypeName.StatusFinal))); }
        Task<EspnScores?> Fail() { calls++; return Task.FromResult<EspnScores?>(null); }
        Task<EspnScores?> Malformed() { calls++; return Task.FromResult<EspnScores?>(new EspnScores()); } // a {} body: Events null

        await cache.GetOrFetchAsync("nfl/20260927", Fetch);
        await cache.GetOrFetchAsync("nfl/20260927", Fetch);
        Assert.Equal(1, calls);

        await cache.GetOrFetchAsync("nfl/20260928", Fail);
        await cache.GetOrFetchAsync("nfl/20260928", Fail);
        await cache.GetOrFetchAsync("nfl/20260929", Malformed);
        await cache.GetOrFetchAsync("nfl/20260929", Malformed);
        Assert.Equal(5, calls);
    }

    // The ESPN-reading jobs (scores, spreads, rankings) run a few times a week and persist what they
    // read, so they always fetch fresh — and refresh the cache for the pollers while they're at it.
    [Fact]
    public async Task InsideAFreshScope_AlwaysFetches_AndRefreshesTheCache() {
        var cache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), new FakeTimeProvider(Now));
        var version = 0;
        Task<EspnScores?> Fetch() { version++; return Task.FromResult<EspnScores?>(Day(Game(Now.AddHours(-20 - version), TypeName.StatusFinal))); }

        var first = await cache.GetOrFetchAsync("cfb/20260926", Fetch);
        EspnScores? fresh;
        using (EspnDayCache.Fresh()) fresh = await cache.GetOrFetchAsync("cfb/20260926", Fetch);
        var afterwards = await cache.GetOrFetchAsync("cfb/20260926", Fetch);

        Assert.Equal(2, version);
        Assert.NotSame(first, fresh);
        Assert.Same(fresh, afterwards);
    }

    // ESPN blocking us (403/429) or timing out mid-game must not make the live day vanish from the
    // scoreboard: a failed refetch serves the last good copy — and reports the failure, so the
    // poller backs off instead of hammering ESPN every 15s.
    [Fact]
    public async Task AFailedRefetch_ServesTheLastGoodCopy_AndReportsTheFailure() {
        var time = new FakeTimeProvider(Now);
        var cache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), time);
        var live = Day(Game(Now.AddHours(-1), TypeName.StatusInProgress));
        await cache.GetOrFetchAsync("cfb/20260927", () => Task.FromResult<EspnScores?>(live));
        time.Advance(EspnDayCache.LiveTtl + TimeSpan.FromSeconds(1));

        using var failures = EspnDayCache.TrackFailures();
        Assert.Same(live, await cache.GetOrFetchAsync("cfb/20260927", () => Task.FromResult<EspnScores?>(null)));
        Assert.Same(live, await cache.GetOrFetchAsync("cfb/20260927", () => throw new HttpRequestException("403 Forbidden")));
        Assert.True(failures.AnyFailed);
    }

    // ESPN refusing us (HTTP 403 — a block, not an outage) is named in the alerts, so whoever reads
    // them knows the fix is on our side of the wire, not "wait for ESPN to come back".
    [Fact]
    public void AnHttp403_IsReportedAsARefusal_OtherErrorsAreNot() {
        using (var refused = EspnDayCache.TrackFailures()) {
            EspnDayCache.ReportStatus(System.Net.HttpStatusCode.Forbidden);
            Assert.True(refused.AnyFailed);
            Assert.True(refused.Refused);
            Assert.Equal("ESPN refused our requests (HTTP 403)", EspnDayCache.RefusedMessage);
        }
        using (var down = EspnDayCache.TrackFailures()) {
            EspnDayCache.ReportStatus(System.Net.HttpStatusCode.ServiceUnavailable);
            Assert.True(down.AnyFailed);
            Assert.False(down.Refused);
        }
    }

    [Fact]
    public async Task ASuccessfulFetch_IsNotReportedAsAFailure() {
        var cache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), new FakeTimeProvider(Now));
        using var failures = EspnDayCache.TrackFailures();
        await cache.GetOrFetchAsync("nfl/20260927", () => Task.FromResult<EspnScores?>(Day()));
        Assert.False(failures.AnyFailed);
    }

    // The jobs persist what they read, so they never act on a stale copy: a failed fetch stays a failure.
    [Fact]
    public async Task InsideAFreshScope_AFailedFetchIsNotPaperedOver() {
        var cache = new EspnDayCache(new MemoryCache(new MemoryCacheOptions()), new FakeTimeProvider(Now));
        await cache.GetOrFetchAsync("nfl/20260927", () => Task.FromResult<EspnScores?>(Day(Game(Now.AddHours(-1), TypeName.StatusInProgress))));
        using (EspnDayCache.Fresh())
            Assert.Null(await cache.GetOrFetchAsync("nfl/20260927", () => Task.FromResult<EspnScores?>(null)));
    }
}
