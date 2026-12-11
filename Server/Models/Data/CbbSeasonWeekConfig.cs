using FourPlayWebApp.Shared.Models.Enum;

namespace FourPlayWebApp.Server.Models.Data;

/// <summary>
/// frizat-fcx.1: men's college basketball's control table, one row per NCAA Tournament round (and
/// per gap between rounds). Same rules as NflSeasonWeekConfig/CfbSeasonWeekConfig (WeekRuleChecks).
/// Its windows are UTC timestamps (NFL-style), every boundary at 10:00:00Z — after every US game has
/// ended, before any tips off — because the rounds run back to back and late games tip after
/// midnight UTC. A gap between rounds (or the unbet First Four) has no number and isn't in scope,
/// as in the CFB table.
/// </summary>
public class CbbSeasonWeekConfig : IControlTableWeek {
    public int Id { get; set; }
    public int Season { get; set; }               // start year, as NFL/CFB: the 2027 tournament is Season 2026
    public int? IvLeagueWeekNumber { get; set; }  // the round, 1-6 (Round of 64 .. Championship); null for a gap
    public string WeekLabel { get; set; } = string.Empty;
    public WeekType WeekType { get; set; }
    public ScoringFormat ScoringFormat { get; set; }
    public bool InScopeIvLeague { get; set; }
    public DateTime WeekStartDatetime { get; set; }
    public DateTime WeekEndDatetime { get; set; }
    public DateTime SpreadLockDatetime { get; set; } // UTC: when the round's spreads are fetched
    public string? WeekNotes { get; set; }
    public bool IsPostSeason { get; set; }
    public int RequiredPicks { get; set; }
}
