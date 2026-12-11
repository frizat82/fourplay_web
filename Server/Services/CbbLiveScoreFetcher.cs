using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Helpers;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-fcx.4: one tournament round's games, as production places them. ESPN is asked for every
/// (Eastern) day the round's window touches; a game belongs to the round when its tip falls inside
/// the window's UTC timestamps, so a late tip (Fri 10:30 PM ET = Sat 02:30Z) stays in its round and
/// Saturday's next-round games, on the same Eastern day, don't join it.
/// </summary>
public class CbbLiveScoreFetcher(ICbbApiService cbbApi) {
    public async Task<EspnScores?> FetchForRoundAsync(CbbSeasonWeekConfig round) {
        var scoreboard = await cbbApi.GetTournamentGamesAsync(
            DateOnly.FromDateTime(round.WeekStartDatetime), DateOnly.FromDateTime(round.WeekEndDatetime));
        if (scoreboard?.Events is null) return null;

        var games = GameHelpers.FilterEventsToTimeWindow(scoreboard.Events, round.WeekStartDatetime, round.WeekEndDatetime);
        return games.Length == 0 ? null : GameHelpers.WithEvents(scoreboard, games);
    }
}
