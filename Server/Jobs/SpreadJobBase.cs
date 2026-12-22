using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using Quartz;
using Serilog;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>A spread job that can also go back for the games ESPN had no odds for (MissingOddsJob).</summary>
public interface IFillsMissingOdds {
    Task FillMissingOddsAsync(IJobExecutionContext context);
}

/// <summary>
/// Posting a week's spreads — one implementation for both sports. NflSpreadJob/CfbSpreadJob only
/// say which week is current, which ESPN endpoint has it, and how a game becomes their row.
/// </summary>
/// <typeparam name="TWeek">The sport's control-table row.</typeparam>
public abstract class SpreadJobBase<TWeek, TSpread>(
    TimeProvider timeProvider,
    IJobObserverService observer,
    ISpreadsPostedNotificationService spreadsPosted) : IJob, IFillsMissingOdds
    where TSpread : class, IOddsRow {

    /// <param name="Id">What the sport's repository looks its week up by.</param>
    /// <param name="Week">The week number people see.</param>
    protected sealed record Period(int Season, int Id, int Week, string Label, DateTime LockUtc);

    /// <param name="Row">The game's row, its odds not filled in yet.</param>
    /// <param name="Offered">Whether leagues can pick it (CFB keeps every game but offers some).</param>
    protected sealed record Game(int EventId, TSpread Row, bool Offered = true);

    private string Name => GetType().Name;

    // One run at a time per sport (a generic's statics are per type): the week's own run and a
    // missing-odds look are different Quartz jobs, and would insert the same new games.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    protected abstract LeagueType Sport { get; }

    /// <summary>The current week, or null when the season has none.</summary>
    protected abstract Task<Period?> ResolvePeriodAsync();
    /// <summary>The period's control-table row; throws if it's missing (a real fault: fail the run).</summary>
    protected abstract Task<TWeek> LoadWeekAsync(Period period);
    protected abstract DateTime EndUtc(TWeek week);
    protected abstract Task<EspnScores?> FetchScoreboardAsync(TWeek week);
    /// <summary>The games that haven't started, in the sport's own rows.</summary>
    protected abstract List<Game> ScheduledGames(IReadOnlyCollection<Event> events, TWeek week);
    protected abstract Task<SpreadOddsFetcher.ParsedSpread?> FetchOddsAsync(int eventId, string gameLabel);
    protected abstract Task<IEnumerable<TSpread>> GetPostedAsync(Period period);
    protected abstract Task SaveAsync(List<TSpread> spreads);
    /// <summary>Anything else to keep from the same scoreboard. Runs even when no odds were posted.</summary>
    /// <returns>What was saved, for the job's message (", 12 rankings"), or "".</returns>
    protected virtual Task<string> SaveExtrasAsync(IReadOnlyCollection<Event> events, TWeek week) => Task.FromResult("");

    public Task Execute(IJobExecutionContext context) => RunAsync(context, async espnRequests => {
        var period = await ResolvePeriodAsync();
        if (period is null) return new(NoPeriod());
        if (SpreadLockGuard.ShouldSkip(period.LockUtc, Now.UtcDateTime, context)) return new(NotLockedYet(period));

        return await PostWeekAsync(period, await LoadWeekAsync(period), espnRequests);
    });

    private async Task<Outcome> PostWeekAsync(Period period, TWeek week, EspnDayCache.FailureTracker espnRequests) {
        var scoreboard = await FetchScoreboardAsync(week)
            ?? throw new InvalidOperationException(
                $"{Name}: {EspnDayCache.Describe(espnRequests, "ESPN fetch failed entirely")} for {period.Label} (past lock time {period.LockUtc}) — no scoreboard data retrieved");
        var events = scoreboard.Events ?? [];
        var games = ScheduledGames(events, week);

        // Keep whatever we got before deciding below whether the run failed.
        var spreads = await PostOddsAsync(games);
        var extras = await SaveExtrasAsync(events, week);

        // frizat-4gn: this only runs once the week's odds should be up, and no in-scope week has
        // zero games — so no spreads at all is never normal, whether ESPN listed no games or
        // every odds fetch failed. Throwing is what fires the job-failure alert.
        if (spreads.Count == 0) {
            throw new InvalidOperationException(
                $"{Name}: {period.Label} has {games.Count} scheduled game(s) past lock time {period.LockUtc}, but zero spreads were saved");
        }

        await NotifyAsync(period);
        var missing = await WithoutSpreadAsync(period, games);
        return new($"Saved {spreads.Count} spreads{extras} for {period.Label}{StillMissing(missing)}", missing.Count > 0);
    }

    /// <summary>
    /// Fetches odds for only the games that still have no spread, and leaves every posted line
    /// alone — ESPN often has a few games' odds up later than the rest, and those couldn't be picked
    /// all week. ESPN being down or still having no odds isn't a failure: failing would send an
    /// alert every hour.
    /// </summary>
    public Task FillMissingOddsAsync(IJobExecutionContext context) => RunAsync(context, async _ => {
        var period = await ResolvePeriodAsync();
        if (period is null) return new(NoPeriod());
        if (Now < period.LockUtc) return new(NotLockedYet(period));

        var week = await LoadWeekAsync(period);
        if (Now > EndUtc(week)) return new($"{period.Label} is over");

        EspnScores? scoreboard = null;
        try {
            scoreboard = await FetchScoreboardAsync(week);
        } catch (Exception ex) {
            Log.Warning(ex, "{Job}: ESPN fetch failed while looking for missing odds", Name);
        }
        if (scoreboard?.Events is null) return new($"Couldn't read ESPN's schedule for {period.Label}; will try again", LookAgain: true);

        var missing = await WithoutSpreadAsync(period, ScheduledGames(scoreboard.Events, week));
        if (missing.Count == 0) return new($"Every upcoming game in {period.Label} has a spread");

        var added = await PostOddsAsync(missing);
        // Only ever sends once a week, so this matters just when the scheduled run posted nothing.
        if (added.Count > 0) await NotifyAsync(period);
        var stillMissing = missing.Where(g => !added.Contains(g.Row)).ToList();
        return new($"Added {added.Count} late spreads for {period.Label}{StillMissing(stillMissing)}", stillMissing.Count > 0);
    });

    /// <summary>The pickable games that haven't kicked off and have no spread stored.</summary>
    private async Task<List<Game>> WithoutSpreadAsync(Period period, IEnumerable<Game> games) {
        var posted = (await GetPostedAsync(period)).Select(s => s.HomeTeam).ToHashSet();
        return games.Where(g => g.Offered && g.Row.GameTime > Now && !posted.Contains(g.Row.HomeTeam)).ToList();
    }

    /// <summary>Fetches and saves the odds of the games that have them; returns those saved.</summary>
    private async Task<List<TSpread>> PostOddsAsync(IEnumerable<Game> games) {
        var spreads = new List<TSpread>();
        foreach (var (eventId, row, _) in games) {
            try {
                if (await FetchOddsAsync(eventId, $"{row.HomeTeam} vs {row.AwayTeam}") is not { } odds) continue;
                row.HomeTeamSpread = odds.HomeSpread;
                row.AwayTeamSpread = odds.AwaySpread;
                row.OverUnder = odds.OverUnder;
                spreads.Add(row);
            } catch (Exception ex) {
                Log.Error(ex, "{Job}: unable to get odds for event {EventId}", Name, eventId);
            }
        }
        if (spreads.Count > 0) {
            await SaveAsync(spreads);
            Log.Information("{Job}: saved {Count} spreads", Name, spreads.Count);
        }
        return spreads;
    }

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    private static string NoPeriod() => "No current week found";
    private static string NotLockedYet(Period period) => $"Skipped {period.Label} — lock time {period.LockUtc} not yet reached";
    private static string StillMissing(IEnumerable<Game> games) {
        var names = string.Join(", ", games.Select(g => $"{g.Row.AwayTeam} @ {g.Row.HomeTeam}"));
        return names == "" ? "" : $"; still no odds for {names}";
    }

    private Task NotifyAsync(Period p) => spreadsPosted.NotifyAsync(Sport, p.Season, p.Week, p.Label, p.LockUtc);

    /// <param name="LookAgain">Whether a game may still be missing its odds.</param>
    private sealed record Outcome(string Message, bool LookAgain = false);

    /// <summary>
    /// Runs and records either job. Queues another look for missing odds when the run says one is
    /// needed, when it failed, or when ESPN couldn't be read for some day of the week: that day's
    /// games are left out of the scoreboard, so nothing else would notice they're missing.
    /// </summary>
    private async Task RunAsync(IJobExecutionContext context, Func<EspnDayCache.FailureTracker, Task<Outcome>> run) {
        // These jobs persist what they read, so they always read ESPN fresh (see EspnDayCache).
        using var freshEspn = EspnDayCache.Fresh();
        using var espnRequests = EspnDayCache.TrackFailures();
        var jobName = context.JobDetail.Key.Name;
        var lookAgain = true; // until proven otherwise: a run that fails needs another look most
        await Gate.WaitAsync(context.CancellationToken);
        try {
            var outcome = await run(espnRequests);
            lookAgain = outcome.LookAgain || espnRequests.AnyFailed;
            Log.Information("{JobName}: {Message}", jobName, outcome.Message);
            await observer.RecordJobSuccessAsync(jobName, outcome.Message);
        } catch (Exception ex) {
            await observer.RecordAndRethrowAsync(jobName, ex);
        } finally {
            Gate.Release();
            if (lookAgain) await MissingOddsJobs.QueueNextLookAsync(context, Sport);
        }
    }
}
