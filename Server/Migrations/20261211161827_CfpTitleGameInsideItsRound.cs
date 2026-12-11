using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FourPlayWebApp.Server.Migrations
{
    /// <summary>
    /// frizat-t6x: the 2027 CFP National Championship kicks off Mon 1/25, 7:30 PM ET, which ESPN
    /// lists as 2027-01-26T00:30Z. The Championship slate ended 1/25, and CFB reads slate dates as
    /// UTC days, so the game fell outside its own slate: no spread, no saved final, and polling
    /// stopped before kickoff. Ending the slate on 1/26 puts the game back inside it. Until the
    /// off-season move to UTC timestamps (frizat-9i0), a CFB slate whose last game is a night game
    /// has to end the day after. ControlTableScheduleContractTests catches it if one doesn't.
    /// Guarded on the old end date, so a row someone already corrected by hand is left alone.
    /// </summary>
    public partial class CfpTitleGameInsideItsRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "CfbSeasonWeekConfigs" SET "WeekEndDate" = DATE '2027-01-26'
                WHERE "Season" = 2026 AND "IvLeagueWeekNumber" = 18 AND "WeekEndDate" = DATE '2027-01-25';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "CfbSeasonWeekConfigs" SET "WeekEndDate" = DATE '2027-01-25'
                WHERE "Season" = 2026 AND "IvLeagueWeekNumber" = 18 AND "WeekEndDate" = DATE '2027-01-26';
                """);
        }
    }
}
