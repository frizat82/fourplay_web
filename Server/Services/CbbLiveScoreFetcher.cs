using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Helpers;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-fcx.4: one tournament round's games, as production places them. ESPN is asked for the
/// round's Eastern days; a game belongs to the round when its tip falls inside the window's UTC
/// timestamps, so a late tip (Fri 10:30 PM ET = Sat 02:30Z) stays in its round and Saturday's
/// next-round games, on the same Eastern day, don't join it.
/// </summary>
public class CbbLiveScoreFetcher(ICbbApiService cbbApi) : ICbbLiveScoreFetcher {
    // A round ends at 10:00Z (5-6 AM ET) the morning after its last day of games, so that morning's
    // Eastern day belongs to the next round: the round's last Eastern day is the day before.
    private static readonly TimeSpan EndOfGameDay = TimeSpan.FromHours(10);

    public async Task<EspnScores?> FetchForRoundAsync(CbbSeasonWeekConfig round) =>
        GameHelpers.Keep(
            await cbbApi.GetTournamentGamesAsync(
                DateOnly.FromDateTime(round.WeekStartDatetime), DateOnly.FromDateTime(round.WeekEndDatetime - EndOfGameDay)),
            games => GameHelpers.FilterEventsToTimeWindow(games, round.WeekStartDatetime, round.WeekEndDatetime));
}
