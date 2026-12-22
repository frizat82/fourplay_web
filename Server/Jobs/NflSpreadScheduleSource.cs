using FourPlayWebApp.Server.Services.Repositories.Interfaces;

namespace FourPlayWebApp.Server.Jobs;

// TODO: build the NFL spread-lock rule into code. The rule is: grab spreads 10 hours before the
// week's first game. Today it lives only in the control table: each NflSeasonWeekConfigs row's
// SpreadLockDatetime is typed in by hand, so a row with the wrong FirstGameOfWeekStartDatetime
// locks at the wrong time. On 2026-12-22, Weeks 16 and 17 listed a Friday first game and missed
// the Christmas Eve and New Year's Eve Thursday games, so spreads would have gone out after those
// kickoffs; both rows were fixed by hand. To build:
//   - derive the lock from the first game (FirstGameOfWeekStartDatetime - 10h), or at least have
//     the daily Schedule Check flag any row where it doesn't match;
//   - check FirstGameOfWeekStartDatetime against ESPN's earliest kickoff for the week;
//   - reschedule a week's trigger when its lock time changes: the job name has no time in it, so
//     TimedTriggerScheduler keeps the old trigger and a corrected row only takes effect after a
//     restart.
public class NflSpreadScheduleSource(ILeagueRepository repo) : ISpreadScheduleSource {
    public async Task<IEnumerable<TimedTriggerCandidate>> GetCandidatesAsync() {
        var configsTask = repo.GetNflSeasonWeekConfigsAsync();
        var weeksWithDataTask = repo.GetWeeksWithSpreadDataAsync();
        await Task.WhenAll(configsTask, weeksWithDataTask);
        var configs = configsTask.Result;
        var weeksWithData = weeksWithDataTask.Result;

        return configs.Select(cfg => new TimedTriggerCandidate(
            cfg.SpreadLockDatetime,
            $"NFL Spreads {cfg.Season} Wk{cfg.WeekId}",
            $"NFL spreads for {cfg.WeekLabel} — scheduled lock time",
            weeksWithData.Contains((cfg.Season, cfg.WeekId))));
    }
}
