using FourPlayWebApp.Server.Models;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Models.Identity;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Repositories;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// TDD, written RED first (frizat-pxy follow-on plan, Phase 1): LeagueRepository.UpsertAsync is
// AddNewNflSpreadsAsync renamed to satisfy the shared ISpreadRepository<NflSpreads> contract —
// behavior is unchanged (already-correct upsert-by-key), this just pins it under the new name and
// adds coverage for the new GetWeeksWithSpreadDataAsync query needed by the data-driven catch-up
// scheduler (Phase 2/3).
public class LeagueRepositoryTests
{
    [Fact]
    public async Task UpsertAsync_NewWeek_Inserts()
    {
        var factory = new DbContextFactoryStub(nameof(UpsertAsync_NewWeek_Inserts));
        var repo = new LeagueRepository(factory);

        await repo.UpsertAsync([
            new NflSpreads { Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B", HomeTeamSpread = -3.5, AwayTeamSpread = 3.5 },
        ]);

        var saved = await factory.CreateDbContext().NflSpreads.SingleAsync(s => s.Season == 2026 && s.NflWeek == 3);
        Assert.Equal(-3.5, saved.HomeTeamSpread);
    }

    // SpreadCalculatorProvider keeps a week's spreads for an hour, so a game whose odds came in late
    // (MissingOddsJob) would otherwise stay unpickable for that long after it was saved.
    // A pick'em is a posted line of 0: like any other, it mustn't move once people can pick it.
    [Fact]
    public async Task UpsertAsync_KeepsAPostedPickEm()
    {
        var repo = new LeagueRepository(new DbContextFactoryStub(nameof(UpsertAsync_KeepsAPostedPickEm)));
        NflSpreads Line(double home, double overUnder) => new() {
            Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B", HomeTeamSpread = home, AwayTeamSpread = -home, OverUnder = overUnder,
        };

        await repo.UpsertAsync([Line(0, 44.5)]);
        await repo.UpsertAsync([Line(-1.5, 47)]);

        var stored = Assert.Single((await repo.GetNflSpreadsAsync(2026, 3))!);
        Assert.Equal((0, 44.5), (stored.HomeTeamSpread, stored.OverUnder));
    }

    [Fact]
    public async Task UpsertAsync_DropsTheWeeksCachedSpreads()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var repo = new LeagueRepository(new DbContextFactoryStub(nameof(UpsertAsync_DropsTheWeeksCachedSpreads)), cache);
        cache.Set(LeagueCacheKeys.NflSpreads(2026, 3), new List<NflSpreads>());

        await repo.UpsertAsync([new NflSpreads { Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B" }]);

        Assert.False(cache.TryGetValue(LeagueCacheKeys.NflSpreads(2026, 3), out _));
    }

    // frizat-tf1: a spread's odds freeze once real (non-zero) values are captured — a locked line
    // shouldn't move after users have already picked against it — but GameTime must keep refreshing
    // regardless, since NFL flex-scheduling or a weather delay can push a game's real kickoff later
    // than whatever was true when the spread first posted. CfbRepository.UpsertAsync already
    // refreshes GameTime unconditionally on every upsert; LeaderboardService's "has every game for
    // this week started" check (used to decide whether an incomplete pick set is a genuine loss)
    // depends on NflSpreads.GameTime staying accurate the same way.
    [Fact]
    public async Task UpsertAsync_RefreshesGameTime_EvenWhenSpreadIsAlreadyLockedIn()
    {
        var factory = new DbContextFactoryStub(nameof(UpsertAsync_RefreshesGameTime_EvenWhenSpreadIsAlreadyLockedIn));
        var originalKickoff = new DateTimeOffset(2026, 9, 14, 13, 0, 0, TimeSpan.Zero);
        var seedDb = factory.CreateDbContext();
        seedDb.NflSpreads.Add(new NflSpreads {
            Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B",
            HomeTeamSpread = -3.5, AwayTeamSpread = 3.5, GameTime = originalKickoff,
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var flexedKickoff = originalKickoff.AddHours(3);
        await repo.UpsertAsync([
            // Same non-zero spread as before (a real re-fetch of an already-locked line) but with a
            // later GameTime — simulates a flex/weather-delay reschedule.
            new NflSpreads { Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B", HomeTeamSpread = -7, AwayTeamSpread = 7, GameTime = flexedKickoff },
        ]);

        var saved = await factory.CreateDbContext().NflSpreads.SingleAsync(s => s.Season == 2026 && s.NflWeek == 3);
        Assert.Equal(-3.5, saved.HomeTeamSpread); // spread itself stays locked
        Assert.Equal(flexedKickoff, saved.GameTime); // but GameTime still refreshes
    }

    [Fact]
    public async Task GetWeeksWithSpreadDataAsync_ReturnsSeasonWeekPairsWithSpreads()
    {
        var factory = new DbContextFactoryStub(nameof(GetWeeksWithSpreadDataAsync_ReturnsSeasonWeekPairsWithSpreads));
        var seedDb = factory.CreateDbContext();
        seedDb.NflSpreads.Add(new NflSpreads { Season = 2026, NflWeek = 3, HomeTeam = "A", AwayTeam = "B" });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var weeksWithData = await repo.GetWeeksWithSpreadDataAsync();

        Assert.Contains((2026, 3), weeksWithData);
        Assert.DoesNotContain((2026, 4), weeksWithData);
    }

    // ── DeleteLeagueAsync ──────────────────────────────────────────────────────

    // frizat: mirrors DemoDataSeeder.PurgeUnknownLeaguesAsync's explicit ordered RemoveRange —
    // every FK off LeagueInfo is DB-level Cascade already, but deleting explicitly (not relying
    // solely on cascade) keeps this correct against the in-memory provider too, which doesn't
    // enforce relational FK cascade the way real Postgres does.
    [Fact]
    public async Task DeleteLeagueAsync_RemovesLeagueAndAllDependentRows()
    {
        var factory = new DbContextFactoryStub(nameof(DeleteLeagueAsync_RemovesLeagueAndAllDependentRows));
        var seedDb = factory.CreateDbContext();

        var league = new LeagueInfo { LeagueName = "Doomed League", OwnerUserId = "owner-1" };
        var otherLeague = new LeagueInfo { LeagueName = "Untouched League", OwnerUserId = "owner-2" };
        seedDb.LeagueInfo.AddRange(league, otherLeague);
        await seedDb.SaveChangesAsync();

        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = league.Id, UserId = "owner-1" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = otherLeague.Id, UserId = "owner-2" });
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping {
            LeagueId = league.Id, Season = 2025, Juice = 13, JuiceDivisional = 10, JuiceConference = 6, WeeklyCost = 5,
        });
        seedDb.NflPicks.Add(new NflPicks { LeagueId = league.Id, UserId = "owner-1", Team = "BUF", NflWeek = 1, Season = 2025 });
        seedDb.CfbPicks.Add(new CfbPicks { LeagueId = league.Id, UserId = "owner-1", Team = "MICH", CfbSlateId = 1, Season = 2025 });
        seedDb.Invitations.Add(new Invitation { Email = "friend@example.com", LeagueId = league.Id, InvitedByUserId = "owner-1" });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.DeleteLeagueAsync(league.Id);

        var db = factory.CreateDbContext();
        Assert.False(await db.LeagueInfo.AnyAsync(l => l.Id == league.Id));
        Assert.False(await db.LeagueUserMapping.AnyAsync(m => m.LeagueId == league.Id));
        Assert.False(await db.LeagueJuiceMapping.AnyAsync(m => m.LeagueId == league.Id));
        Assert.False(await db.NflPicks.AnyAsync(p => p.LeagueId == league.Id));
        Assert.False(await db.CfbPicks.AnyAsync(p => p.LeagueId == league.Id));
        Assert.False(await db.Invitations.AnyAsync(i => i.LeagueId == league.Id));

        // Unrelated league and its own mapping survive untouched.
        Assert.True(await db.LeagueInfo.AnyAsync(l => l.Id == otherLeague.Id));
        Assert.True(await db.LeagueUserMapping.AnyAsync(m => m.LeagueId == otherLeague.Id));
    }

    // GetLeagueInfoAsync backs every owner check and the leaderboard's sport lookup, and none of
    // its callers read the collections — Including both multiplied the row count (members ×
    // juice seasons) for nothing and tripped EF's MultipleCollectionIncludeWarning in prod.
    // SqliteTestDb, not DbContextFactoryStub: the stub shares one context, whose change tracker
    // would fix up the collections from the seeded entities and hide what the query loaded.
    [Fact]
    public Task GetLeagueInfoAsync_ReturnsLeagueRowOnly_WithoutLoadingCollections() =>
        SqliteTestDb.WithDb(nameof(GetLeagueInfoAsync_ReturnsLeagueRowOnly_WithoutLoadingCollections), async factory =>
        {
            int leagueId;
            await using (var seedDb = await factory.CreateDbContextAsync())
            {
                await SqliteTestDb.SeedUser(seedDb, "owner-1");
                await SqliteTestDb.SeedUser(seedDb, "user-2");
                var league = new LeagueInfo { LeagueName = "L", OwnerUserId = "owner-1", LeagueType = LeagueType.Cfb };
                seedDb.LeagueInfo.Add(league);
                await seedDb.SaveChangesAsync();
                leagueId = league.Id;
                seedDb.LeagueUserMapping.AddRange(
                    new LeagueUserMapping { LeagueId = leagueId, UserId = "owner-1" },
                    new LeagueUserMapping { LeagueId = leagueId, UserId = "user-2" });
                seedDb.LeagueJuiceMapping.AddRange(
                    new LeagueJuiceMapping { LeagueId = leagueId, Season = 2025, Juice = 13, JuiceDivisional = 10, JuiceConference = 6, WeeklyCost = 5 },
                    new LeagueJuiceMapping { LeagueId = leagueId, Season = 2026, Juice = 13, JuiceDivisional = 10, JuiceConference = 6, WeeklyCost = 5 });
                await seedDb.SaveChangesAsync();
            }

            var result = await new LeagueRepository(factory).GetLeagueInfoAsync(leagueId);

            Assert.Equal("owner-1", result.OwnerUserId);
            Assert.Equal(LeagueType.Cfb, result.LeagueType);
            Assert.Empty(result.LeagueUserMappings);
            Assert.Empty(result.LeagueJuiceMappings);
        });

    // Callers map this to a 404 (LoadOwnedLeagueAsync, CfbPicksController.GetPickCounts, …).
    [Fact]
    public async Task GetLeagueInfoAsync_UnknownLeague_Throws()
    {
        var repo = new LeagueRepository(new DbContextFactoryStub(nameof(GetLeagueInfoAsync_UnknownLeague_Throws)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.GetLeagueInfoAsync(999));
    }

    // ── Soft-delete league membership ───────────────────────────────────────────
    // frizat: removing a member must keep their pick history for audit purposes — flip IsActive
    // instead of hard-deleting the LeagueUserMapping row.

    [Fact]
    public async Task RemoveLeagueUserMappingAsync_SetsInactive_DoesNotDeleteRow()
    {
        var factory = new DbContextFactoryStub(nameof(RemoveLeagueUserMappingAsync_SetsInactive_DoesNotDeleteRow));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "user-1" });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.RemoveLeagueUserMappingAsync(1, "user-1");

        var db = factory.CreateDbContext();
        var mapping = await db.LeagueUserMapping.SingleAsync(m => m.LeagueId == 1 && m.UserId == "user-1");
        Assert.False(mapping.IsActive);
        Assert.NotNull(mapping.RemovedAt);
    }

    // frizat: (LeagueId, UserId) is unique — a removed-then-re-added user must reactivate their
    // existing row, not insert a second one (would violate the unique index against real Postgres).
    [Fact]
    public async Task AddLeagueUserMappingAsync_ReactivatesExistingInactiveRow_InsteadOfInserting()
    {
        var factory = new DbContextFactoryStub(nameof(AddLeagueUserMappingAsync_ReactivatesExistingInactiveRow_InsteadOfInserting));
        var seedDb = factory.CreateDbContext();
        var originalJoinDate = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "user-1", IsActive = false,
            RemovedAt = DateTimeOffset.UtcNow, DateCreated = originalJoinDate,
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.AddLeagueUserMappingAsync(new LeagueUserMapping { LeagueId = 1, UserId = "user-1" });

        var db = factory.CreateDbContext();
        var mappings = await db.LeagueUserMapping.Where(m => m.LeagueId == 1 && m.UserId == "user-1").ToListAsync();
        Assert.Single(mappings);
        Assert.True(mappings[0].IsActive);
        Assert.Null(mappings[0].RemovedAt);
        Assert.Equal(originalJoinDate, mappings[0].DateCreated); // original join date preserved, not clobbered
    }

    [Fact]
    public async Task GetLeagueUserMappingsAsync_ByLeagueId_ExcludesInactiveMembers()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueUserMappingsAsync_ByLeagueId_ExcludesInactiveMembers));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.Add(new LeagueInfo { Id = 1, LeagueName = "L", OwnerUserId = "active-user" });
        seedDb.Users.AddRange(
            new ApplicationUser { Id = "active-user", UserName = "active-user" },
            new ApplicationUser { Id = "removed-user", UserName = "removed-user" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "active-user" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "removed-user", IsActive = false, RemovedAt = DateTimeOffset.UtcNow });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var mappings = await repo.GetLeagueUserMappingsAsync(1);

        Assert.Single(mappings);
        Assert.Equal("active-user", mappings[0].UserId);
    }

    [Fact]
    public async Task GetLeagueUserMappingsAsync_ByUser_ExcludesInactiveMemberships()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueUserMappingsAsync_ByUser_ExcludesInactiveMemberships));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.AddRange(
            new LeagueInfo { Id = 1, LeagueName = "L1", OwnerUserId = "user-1" },
            new LeagueInfo { Id = 2, LeagueName = "L2", OwnerUserId = "user-1" });
        seedDb.Users.Add(new ApplicationUser { Id = "user-1", UserName = "user-1" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "user-1" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 2, UserId = "user-1", IsActive = false, RemovedAt = DateTimeOffset.UtcNow });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var mappings = await repo.GetLeagueUserMappingsAsync(new ApplicationUser { Id = "user-1" });

        Assert.Single(mappings);
        Assert.Equal(1, mappings[0].LeagueId);
    }

    [Fact]
    public async Task GetLeagueMemberCountAsync_ExcludesInactiveMembers()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_ExcludesInactiveMembers));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "active-user" });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "removed-user", IsActive = false, RemovedAt = DateTimeOffset.UtcNow });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1);

        Assert.Equal(1, count);
    }

    // ── Season-aware member count (admin cost dashboard, frizat-fug) ────────────
    // frizat: "cost owed for season Y" must count members whose membership WINDOW overlapped
    // season Y's date range — not just currently-active members — so a past season's cost isn't
    // silently zeroed out by members who have since left. Window = [DateCreated, RemovedAt ?? now).

    private static async Task SeedNflSeasonAsync(DbContextFactoryStub factory, int season, DateTime start, DateTime end)
    {
        var db = factory.CreateDbContext();
        db.NflSeasonWeekConfigs.Add(new NflSeasonWeekConfig {
            Season = season, WeekId = 1, WeekLabel = "Week 1",
            WeekStartDatetime = start, WeekEndDatetime = end,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetLeagueMemberCountAsync_SeasonAware_CountsMemberActiveDuringThatSeason_ExcludingLaterRemoval()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_SeasonAware_CountsMemberActiveDuringThatSeason_ExcludingLaterRemoval));
        await SeedNflSeasonAsync(factory, 2024, new DateTime(2024, 9, 1), new DateTime(2025, 2, 1));
        var seedDb = factory.CreateDbContext();
        // Joined before the 2024 season and removed after it ended — was present the whole season.
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "still-counted",
            DateCreated = new DateTimeOffset(2024, 8, 1, 0, 0, 0, TimeSpan.Zero),
            RemovedAt = new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero), IsActive = false,
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1, 2024, LeagueType.Nfl);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task GetLeagueMemberCountAsync_SeasonAware_ExcludesMemberWhoLeftEntirelyBeforeTheSeasonStarted()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_SeasonAware_ExcludesMemberWhoLeftEntirelyBeforeTheSeasonStarted));
        await SeedNflSeasonAsync(factory, 2024, new DateTime(2024, 9, 1), new DateTime(2025, 2, 1));
        var seedDb = factory.CreateDbContext();
        // Joined and left in 2023, well before the 2024 season window — must not count toward 2024.
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "left-before-season",
            DateCreated = new DateTimeOffset(2023, 8, 1, 0, 0, 0, TimeSpan.Zero),
            RemovedAt = new DateTimeOffset(2023, 12, 1, 0, 0, 0, TimeSpan.Zero), IsActive = false,
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1, 2024, LeagueType.Nfl);

        Assert.Equal(0, count);
    }

    // /code-review: GetSeasonDateRangeAsync's CFB branch computed the season end as
    // WeekEndDate.ToDateTime(TimeOnly.MinValue) — midnight at the *start* of the last calendar
    // day, not end-of-day. A member joining later that same day (a real day, still within the
    // season by any reasonable reading of WeekEndDate) was incorrectly excluded, inconsistent
    // with CfbCurrentSlateService's TimeOnly.MaxValue convention for the same "end of this date"
    // concept elsewhere in the codebase.
    [Fact]
    public async Task GetLeagueMemberCountAsync_SeasonAware_Cfb_CountsMemberWhoJoinedLaterOnTheSeasonsLastCalendarDay()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_SeasonAware_Cfb_CountsMemberWhoJoinedLaterOnTheSeasonsLastCalendarDay));
        var seedDb = factory.CreateDbContext();
        seedDb.CfbSeasonWeekConfigs.Add(new CfbSeasonWeekConfig {
            Season = 2024, IvLeagueWeekNumber = 1,
            WeekStartDate = new DateOnly(2024, 8, 20), WeekEndDate = new DateOnly(2025, 1, 15),
        });
        // Joined at 6pm UTC on the season's last calendar day — still that day, still in-season.
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "joined-late-on-last-day",
            DateCreated = new DateTimeOffset(2025, 1, 15, 18, 0, 0, TimeSpan.Zero),
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1, 2024, LeagueType.Cfb);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task GetLeagueMemberCountAsync_SeasonAware_ExcludesMemberWhoJoinedAfterTheSeasonEnded()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_SeasonAware_ExcludesMemberWhoJoinedAfterTheSeasonEnded));
        await SeedNflSeasonAsync(factory, 2024, new DateTime(2024, 9, 1), new DateTime(2025, 2, 1));
        var seedDb = factory.CreateDbContext();
        // Joined in the 2025 season, after the 2024 window ended — must not count toward 2024.
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "joined-next-season",
            DateCreated = new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero),
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1, 2024, LeagueType.Nfl);

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task GetLeagueMemberCountAsync_SeasonAware_CountsCurrentlyActiveMemberWhoJoinedMidSeason()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountAsync_SeasonAware_CountsCurrentlyActiveMemberWhoJoinedMidSeason));
        await SeedNflSeasonAsync(factory, 2024, new DateTime(2024, 9, 1), new DateTime(2025, 2, 1));
        var seedDb = factory.CreateDbContext();
        // Joined mid-2024-season and never left — still active today.
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "joined-mid-season",
            DateCreated = new DateTimeOffset(2024, 10, 1, 0, 0, 0, TimeSpan.Zero),
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var count = await repo.GetLeagueMemberCountAsync(1, 2024, LeagueType.Nfl);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task GetLeagueMemberCountsAsync_ReturnsCountsPerLeague_AcrossBothSports()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueMemberCountsAsync_ReturnsCountsPerLeague_AcrossBothSports));
        await SeedNflSeasonAsync(factory, 2024, new DateTime(2024, 9, 1), new DateTime(2025, 2, 1));
        var seedDb = factory.CreateDbContext();
        seedDb.CfbSeasonWeekConfigs.Add(new CfbSeasonWeekConfig {
            Season = 2024, IvLeagueWeekNumber = 1,
            WeekStartDate = new DateOnly(2024, 8, 20), WeekEndDate = new DateOnly(2025, 1, 15),
        });
        seedDb.LeagueInfo.AddRange(
            new LeagueInfo { Id = 1, LeagueName = "NFL League", OwnerUserId = "owner-1", LeagueType = LeagueType.Nfl },
            new LeagueInfo { Id = 2, LeagueName = "CFB League", OwnerUserId = "owner-2", LeagueType = LeagueType.Cfb });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 1, UserId = "nfl-member", DateCreated = new DateTimeOffset(2024, 9, 15, 0, 0, 0, TimeSpan.Zero),
        });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 2, UserId = "cfb-member-1", DateCreated = new DateTimeOffset(2024, 9, 1, 0, 0, 0, TimeSpan.Zero),
        });
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping {
            LeagueId = 2, UserId = "cfb-member-2", DateCreated = new DateTimeOffset(2024, 9, 1, 0, 0, 0, TimeSpan.Zero),
        });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var counts = await repo.GetLeagueMemberCountsAsync(2024);

        Assert.Equal(1, counts[1]);
        Assert.Equal(2, counts[2]);
    }

    [Fact]
    public async Task UserExistsInLeagueAsync_ReturnsFalse_ForInactiveMember()
    {
        var factory = new DbContextFactoryStub(nameof(UserExistsInLeagueAsync_ReturnsFalse_ForInactiveMember));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueUserMapping.Add(new LeagueUserMapping { LeagueId = 1, UserId = "removed-user", IsActive = false, RemovedAt = DateTimeOffset.UtcNow });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        var exists = await repo.UserExistsInLeagueAsync("removed-user", 1);

        Assert.False(exists);
    }

    // ── UpdatedAt audit column (frizat-b0t) ─────────────────────────────────────

    [Fact]
    public async Task LeagueInfo_UpdatedAt_IsNullImmediatelyAfterInsert()
    {
        var factory = new DbContextFactoryStub(nameof(LeagueInfo_UpdatedAt_IsNullImmediatelyAfterInsert));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.Add(new LeagueInfo { Id = 1, LeagueName = "L", OwnerUserId = "owner-1" });
        await seedDb.SaveChangesAsync();

        var db = factory.CreateDbContext();
        var league = await db.LeagueInfo.SingleAsync(l => l.Id == 1);
        Assert.Null(league.UpdatedAt);
    }

    [Fact]
    public async Task UpdateLeagueOwnerAsync_SetsUpdatedAt()
    {
        var factory = new DbContextFactoryStub(nameof(UpdateLeagueOwnerAsync_SetsUpdatedAt));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.Add(new LeagueInfo { Id = 1, LeagueName = "L", OwnerUserId = "owner-1" });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.UpdateLeagueOwnerAsync(1, "owner-2");

        var db = factory.CreateDbContext();
        var league = await db.LeagueInfo.SingleAsync(l => l.Id == 1);
        Assert.Equal("owner-2", league.OwnerUserId);
        Assert.NotNull(league.UpdatedAt);
    }

    [Fact]
    public async Task LeagueJuiceMapping_UpdatedAt_IsNullImmediatelyAfterInsert()
    {
        var factory = new DbContextFactoryStub(nameof(LeagueJuiceMapping_UpdatedAt_IsNullImmediatelyAfterInsert));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025 });
        await seedDb.SaveChangesAsync();

        var db = factory.CreateDbContext();
        var mapping = await db.LeagueJuiceMapping.SingleAsync(m => m.Id == 1);
        Assert.Null(mapping.UpdatedAt);
    }

    [Fact]
    public async Task UpdateLeagueJuiceMappingAsync_SetsUpdatedAt()
    {
        var factory = new DbContextFactoryStub(nameof(UpdateLeagueJuiceMappingAsync_SetsUpdatedAt));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025, Juice = 13 });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.UpdateLeagueJuiceMappingAsync(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025, Juice = 14 });

        var db = factory.CreateDbContext();
        var mapping = await db.LeagueJuiceMapping.SingleAsync(m => m.Id == 1);
        Assert.Equal(14, mapping.Juice);
        Assert.NotNull(mapping.UpdatedAt);
    }

    // StartWeek shipped (frizat-o3x) alongside Juice/JuiceDivisional/JuiceConference/WeeklyCost,
    // but this method never copied it onto the entity it actually saves — LeagueController.
    // UpdateLeagueJuice would return 204 (success) while the Start Week change silently reverted,
    // since this method re-fetches its own tracked entity from a fresh DbContext and only copies
    // specific properties across.
    [Fact]
    public async Task UpdateLeagueJuiceMappingAsync_PersistsStartWeek()
    {
        var factory = new DbContextFactoryStub(nameof(UpdateLeagueJuiceMappingAsync_PersistsStartWeek));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025, Juice = 13, StartWeek = 1 });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        await repo.UpdateLeagueJuiceMappingAsync(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025, Juice = 13, StartWeek = 3 });

        var db = factory.CreateDbContext();
        var mapping = await db.LeagueJuiceMapping.SingleAsync(m => m.Id == 1);
        Assert.Equal(3, mapping.StartWeek);
    }

    // /code-review: the controller's real call shape (LeagueController.UpdateLeagueJuice) always
    // passes a mapping fetched via GetLeagueJuiceMappingAsync, which .Include()s the League
    // navigation — so `mapping.League` is a populated, detached LeagueInfo snapshot from whenever
    // it was fetched. A blind db.LeagueJuiceMapping.Update(mapping) would make EF Core's
    // change-tracker walk that whole reachable graph and mark the stale League instance Modified
    // too, silently overwriting the real row's other columns (including its own UpdatedAt) with
    // the stale snapshot on save. This test mirrors that exact call shape and proves the league
    // row is untouched.
    [Fact]
    public async Task UpdateLeagueJuiceMappingAsync_DoesNotClobberTheParentLeagueInfoRow()
    {
        var factory = new DbContextFactoryStub(nameof(UpdateLeagueJuiceMappingAsync_DoesNotClobberTheParentLeagueInfoRow));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.Add(new LeagueInfo { Id = 1, LeagueName = "Original Name", OwnerUserId = "original-owner" });
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping { Id = 1, LeagueId = 1, Season = 2025, Juice = 13 });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);
        // Simulates GetLeagueJuiceMappingAsync's real .Include(League) shape: a stale, detached
        // League snapshot captured before a concurrent owner change lands.
        var staleMapping = new LeagueJuiceMapping {
            Id = 1, LeagueId = 1, Season = 2025, Juice = 13,
            League = new LeagueInfo { Id = 1, LeagueName = "Original Name", OwnerUserId = "original-owner" },
        };

        // A concurrent request changes the league's owner after the stale snapshot was captured.
        await repo.UpdateLeagueOwnerAsync(1, "new-owner");

        staleMapping.Juice = 14;
        await repo.UpdateLeagueJuiceMappingAsync(staleMapping);

        var db = factory.CreateDbContext();
        var league = await db.LeagueInfo.SingleAsync(l => l.Id == 1);
        Assert.Equal("new-owner", league.OwnerUserId); // not reverted by the stale snapshot
    }

    // ── LeagueExistsAsync ──────────────────────────────────────────────────────

    [Fact]
    public async Task LeagueExistsAsync_ByNameOnly_IsCaseInsensitive() {
        var factory = new DbContextFactoryStub(nameof(LeagueExistsAsync_ByNameOnly_IsCaseInsensitive));
        var seedDb = factory.CreateDbContext();
        seedDb.LeagueInfo.Add(new LeagueInfo { LeagueName = "Office League", OwnerUserId = "owner-1" });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);

        Assert.True(await repo.LeagueExistsAsync("office league"));
        Assert.True(await repo.LeagueExistsAsync("OFFICE LEAGUE"));
        Assert.False(await repo.LeagueExistsAsync("A Totally Different League"));
    }

    [Fact]
    public async Task LeagueExistsAsync_ByNameAndSeason_IsCaseInsensitive() {
        var factory = new DbContextFactoryStub(nameof(LeagueExistsAsync_ByNameAndSeason_IsCaseInsensitive));
        var seedDb = factory.CreateDbContext();
        var league = new LeagueInfo { LeagueName = "Office League", OwnerUserId = "owner-1" };
        seedDb.LeagueInfo.Add(league);
        await seedDb.SaveChangesAsync();
        seedDb.LeagueJuiceMapping.Add(new LeagueJuiceMapping { LeagueId = league.Id, Season = 2026, Juice = 13 });
        await seedDb.SaveChangesAsync();

        var repo = new LeagueRepository(factory);

        Assert.True(await repo.LeagueExistsAsync("office league", 2026));
        Assert.False(await repo.LeagueExistsAsync("office league", 2025));
    }

    // frizat-xbq: the commissioner count reads ONLY user ids (never a team), scoped to one league,
    // season and week, one entry per submitted pick.
    [Fact]
    public async Task GetNflPickUserIdsAsync_ReturnsOneUserIdPerPick_ScopedToLeagueSeasonAndWeek()
    {
        var factory = new DbContextFactoryStub(nameof(GetNflPickUserIdsAsync_ReturnsOneUserIdPerPick_ScopedToLeagueSeasonAndWeek));
        var repo = new LeagueRepository(factory);
        var db = factory.CreateDbContext();
        db.NflPicks.AddRange(
            new NflPicks { UserId = "u1", LeagueId = 1, Season = 2026, NflWeek = 2, Team = "BUF" },
            new NflPicks { UserId = "u1", LeagueId = 1, Season = 2026, NflWeek = 2, Team = "NYG" },
            new NflPicks { UserId = "u2", LeagueId = 1, Season = 2026, NflWeek = 2, Team = "KC" },
            new NflPicks { UserId = "u3", LeagueId = 2, Season = 2026, NflWeek = 2, Team = "DAL" },  // other league
            new NflPicks { UserId = "u4", LeagueId = 1, Season = 2026, NflWeek = 3, Team = "MIA" },  // other week
            new NflPicks { UserId = "u5", LeagueId = 1, Season = 2025, NflWeek = 2, Team = "SF" });  // other season
        await db.SaveChangesAsync();

        var ids = await repo.GetNflPickUserIdsAsync(1, 2026, 2);

        Assert.Equal(["u1", "u1", "u2"], ids.Order());
    }

    // Leaderboard perf: every member's picks for a whole season in one query, scoped to the league.
    [Fact]
    public async Task GetLeagueNflPicksForSeasonAsync_ReturnsEveryMembersPicks_ScopedToLeagueAndSeason()
    {
        var factory = new DbContextFactoryStub(nameof(GetLeagueNflPicksForSeasonAsync_ReturnsEveryMembersPicks_ScopedToLeagueAndSeason));
        var db = factory.CreateDbContext();
        db.NflPicks.AddRange(
            new NflPicks { UserId = "u1", LeagueId = 1, Season = 2026, NflWeek = 1, Team = "KC" },
            new NflPicks { UserId = "u2", LeagueId = 1, Season = 2026, NflWeek = 2, Team = "BUF" },
            new NflPicks { UserId = "u3", LeagueId = 2, Season = 2026, NflWeek = 1, Team = "DAL" }, // other league
            new NflPicks { UserId = "u1", LeagueId = 1, Season = 2025, NflWeek = 1, Team = "SF" });  // other season
        await db.SaveChangesAsync();
        var repo = new LeagueRepository(factory);

        var picks = await repo.GetLeagueNflPicksForSeasonAsync(1, 2026);

        Assert.Equal(["BUF", "KC"], picks.Select(p => p.Team).Order());
    }

    // LivePickTransitionService's entry point: a live score tick doesn't know in advance which
    // leagues care about a just-changed game, so this must span every league, not one.
    [Fact]
    public async Task GetNflPicksForTeamsAsync_ReturnsPicksOnThoseTeams_AcrossAllLeagues_ScopedToSeasonAndWeek()
    {
        var factory = new DbContextFactoryStub(nameof(GetNflPicksForTeamsAsync_ReturnsPicksOnThoseTeams_AcrossAllLeagues_ScopedToSeasonAndWeek));
        var db = factory.CreateDbContext();
        db.NflPicks.AddRange(
            new NflPicks { UserId = "u1", LeagueId = 1, Season = 2026, NflWeek = 5, Team = "KC" },
            new NflPicks { UserId = "u2", LeagueId = 2, Season = 2026, NflWeek = 5, Team = "BAL" }, // different league, same week
            new NflPicks { UserId = "u3", LeagueId = 1, Season = 2026, NflWeek = 5, Team = "DAL" }, // not one of the requested teams
            new NflPicks { UserId = "u4", LeagueId = 1, Season = 2026, NflWeek = 6, Team = "KC" },  // other week
            new NflPicks { UserId = "u5", LeagueId = 1, Season = 2025, NflWeek = 5, Team = "KC" });  // other season
        await db.SaveChangesAsync();
        var repo = new LeagueRepository(factory);

        var picks = await repo.GetNflPicksForTeamsAsync(2026, 5, ["KC", "BAL"]);

        Assert.Equal(["u1", "u2"], picks.Select(p => p.UserId).Order());
    }

    // Each sport's week gets its "spreads are up" push once, however often its spread job re-runs.
    [Fact]
    public async Task TryRecordSpreadsPostedNotificationAsync_RecordsEachSportsWeekOnce()
    {
        var repo = new LeagueRepository(new DbContextFactoryStub(nameof(TryRecordSpreadsPostedNotificationAsync_RecordsEachSportsWeekOnce)));

        Assert.True(await repo.TryRecordSpreadsPostedNotificationAsync(LeagueType.Nfl, 2026, 8));
        Assert.False(await repo.TryRecordSpreadsPostedNotificationAsync(LeagueType.Nfl, 2026, 8));
        Assert.True(await repo.TryRecordSpreadsPostedNotificationAsync(LeagueType.Cfb, 2026, 8));
        Assert.True(await repo.TryRecordSpreadsPostedNotificationAsync(LeagueType.Nfl, 2026, 9));
    }
}
