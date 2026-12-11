using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using Quartz;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// frizat-hfv: daily, checks prod's own control-table rows against ESPN's real schedule
/// (ScheduleCoverageCheck, the same check CI runs on the shipped rows). CI can't see prod-only
/// rows (hand edits, seasons seeded before a migration existed) or a kickoff ESPN sets after we
/// release (CFP times, the basketball bracket after Selection Sunday). A problem fails the job, so
/// JobFailureAlertListener posts it to the job-failure Discord channel, deduped to one alert per
/// day while it lasts. Read-only: never edits the control table.
/// </summary>
public class ScheduleCheckJob(ILeagueRepository leagueRepository, ICfbRepository cfbRepository, ScheduleCoverageCheck check) : IJob {
    public async Task Execute(IJobExecutionContext context) {
        var problems = (await check.CheckNflAsync(await leagueRepository.GetNflSeasonWeekConfigsAsync()))
            .Concat(await check.CheckCfbAsync((await cfbRepository.GetAllSlatesAsync()).ToList()))
            .ToList();
        if (problems.Count > 0)
            throw new JobExecutionException($"Schedule check found {problems.Count} problem(s):\n{string.Join("\n", problems)}");
    }
}
