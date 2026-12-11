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
    private readonly IReadOnlyDictionary<LeagueType, ILiveScoresSource> _bySport = new Dictionary<LeagueType, ILiveScoresSource> {
        [LeagueType.Nfl] = nfl,
        [LeagueType.Cfb] = cfb,
    };

    public ILiveScoresSource For(LeagueType sport) =>
        _bySport.TryGetValue(sport, out var source) ? source
            : throw new ArgumentOutOfRangeException(nameof(sport), sport, "No live scores source for this sport");

    /// <summary>Every sport's live cache, in Sports order.</summary>
    public IEnumerable<(LeagueType Sport, ILiveScoresSource Source)> All => Sports.All.Select(d => (d.Sport, For(d.Sport)));
}
