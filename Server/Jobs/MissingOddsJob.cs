using FourPlayWebApp.Shared.Models.Enum;
using Quartz;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// Has a sport's spread job go back for the games that had no odds when the week's spreads were
/// posted (SpreadJobBase.FillMissingOddsAsync). Its own job type, because the spread schedulers
/// delete any NflSpreadJob/CfbSpreadJob they didn't schedule (TimedTriggerScheduler).
/// </summary>
[DisallowConcurrentExecution]
public class MissingOddsJob<TSpreadJob>(TSpreadJob spreadJob) : IJob where TSpreadJob : IFillsMissingOdds {
    public Task Execute(IJobExecutionContext context) => spreadJob.FillMissingOddsAsync(context);
}

/// <summary>
/// When MissingOddsJob runs: an hour after a run that left a game without odds, and otherwise only
/// once a day and after a restart (queued runs live in memory). Never on an hourly timer — every
/// run wakes the database, which bills for the time it's awake.
/// </summary>
public static class MissingOddsJobs {
    // Not named "NFL/CFB Spreads ...": the Job Manager's "run spreads now" picks jobs by that prefix.
    public static readonly JobKey Nfl = new("NFL Missing Odds");
    public static readonly JobKey Cfb = new("CFB Missing Odds");
    public static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);
    private const string RetryGroup = "Missing Odds Retry";

    /// <summary>Queues the next look, unless one is already waiting.</summary>
    public static async Task QueueNextLookAsync(IJobExecutionContext context, LeagueType sport) {
        var job = sport == LeagueType.Cfb ? Cfb : Nfl;
        // Demo/replay stacks never register it — their data is seeded.
        if (!await context.Scheduler.CheckExists(job, context.CancellationToken)) return;
        // One that already fired (such as the run asking) has no next fire time.
        var triggers = await context.Scheduler.GetTriggersOfJob(job, context.CancellationToken);
        if (triggers.Any(t => t.Key.Group == RetryGroup && t.GetNextFireTimeUtc() is not null)) return;
        await context.Scheduler.ScheduleJob(TriggerBuilder.Create()
            .WithIdentity(Guid.NewGuid().ToString("N"), RetryGroup)
            .ForJob(job)
            .StartAt(DateTimeOffset.UtcNow + RetryDelay)
            .Build(), context.CancellationToken);
    }
}
