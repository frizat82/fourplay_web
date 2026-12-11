using FourPlayWebApp.Server.Models;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Models.Identity;
using FourPlayWebApp.Shared.Models.Data;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FourPlayWebApp.Server.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options) {
    public DbSet<LeagueJuiceMapping> LeagueJuiceMapping { get; set; }
    public DbSet<LeagueJuiceReminderSent> LeagueJuiceReminderSent { get; set; }
    public DbSet<LeagueUserMapping> LeagueUserMapping { get; set; }
    public DbSet<NflPicks> NflPicks { get; set; }
    public DbSet<NflWeeks> NflWeeks { get; set; }
    public DbSet<Invitation> Invitations { get; set; }
    public DbSet<NflSpreads> NflSpreads { get; set; }
    public DbSet<NflScores> NflScores { get; set; }
    public DbSet<LeagueInfo> LeagueInfo { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<CfbSpreads> CfbSpreads { get; set; }
    public DbSet<CfbScores> CfbScores { get; set; }
    public DbSet<CfbPicks> CfbPicks { get; set; }
    public DbSet<CfbSeasonWeekConfig> CfbSeasonWeekConfigs { get; set; }
    public DbSet<CbbSeasonWeekConfig> CbbSeasonWeekConfigs { get; set; }
    public DbSet<NflSeasonWeekConfig> NflSeasonWeekConfigs { get; set; }
    public DbSet<CfbRanking> CfbRankings { get; set; }
    public DbSet<LeagueInviteLink> LeagueInviteLinks { get; set; }
    public DbSet<LeagueMembershipInvite> LeagueMembershipInvites { get; set; }
    public DbSet<WeekResultNotificationSent> WeekResultNotificationSent { get; set; }
    public DbSet<PushSubscription> PushSubscriptions { get; set; }
    public DbSet<NotificationPreferences> NotificationPreferences { get; set; }
    public DbSet<SpreadsPostedNotificationSent> SpreadsPostedNotificationSent { get; set; }
    public DbSet<PickLiveNotificationState> PickLiveNotificationStates { get; set; }
    public DbSet<TeamLiveNotificationState> TeamLiveNotificationStates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        base.OnModelCreating(modelBuilder);

        // Apply all IEntityTypeConfiguration<T> classes in this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }

}
