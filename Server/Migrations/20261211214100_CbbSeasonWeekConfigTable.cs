using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FourPlayWebApp.Server.Migrations
{
    /// <inheritdoc />
    public partial class CbbSeasonWeekConfigTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CbbSeasonWeekConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Season = table.Column<int>(type: "integer", nullable: false),
                    IvLeagueWeekNumber = table.Column<int>(type: "integer", nullable: true),
                    WeekLabel = table.Column<string>(type: "text", nullable: false),
                    WeekType = table.Column<string>(type: "text", nullable: false),
                    ScoringFormat = table.Column<string>(type: "text", nullable: false),
                    InScopeIvLeague = table.Column<bool>(type: "boolean", nullable: false),
                    WeekStartDatetime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    WeekEndDatetime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SpreadLockDatetime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    WeekNotes = table.Column<string>(type: "text", nullable: true),
                    IsPostSeason = table.Column<bool>(type: "boolean", nullable: false),
                    RequiredPicks = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CbbSeasonWeekConfigs", x => x.Id);
                    table.CheckConstraint("CK_CbbSeasonWeekConfigs_InScope", "\"InScopeIvLeague\" = (\"IvLeagueWeekNumber\" IS NOT NULL)");
                    table.CheckConstraint("CK_CbbSeasonWeekConfigs_IsPostSeason", "\"IsPostSeason\" = (\"WeekType\" IN ('ConferenceChampionships', 'Playoff'))");
                    table.CheckConstraint("CK_CbbSeasonWeekConfigs_RequiredPicks", "(\"InScopeIvLeague\" AND \"RequiredPicks\" BETWEEN 1 AND 4) OR (NOT \"InScopeIvLeague\" AND \"RequiredPicks\" = 0)");
                    table.CheckConstraint("CK_CbbSeasonWeekConfigs_ScoringFormat", "(\"ScoringFormat\" = 'Standard' AND \"RequiredPicks\" = 4) OR (\"ScoringFormat\" = 'Divisional' AND \"RequiredPicks\" = 3) OR (\"ScoringFormat\" = 'Conference' AND \"RequiredPicks\" = 2) OR (\"ScoringFormat\" = 'Final' AND \"RequiredPicks\" = 1) OR (\"ScoringFormat\" = 'None' AND \"RequiredPicks\" = 0)");
                    table.CheckConstraint("CK_CbbSeasonWeekConfigs_WeekLabel", "\"WeekLabel\" <> ''");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CbbSeasonWeekConfigs_Season_IvLeagueWeekNumber",
                table: "CbbSeasonWeekConfigs",
                columns: new[] { "Season", "IvLeagueWeekNumber" },
                unique: true,
                filter: "\"IvLeagueWeekNumber\" IS NOT NULL");

            // frizat-fcx.1: the 2027 men's NCAA Tournament (Season 2026, the start-year convention
            // NFL/CFB use; ESPN calls it 2027). Dates are ESPN's 2027 calendar. Every boundary is
            // 10:00:00Z (5-6 AM ET): after every US game has ended, before any tips off, so a late
            // tip (00:50Z for the title game) stays in its round. Spreads are fetched at 10:00Z on
            // each round's first day. The gaps between rounds and the unbet First Four are rows with
            // no number, so every moment of the tournament belongs to exactly one row.
            DateTime Z(int month, int day) => new(2027, month, day, 10, 0, 0, DateTimeKind.Utc);
            DateTime EndBefore(int month, int day) => Z(month, day).AddSeconds(-1);
            var columns = new[] {
                "Season", "IvLeagueWeekNumber", "WeekLabel", "WeekType", "ScoringFormat", "InScopeIvLeague",
                "WeekStartDatetime", "WeekEndDatetime", "SpreadLockDatetime", "WeekNotes", "IsPostSeason", "RequiredPicks",
            };
            migrationBuilder.InsertData("CbbSeasonWeekConfigs", columns, new object?[,] {
                { 2026, null, "First Four", "Dead", "None", false, Z(3, 16), EndBefore(3, 18), Z(3, 16), "Tue 3/16-Wed 3/17; not bet", false, 0 },
                { 2026, 1, "Round of 64", "Playoff", "Standard", true, Z(3, 18), EndBefore(3, 20), Z(3, 18), "Thu 3/18-Fri 3/19", true, 4 },
                { 2026, 2, "Round of 32", "Playoff", "Standard", true, Z(3, 20), EndBefore(3, 22), Z(3, 20), "Sat 3/20-Sun 3/21", true, 4 },
                { 2026, null, "Break before the Sweet 16", "Dead", "None", false, Z(3, 22), EndBefore(3, 25), Z(3, 22), null, false, 0 },
                { 2026, 3, "Sweet 16", "Playoff", "Standard", true, Z(3, 25), EndBefore(3, 27), Z(3, 25), "Thu 3/25-Fri 3/26", true, 4 },
                { 2026, 4, "Elite 8", "Playoff", "Conference", true, Z(3, 27), EndBefore(3, 29), Z(3, 27), "Sat 3/27-Sun 3/28", true, 2 },
                { 2026, null, "Break before the Final Four", "Dead", "None", false, Z(3, 29), EndBefore(4, 3), Z(3, 29), null, false, 0 },
                { 2026, 5, "Final Four", "Playoff", "Conference", true, Z(4, 3), EndBefore(4, 4), Z(4, 3), "Sat 4/3; both semifinals", true, 2 },
                { 2026, null, "Break before the Championship", "Dead", "None", false, Z(4, 4), EndBefore(4, 5), Z(4, 4), null, false, 0 },
                { 2026, 6, "Championship", "Playoff", "Final", true, Z(4, 5), EndBefore(4, 6), Z(4, 5), "Mon 4/5; the real spread (no tease)", true, 1 },
            });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CbbSeasonWeekConfigs");
        }
    }
}
