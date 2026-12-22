using Quartz;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// Hourly: has a sport's spread job go back for the games that had no odds when the week's spreads
/// were posted (SpreadJobBase.FillMissingOddsAsync). Its own job type, because the spread
/// schedulers delete any NflSpreadJob/CfbSpreadJob they didn't schedule (TimedTriggerScheduler).
/// </summary>
[DisallowConcurrentExecution]
public class MissingOddsJob<TSpreadJob>(TSpreadJob spreadJob) : IJob where TSpreadJob : IFillsMissingOdds {
    public Task Execute(IJobExecutionContext context) => spreadJob.FillMissingOddsAsync(context);
}
