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
        var problems = new List<string>();
        // Each sport on its own: one throwing (an ESPN timeout) neither skips nor hides the other.
        await CheckAsync("NFL", async () => await check.CheckNflAsync(await leagueRepository.GetNflSeasonWeekConfigsAsync()));
        await CheckAsync("CFB", async () => await check.CheckCfbAsync(await cfbRepository.GetAllSlatesAsync()));
        if (problems.Count > 0)
            throw new JobExecutionException($"Schedule check found {problems.Count} problem(s):\n{string.Join("\n", problems)}");

        async Task CheckAsync(string sport, Func<Task<IReadOnlyList<string>>> run) {
            try { problems.AddRange(await run()); }
            catch (Exception ex) { problems.Add($"{sport} check failed: {ex.Message}"); }
        }
    }
}
