using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using Quartz;
using Serilog;

namespace FourPlayWebApp.Server.Jobs;

/// <summary>
/// Posts the current CFB slate's spreads, and the AP rankings that come with the same scoreboard.
/// How is SpreadJobBase's, shared with NflSpreadJob.
/// </summary>
[DisallowConcurrentExecution]
public class CfbSpreadJob(
    ICfbLiveScoreFetcher fetcher,
    IEspnCoreOddsService oddsService,
    ICfbRepository repo,
    ICfbCurrentSlateService currentSlateService,
    TimeProvider timeProvider,
    IJobObserverService observer,
    ISpreadsPostedNotificationService spreadsPosted)
    : SpreadJobBase<CfbSeasonWeekConfig, CfbSpreads>(timeProvider, observer, spreadsPosted) {

    protected override LeagueType Sport => LeagueType.Cfb;

    protected override async Task<Period?> ResolvePeriodAsync() =>
        await currentSlateService.GetCurrentSlateAsync() is { } slate
            ? new Period(slate.Season, slate.Id, slate.SlateNumber, slate.Label, slate.SpreadLockDatetime)
            : null;

    protected override async Task<CfbSeasonWeekConfig> LoadWeekAsync(Period period) =>
        await repo.GetSlateByIdAsync(period.Id)
            ?? throw new InvalidOperationException($"CfbSpreadJob: current slate {period.Id} is not a slate the repository serves");

    protected override DateTime EndUtc(CfbSeasonWeekConfig slate) => slate.EndUtc;

    // The period is always the current slate.
    protected override Task<EspnScores?> FetchScoreboardAsync(CfbSeasonWeekConfig slate) => fetcher.FetchForSlateAsync(slate, isCurrentSlate: true);

    // Every FBS game is stored; only league-eligible ones (ranked and not midweek, or any CFP game) are offered.
    protected override List<Game> ScheduledGames(IReadOnlyCollection<Event> events, CfbSeasonWeekConfig slate) {
        var isCfp = CfbSlateHelpers.IsCfpSlate(slate);
        var games = new List<Game>();
        foreach (var evt in events) {
            var comp = evt.Competitions.FirstOrDefault();
            if (comp is null || comp.Status.Type.Name != TypeName.StatusScheduled) continue;

            var isEligible = isCfp
                || (CfbSlateHelpers.HasRankedTeam(comp.Competitors) && !CfbSlateHelpers.IsMidweekGame(comp.Date));
            games.Add(new Game(int.Parse(evt.Id), new CfbSpreads {
                CfbSlateId       = slate.Id,
                HomeTeam         = comp.Competitors.FirstOrDefault(c => c.HomeAway == HomeAway.Home)?.Team.Abbreviation ?? "",
                AwayTeam         = comp.Competitors.FirstOrDefault(c => c.HomeAway == HomeAway.Away)?.Team.Abbreviation ?? "",
                GameTime         = comp.Date,
                IsLeagueEligible = isEligible,
            }, isEligible));
        }
        return games;
    }

    protected override Task<SpreadOddsFetcher.ParsedSpread?> FetchOddsAsync(int eventId, string gameLabel) =>
        SpreadOddsFetcher.FetchAsync(oddsService.GetCfbEventsWithOddsAsync, oddsService.GetCfbEventsWithOddsAsync, eventId, gameLabel);

    protected override Task<IEnumerable<CfbSpreads>> GetPostedAsync(Period period) => repo.GetSpreadsForSlateAsync(period.Id);

    protected override Task SaveAsync(List<CfbSpreads> spreads) => repo.UpsertAsync(spreads);

    protected override async Task<string> SaveExtrasAsync(IReadOnlyCollection<Event> events, CfbSeasonWeekConfig slate) {
        var rankings = CfbRankingExtractor.ExtractFrom(events, slate);
        if (rankings.Ranked.Count > 0)
            await repo.AddRankingsAsync(rankings.Ranked);
        if (rankings.Unranked.Count > 0) {
            var removed = await repo.RemoveRankingsAsync(rankings.Unranked);
            Log.Information("CfbSpreadJob: cleared {Count} ranks of teams that dropped out of the poll", removed);
        }
        return $", {rankings.Ranked.Count} rankings";
    }
}
