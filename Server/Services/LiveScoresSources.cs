using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-fcx.2: the one place that says which live cache serves each sport. Not a property of
/// the cache itself: ReplayCacheService serves both sports from one instance. For throws for a
/// sport with no cache, and SportsTests checks every LeagueType has one.
/// </summary>
public sealed class LiveScoresSources(IEspnCacheService nfl, ICfbCacheService cfb) {
    public ILiveScoresSource For(LeagueType sport) => sport switch {
        LeagueType.Nfl => nfl,
        LeagueType.Cfb => cfb,
        _ => throw Sports.Unsupported(sport, "live scores source"),
    };

    /// <summary>Every sport's live cache, in Sports order.</summary>
    public IEnumerable<(LeagueType Sport, ILiveScoresSource Source)> All => Sports.All.Select(d => (d.Sport, For(d.Sport)));
}
