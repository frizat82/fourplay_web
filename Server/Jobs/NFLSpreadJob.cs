using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Helpers.Extensions;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using Quartz;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>Posts the current NFL week's spreads. How is SpreadJobBase's, shared with CfbSpreadJob.</summary>
[DisallowConcurrentExecution]
public class NflSpreadJob(
    IEspnCoreOddsService sportsOdds,
    INflLiveScoreFetcher fetcher,
    ILeagueRepository leagueRepository,
    INflCurrentWeekService nflCurrentWeekService,
    TimeProvider timeProvider,
    IJobObserverService observer,
    ISpreadsPostedNotificationService spreadsPosted)
    : SpreadJobBase<NflSeasonWeekConfig, NflSpreads>(timeProvider, observer, spreadsPosted) {

    protected override LeagueType Sport => LeagueType.Nfl;

    protected override async Task<Period?> ResolvePeriodAsync() {
        var week = await nflCurrentWeekService.GetCurrentWeekAsync();
        return new Period(week.Season, week.WeekId, week.WeekId, week.WeekLabel, week.SpreadLockDatetime);
    }

    protected override async Task<NflSeasonWeekConfig> LoadWeekAsync(Period period) =>
        (await leagueRepository.GetNflSeasonWeekConfigsAsync(period.Season)).FirstOrDefault(c => c.WeekId == period.Id)
            ?? throw new InvalidOperationException($"NflSpreadJob: no NflSeasonWeekConfig row for {period.Season} week {period.Id}");

    protected override DateTime EndUtc(NflSeasonWeekConfig week) => week.WeekEndDatetime;

    // By the row's date window — never ESPN's own week=N bucketing (frizat-11t's NFL mirror).
    protected override Task<EspnScores?> FetchScoreboardAsync(NflSeasonWeekConfig week) => fetcher.FetchForWeekAsync(week);

    protected override List<Game> ScheduledGames(IReadOnlyCollection<Event> events, NflSeasonWeekConfig week) =>
        (from evt in events
         from competition in evt.Competitions
         where competition.Status.Type.Name == TypeName.StatusScheduled
         let row = new CompetitionBySeason { Id = int.Parse(evt.Id), Season = evt.Season, Competition = competition }.ParseCompetitionToNflSpreads(week.WeekId)
         where row is not null
         select new Game(int.Parse(evt.Id), row)).ToList();

    protected override Task<SpreadOddsFetcher.ParsedSpread?> FetchOddsAsync(int eventId, string gameLabel) =>
        SpreadOddsFetcher.FetchAsync(sportsOdds.GetEventsWithOddsAsync, sportsOdds.GetEventsWithOddsAsync, eventId, gameLabel);

    protected override async Task<IEnumerable<NflSpreads>> GetPostedAsync(Period period) =>
        await leagueRepository.GetNflSpreadsAsync(period.Season, period.Id) ?? [];

    protected override Task SaveAsync(List<NflSpreads> spreads) => leagueRepository.UpsertAsync(spreads);
}
