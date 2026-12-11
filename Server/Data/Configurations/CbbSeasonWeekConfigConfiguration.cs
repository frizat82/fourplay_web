using FourPlayWebApp.Server.Models.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FourPlayWebApp.Server.Data.Configurations;

// frizat-fcx.1: the CFB table's rules (a gap between rounds has no number and isn't in scope), on
// NFL-style timestamp windows.
public class CbbSeasonWeekConfigConfiguration : IEntityTypeConfiguration<CbbSeasonWeekConfig>
{
    public void Configure(EntityTypeBuilder<CbbSeasonWeekConfig> entity)
    {
        entity.HasKey(e => e.Id);
        WeekRuleChecks.Configure(entity, "CbbSeasonWeekConfigs");

        entity.HasIndex(e => new { e.Season, e.IvLeagueWeekNumber })
            .IsUnique()
            .HasFilter("\"IvLeagueWeekNumber\" IS NOT NULL");

        entity.ToTable(t => {
            t.HasCheckConstraint("CK_CbbSeasonWeekConfigs_InScope", "\"InScopeIvLeague\" = (\"IvLeagueWeekNumber\" IS NOT NULL)");
            t.HasCheckConstraint("CK_CbbSeasonWeekConfigs_RequiredPicks",
                "(\"InScopeIvLeague\" AND \"RequiredPicks\" BETWEEN 1 AND 4) OR (NOT \"InScopeIvLeague\" AND \"RequiredPicks\" = 0)");
            t.HasCheckConstraint("CK_CbbSeasonWeekConfigs_WeekLabel", "\"WeekLabel\" <> ''");
        });
    }
}
