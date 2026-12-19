using FourPlayWebApp.Shared.Models.Enum;

namespace FourPlayWebApp.Shared.Models;

/// <summary>The plain facts about one sport.</summary>
/// <param name="Subdomain">The subdomain that serves it ("cfb" for cfb.ivleague.xyz); null for the bare domain.</param>
/// <param name="LeagueCost">What a league costs: a base for up to 10 members, plus this much per member after that.</param>
public sealed record SportDefinition(LeagueType Sport, string Label, string? Subdomain, (int Base, int PerHead) LeagueCost);

/// <summary>
/// frizat-fcx.2: every sport's plain facts in one place, looked up instead of branched on. A
/// two-way "Cfb ? x : nfl" branch silently treats any other sport as NFL; Of throws for a sport
/// with no definition, and SportsTests runs every lookup over every LeagueType.
/// </summary>
public static class Sports {
    // NFL moved to $200 base / $20 per head; CFB pricing is unchanged. A live formula, not a
    // per-season snapshot: changing these re-prices every season's cost display.
    public static IReadOnlyList<SportDefinition> All { get; } = [
        new(LeagueType.Nfl, "NFL", Subdomain: null, LeagueCost: (200, 20)),
        new(LeagueType.Cfb, "CFB", Subdomain: "cfb", LeagueCost: (100, 10)),
    ];

    public static SportDefinition Of(LeagueType sport) =>
        All.FirstOrDefault(d => d.Sport == sport) ?? throw new ArgumentOutOfRangeException(nameof(sport), sport, "No SportDefinition for this sport");

    /// <summary>
    /// For the default arm of a per-sport switch: a sport with no case fails loudly instead of
    /// silently taking another sport's path.
    /// </summary>
    public static ArgumentOutOfRangeException Unsupported(LeagueType sport, string what) =>
        new(nameof(sport), sport, $"No {what} for this sport");

    /// <summary>The sport a host serves: the one whose subdomain it starts with, else the bare domain's.</summary>
    public static LeagueType FromHost(string host) =>
        (All.FirstOrDefault(d => d.Subdomain is { } sub && host.StartsWith(sub + ".", StringComparison.OrdinalIgnoreCase))
         ?? All.Single(d => d.Subdomain is null)).Sport;
}
