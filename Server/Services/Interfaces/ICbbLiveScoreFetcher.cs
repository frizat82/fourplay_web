using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services.Interfaces;

/// <summary>One NCAA Tournament round's games, as production places them (frizat-fcx.4).</summary>
public interface ICbbLiveScoreFetcher {
    Task<EspnScores?> FetchForRoundAsync(CbbSeasonWeekConfig round);
}
