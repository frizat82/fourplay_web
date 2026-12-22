namespace FourPlayWebApp.Shared.Models.Data;

// Common shape NflSpreads and CfbSpreads both already have — lets SpreadCalculator (Server/Services)
// compute juice-adjusted spreads/totals and pick outcomes once, shared by both sports, instead of
// each sport carrying its own copy of that arithmetic. Settable where the spread jobs fill in odds and
// refresh a stored row (SpreadJobBase, Upserts.RefreshSpread).
public interface IOddsRow {
    string HomeTeam { get; }
    string AwayTeam { get; set; }
    double HomeTeamSpread { get; set; }
    double AwayTeamSpread { get; set; }
    double OverUnder { get; set; }
    DateTimeOffset DateCreated { get; }
    DateTimeOffset GameTime { get; set; }
}
