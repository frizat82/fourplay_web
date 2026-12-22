using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using Quartz;
using Serilog;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// Saving final scores — one implementation for both sports. NflScoresJob/CfbScoresJob only say
/// which weeks to read, which ESPN endpoint has them, and how a game becomes their row.
/// </summary>
/// <typeparam name="TWeek">The sport's control-table row.</typeparam>
public abstract class ScoresJobBase<TWeek, TScore> : IJob where TScore : class, IScoreRow {
    private string Name => GetType().Name;

    /// <summary>The weeks to read, earliest first. None = nothing to do (e.g. off-season).</summary>
    protected abstract Task<(int Season, List<TWeek> Weeks)> WeeksToFetchAsync(bool currentWeekOnly);
    protected abstract string Describe(TWeek week);
    protected abstract Task<EspnScores?> FetchAsync(TWeek week);
    /// <summary>Only finished games: a half-played one must never be stored as a result.</summary>
    protected abstract IEnumerable<TScore> FinalScores(Event[] events, TWeek week);
    protected abstract Task SaveAsync(List<TScore> scores);
    /// <summary>Drops the Scores page's cached copy of every week just saved.</summary>
    protected abstract void InvalidateCache(List<TScore> scores);
    protected abstract Task CheckWeekResultsAsync(int season);

    public async Task Execute(IJobExecutionContext context) {
        // This job persists what it reads, so it always reads ESPN fresh (see EspnDayCache).
        using var freshEspn = EspnDayCache.Fresh();

        var (season, weeks) = await WeeksToFetchAsync(ScoresJobs.IsCurrentWeekOnly(context));
        if (weeks.Count == 0) {
            Log.Information("{Job}: no weeks to fetch", Name);
            return;
        }

        var scores = new List<TScore>();
        // Windows are compared to kickoffs by calendar date (GameHelpers.FilterEventsToDateWindow),
        // so a late game on a boundary day can match two weeks. The earlier one is right, and the
        // tables' unique keys include the week, so they wouldn't catch it.
        var seenGames = new HashSet<(string Home, string Away, DateTimeOffset GameTime)>();
        // One week's failed fetch must not cost the other weeks' scores (live incident 2026-09-19).
        var failedWeeks = 0;
        foreach (var week in weeks) {
            EspnScores? scoreboard;
            try {
                scoreboard = await FetchAsync(week);
            } catch (Exception ex) {
                failedWeeks++;
                Log.Warning(ex, "{Job}: failed to fetch {Week}, skipping it", Name, Describe(week));
                continue;
            }
            if (scoreboard?.Events is null) continue;
            scores.AddRange(FinalScores(scoreboard.Events, week).Where(s => seenGames.Add((s.HomeTeam, s.AwayTeam, s.GameTime))));
        }

        // Every week failing means ESPN is down: fail the job so it alerts. Saving nothing is
        // normal — most runs find no new finals.
        if (failedWeeks == weeks.Count) {
            await ScoresJobs.RetryFailedOnFinalRunAsync(context);
            throw new InvalidOperationException($"{Name}: every ESPN fetch failed this run — see prior warnings for individual errors.");
        }
        if (scores.Count == 0) return;

        await SaveAsync(scores);
        InvalidateCache(scores);
        Log.Information("{Job}: saved {Count} final scores", Name, scores.Count);

        // Driven by the finals just saved, not a separately guessed schedule. A failure here is
        // logged with its season, then fails the job so it alerts too; the scores are already in.
        try {
            await CheckWeekResultsAsync(season);
        } catch (Exception ex) {
            Log.Error(ex, "{Job}: week-result notification check failed for season {Season}", Name, season);
            throw;
        }
    }
}
