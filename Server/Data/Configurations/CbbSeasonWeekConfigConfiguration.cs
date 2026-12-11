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
        WeekRuleChecks.ConfigureNumberedRounds(entity, "CbbSeasonWeekConfigs");
    }
}
