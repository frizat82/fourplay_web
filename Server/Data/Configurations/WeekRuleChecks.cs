using FourPlayWebApp.Server.Models.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FourPlayWebApp.Server.Data.Configurations;

// frizat-b4g: the rules both control tables share, configured once. The enums are stored by
// name; a week's ScoringFormat always matches its pick count, and its postseason flag always
// matches its WeekType, so none of them can disagree.
internal static class WeekRuleChecks {
    public static void Configure<T>(EntityTypeBuilder<T> entity, string table) where T : class, IControlTableWeek {
        entity.Property(e => e.WeekType).HasConversion<string>();
        entity.Property(e => e.ScoringFormat).HasConversion<string>();
        entity.ToTable(t => {
            t.HasCheckConstraint($"CK_{table}_ScoringFormat",
                "(\"ScoringFormat\" = 'Standard' AND \"RequiredPicks\" = 4) OR " +
                "(\"ScoringFormat\" = 'Divisional' AND \"RequiredPicks\" = 3) OR " +
                "(\"ScoringFormat\" = 'Conference' AND \"RequiredPicks\" = 2) OR " +
                "(\"ScoringFormat\" = 'Final' AND \"RequiredPicks\" = 1) OR " +
                "(\"ScoringFormat\" = 'None' AND \"RequiredPicks\" = 0)");
            // The app's postseason (O/U offered, the Postseason selector) is conference
            // championships and the playoffs — for CFB, from Conf. Championships on.
            t.HasCheckConstraint($"CK_{table}_IsPostSeason", IsPostSeasonMatchesWeekType);
        });
    }

    // frizat-fcx.1: the tables whose rounds carry an IvLeagueWeekNumber (CFB, CBB), where a gap
    // between rounds is a row with no number. Index and constraint names are per table.
    public static void ConfigureNumberedRounds<T>(EntityTypeBuilder<T> entity, string table) where T : class, IControlTableWeek {
        // One row per round number per season; a gap has no number, so it's left out.
        entity.HasIndex("Season", "IvLeagueWeekNumber").IsUnique().HasFilter("\"IvLeagueWeekNumber\" IS NOT NULL");
        entity.ToTable(t => {
            // InScopeIvLeague is the one skip flag: an in-scope round has a number, a gap doesn't.
            t.HasCheckConstraint($"CK_{table}_InScope", "\"InScopeIvLeague\" = (\"IvLeagueWeekNumber\" IS NOT NULL)");
            // frizat-d47: a real round asks for 1-4 picks; only a gap carries 0. A typo'd or
            // forgotten count fails the insert rather than silently capping a round at 0.
            t.HasCheckConstraint($"CK_{table}_RequiredPicks",
                "(\"InScopeIvLeague\" AND \"RequiredPicks\" BETWEEN 1 AND 4) OR (NOT \"InScopeIvLeague\" AND \"RequiredPicks\" = 0)");
            // Every screen and push names the round by this — never blank (frizat-d47).
            t.HasCheckConstraint($"CK_{table}_WeekLabel", "\"WeekLabel\" <> ''");
        });
    }

    public const string IsPostSeasonMatchesWeekType =
        "\"IsPostSeason\" = (\"WeekType\" IN ('ConferenceChampionships', 'Playoff'))";
}
