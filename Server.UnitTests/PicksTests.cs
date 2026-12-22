using FourPlayWebApp.Server.Controllers;
using FourPlayWebApp.Server.Models.Data;
using FourPlayWebApp.Server.Models.Identity;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Data.Dtos;
using FourPlayWebApp.Shared.Models.Enum;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using System.Security.Claims;

namespace FourPlayWebApp.Server.UnitTests;

/// <summary>
/// Unit tests for LeagueController.AddPicks — specifically the per-game kickoff time guard
/// added as part of bead frizat-d6y (Lock Games By Individual Game Time).
/// </summary>
public class PicksTests
{
    private const int LeagueId = 1;
    private const int Season   = 2024;
    private const int Week     = 2;
    private const string UserId = "user-001";

    // ── Factories ─────────────────────────────────────────────────────────────

    private static UserManager<ApplicationUser> BuildUserManager()
    {
        return UserManagerStub.Create();
    }

    /// <summary>
    /// Builds a LeagueController with mocked dependencies.
    /// </summary>
    private static LeagueController BuildController(
        ILeagueRepository repo,
        ClaimsPrincipal? principal = null,
        IMemoryCache? cache = null)
    {
        var controller = LeagueControllerFactory.Build(
            repo,
            userManager: BuildUserManager(),
            memoryCache: cache);

        var httpContext = new DefaultHttpContext();
        if (principal is not null)
            httpContext.User = principal;

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
        return controller;
    }

    private static ClaimsPrincipal BuildPrincipal(string userId) =>
        TestPrincipalFactory.Build(userId);

    /// <summary>
    /// AddPicks's kickoff guard is now a pure NflSpreads.GameTime check (frizat-3nv) — one
    /// spread row for BUF vs MIA at the given kickoff, scoped to this file's Season/Week.
    /// </summary>
    private static List<NflSpreads> MakeSpreads(DateTimeOffset bufMiaKickoff) =>
        [ new NflSpreads { Season = Season, NflWeek = Week, HomeTeam = "BUF", AwayTeam = "MIA", GameTime = bufMiaKickoff } ];

    private static NflPickDto MakePick(string team) => new()
    {
        LeagueId = LeagueId,
        UserId   = UserId,
        Team     = team,
        Pick     = PickType.Spread,
        NflWeek  = Week,
        Season   = Season,
    };

    private static NflWeeks MakeNflWeek() => new()
    {
        Id      = 1,
        NflWeek = Week,
        Season  = Season,
    };

    /// <summary>
    /// Stubs the control-table "current week" resolver AddPicks now checks against.
    /// Defaults to matching this file's Week/Season constants so every pre-existing test
    /// (all of which submit picks "for the current week") keeps passing unchanged.
    /// </summary>
    private static INflCurrentWeekService BuildCurrentWeekService(int week = Week, int season = Season, int requiredPicks = 4)
    {
        var svc = Substitute.For<INflCurrentWeekService>();
        svc.GetCurrentWeekAsync().Returns(new NflWeekInfo(week, season, false, "Week", ScoringFormat.Standard, DateTime.UtcNow.AddDays(-1), requiredPicks));
        return svc;
    }

    // ── Tests ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddPicks_WhenGameKickoffHasPassed_ReturnsBadRequest()
    {
        // Arrange — kickoff was 2 hours ago
        var pastKickoff = DateTimeOffset.UtcNow.AddHours(-2);

        var repo = BuildAddPicksRepo();
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(pastKickoff));

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("BUF") };

        // Act
        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        // Assert — server must reject the pick because kickoff has already passed
        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("kicked off", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AddPicks_WhenGameKickoffIsInFuture_ReturnsOk()
    {
        // Arrange — kickoff is 2 hours from now
        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("BUF") };

        // Act
        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        // Assert — pick accepted, returns 1
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, ok.Value);
    }

    // One pick per tap, and Over/Under is always sent under the home team — so the second bet on a
    // game has the same Team as the first. Matching on Team alone answered 200 and saved nothing.
    [Theory]
    [InlineData(PickType.Spread, PickType.Over)]
    [InlineData(PickType.Over, PickType.Under)]
    [InlineData(PickType.Over, PickType.Spread)]
    public async Task AddPicks_ASecondBetTypeOnTheSameTeam_IsSaved(PickType alreadyPicked, PickType added)
    {
        var repo = BuildAddPicksRepo(new NflPicks { Team = "BUF", Pick = alreadyPicked, UserId = UserId, LeagueId = LeagueId, Season = Season, NflWeek = Week });
        var controller = BuildController(repo, BuildPrincipal(UserId));
        var pick = MakePick("BUF");
        pick.Pick = added;

        var result = await controller.AddPicks([pick], BuildCurrentWeekService());

        Assert.Equal(1, Assert.IsType<OkObjectResult>(result.Result).Value);
        await repo.Received(1).TryAddNflPicksAsync(
            Arg.Is<IEnumerable<NflPicks>>(p => p.Single().Team == "BUF" && p.Single().Pick == added),
            UserId, LeagueId, Season, Week, 4);
    }

    [Fact]
    public async Task AddPicks_TheSamePickTwiceInOneRequest_IsSavedOnce()
    {
        var repo = BuildAddPicksRepo();
        var controller = BuildController(repo, BuildPrincipal(UserId));

        var result = await controller.AddPicks([MakePick("BUF"), MakePick("BUF")], BuildCurrentWeekService());

        Assert.Equal(1, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    private static ILeagueRepository BuildAddPicksRepo(params NflPicks[] existing)
    {
        var repo = Substitute.For<ILeagueRepository>();
        repo.GetNflWeeksAsync(Season).Returns([MakeNflWeek()]);
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(DateTimeOffset.UtcNow.AddHours(2)));
        repo.GetUserNflPicksAsync(UserId, LeagueId, Season, Week).Returns([.. existing]);
        repo.TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(true);
        return repo;
    }

    [Fact]
    public async Task AddPicks_TeamNameCollisionInDifferentWeekSeason_DoesNotFalselyReject()
    {
        // Regression (historical, when this guard read a shared live ESPN cache): a pick's team
        // could get wrongly rejected because an UNRELATED week/season's cached event happened to
        // involve the same team abbreviation. The guard now fetches NflSpreads scoped to the
        // pick's own (Season, NflWeek) — Season/Week 2024/2 having an already-kicked-off BUF
        // game is structurally irrelevant to a 2023/Week 5 pick, since that query is never made.
        const int historicalSeason = 2023;
        const int historicalWeek = 5;

        var repo = Substitute.For<ILeagueRepository>();
        repo.GetNflWeeksAsync(historicalSeason).Returns([new NflWeeks { Id = 99, NflWeek = historicalWeek, Season = historicalSeason }]);
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetUserNflPicksAsync(UserId, LeagueId, historicalSeason, historicalWeek).Returns([]);
        repo.TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(true);
        // BUF's own spread, scoped to (historicalSeason, historicalWeek), not yet kicked off —
        // needed now that a pick's team must have a real matching spread row to be accepted.
        repo.GetNflSpreadsAsync(historicalSeason, historicalWeek).Returns(
            [new NflSpreads { Season = historicalSeason, NflWeek = historicalWeek, HomeTeam = "BUF", AwayTeam = "MIA", GameTime = DateTimeOffset.UtcNow.AddHours(2) }]);
        // An UNRELATED week/season having an already-kicked-off BUF game must never be consulted.
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(DateTimeOffset.UtcNow.AddHours(-2)));

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { new NflPickDto {
            LeagueId = LeagueId, UserId = UserId, Team = "BUF", Pick = PickType.Spread,
            NflWeek = historicalWeek, Season = historicalSeason,
        } };

        var result = await controller.AddPicks(picks, BuildCurrentWeekService(historicalWeek, historicalSeason));

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, ok.Value);
        await repo.DidNotReceive().GetNflSpreadsAsync(Season, Week);
    }

    [Fact]
    public async Task AddPicks_WhenNoSpreadsExistForTheWeek_ReturnsBadRequest()
    {
        // frizat-z3a follow-up: the Picks page never shows a game before its spread has posted,
        // so a pick for a week with literally no spreads at all can only be bad/forged input —
        // must be rejected, not silently accepted (was fail-open before this fix).
        var repo = BuildAddPicksRepo();
        repo.GetNflSpreadsAsync(Season, Week).Returns((List<NflSpreads>?)null);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("BUF") };

        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("no spread", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    [Fact]
    public async Task AddPicks_WhenPickedTeamHasNoMatchingSpreadRow_ReturnsBadRequest()
    {
        // Real spreads exist for this week (BUF vs MIA), just not for the picked team — same
        // rejection as the all-empty case above, just with other legitimate games present.
        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("GHOST") };

        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("no spread", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    // frizat-u66: defense in depth backing the frontend gate — a league that has excluded this
    // week via StartWeek must reject a pick submission for it even if attempted directly,
    // regardless of whether the per-game kickoff guard above would otherwise have allowed it.
    [Fact]
    public async Task AddPicks_WhenWeekIsBeforeLeagueStartWeek_ReturnsBadRequest()
    {
        var repo = BuildAddPicksRepo();
        repo.GetLeagueJuiceMappingAsync(LeagueId, Season).Returns(
            new LeagueJuiceMapping { LeagueId = LeagueId, Season = Season, StartWeek = Week + 1 });

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("BUF") };

        // BuildCurrentWeekService defaults to this file's Week/Season, so this pick is otherwise
        // "for the current week" — StartWeek must reject it independently of that guard.
        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("start", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    [Fact]
    public async Task AddPicks_WhenNoLeagueJuiceMappingExists_AllowsPicks()
    {
        // Fail-open: no mapping means no configured restriction, matching StartWeek's own
        // property default (1) — must not newly break every league that predates this feature.
        var repo = BuildAddPicksRepo();
        repo.GetLeagueJuiceMappingAsync(LeagueId, Season).Returns((LeagueJuiceMapping?)null);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var picks = new[] { MakePick("BUF") };

        var result = await controller.AddPicks(picks, BuildCurrentWeekService());

        Assert.IsType<OkObjectResult>(result.Result);
    }

    /// <summary>
    /// frizat-8n3: AddPicks must use the authenticated user's ID from the JWT claim,
    /// not the UserId in the request DTO. Without the fix, a user can submit picks on
    /// behalf of another user by setting UserId in the JSON body.
    /// </summary>
    [Fact]
    public async Task AddPicks_UsesJwtClaimUserId_NotDtoUserId()
    {
        // Arrange — JWT says "jwt-user-id", but DTO has "attacker-user-id"
        const string jwtUserId = "jwt-user-id";
        const string attackerUserId = "attacker-user-id";

        var repo = Substitute.For<ILeagueRepository>();
        repo.GetNflWeeksAsync(Season).Returns([MakeNflWeek()]);
        repo.UserExistsInLeagueAsync(jwtUserId, LeagueId).Returns(true);
        // After the fix the controller will use jwtUserId; set up mock for that userId
        repo.GetUserNflPicksAsync(jwtUserId, LeagueId, Season, Week).Returns([]);
        repo.TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(DateTimeOffset.UtcNow.AddHours(2)));

        var principal = BuildPrincipal(jwtUserId);
        var controller = BuildController(repo, principal);

        // Pick DTO has attacker's userId
        var pick = new NflPickDto
        {
            LeagueId = LeagueId,
            UserId   = attackerUserId,
            Team     = "BUF",
            Pick     = PickType.Spread,
            NflWeek  = Week,
            Season   = Season,
        };

        // Act
        var result = await controller.AddPicks([pick], BuildCurrentWeekService());

        // Assert — picks saved must use the JWT claim userId, not the DTO value
        await repo.Received(1).TryAddNflPicksAsync(
            Arg.Is<IEnumerable<NflPicks>>(picks =>
                picks.All(p => p.UserId == jwtUserId)),
            jwtUserId, LeagueId, Season, Week, Arg.Any<int>());
    }

    /// <summary>
    /// frizat-8n3: After AddPicks writes successfully, the picks cache for that
    /// league/season/week must be invalidated so the next read reflects the new picks.
    /// </summary>
    [Fact]
    public async Task AddPicks_AfterSuccessfulWrite_InvalidatesPicksCache()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var cacheKey = $"picks_{LeagueId}_{Season}_{Week}";

        // Prime the cache with a stale list
        cache.Set(cacheKey, new List<NflPickDto> { new() { Team = "STALE" } });
        Assert.True(cache.TryGetValue(cacheKey, out _), "Cache must be primed before AddPicks");

        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId), cache);

        await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService());

        // Cache entry must be removed so subsequent reads reload from DB
        Assert.False(cache.TryGetValue(cacheKey, out _), "Cache must be cleared after AddPicks");
    }

    /// <summary>
    /// frizat-8n3: AddPicks must return 403 when the authenticated user is not a member
    /// of the league they are submitting picks for (IDOR prevention).
    /// </summary>
    [Fact]
    public async Task AddPicks_ReturnsForbid_WhenUserNotInLeague()
    {
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(false);

        var controller = BuildController(repo, BuildPrincipal(UserId));

        // Membership is checked before the current-week guard, so this never touches
        // currentWeekService — an unconfigured substitute is enough to satisfy the signature.
        var result = await controller.AddPicks([MakePick("BUF")], Substitute.For<INflCurrentWeekService>());

        Assert.IsType<ForbidResult>(result.Result);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    /// <summary>
    /// frizat-8n3: AddPicks must not insert duplicate picks when the same pick already
    /// exists — Except() on entity objects uses reference equality and always fails,
    /// so we now deduplicate by (Team, NflWeek, Season, LeagueId) key.
    /// </summary>
    [Fact]
    public async Task AddPicks_DeduplicatesByKey_NotReferenceEquality()
    {
        var existingPick = new NflPicks
        {
            LeagueId = LeagueId, UserId = UserId, Team = "BUF",
            Pick = PickType.Spread, NflWeek = Week, Season = Season,
        };

        var repo = BuildAddPicksRepo(existingPick);

        var controller = BuildController(repo, BuildPrincipal(UserId));

        // Submit the same pick that already exists
        var result = await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService());

        // Must be OK (not a bad request) but no new picks inserted
        Assert.IsType<OkObjectResult>(result.Result);
        await repo.Received(1).TryAddNflPicksAsync(
            Arg.Is<IEnumerable<NflPicks>>(picks => !picks.Any()),
            UserId, LeagueId, Season, Week, Arg.Any<int>());
    }

    // ── AddPicks — current-week-only guard (frizat-8y4: nothing previously stopped a pick
    // being submitted for a week whose spread hasn't even released yet — the per-game
    // kickoff guard above never fires for a future game, since its kickoff hasn't passed) ──

    [Fact]
    public async Task AddPicks_WhenWeekIsNotTheCurrentWeek_ReturnsBadRequest()
    {
        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId));
        // Pick targets Week 2, but the control table says Week 3 is the current one.
        var result = await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService(week: Week + 1));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("current", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    [Fact]
    public async Task AddPicks_WhenSeasonIsNotTheCurrentSeason_ReturnsBadRequest()
    {
        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService(season: Season + 1));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("current", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    // ── GetLeaguePicks — pick reveal gate ─────────────────────────────────────

    private const string OtherUserId = "other-user-002";

    // Reveal runs off the week's own stored kickoffs (NflSpreads.GameTime) — the same rule, and the
    // same code (PickSubmission.VisibleTo), as CFB's GetAllPicks. It used to read ESPN's live board,
    // which showed everyone's picks early when ESPN was down, and hid a finished week's picks while
    // the same team was waiting to play its next game.
    private static NflPicks MakeNflPick(string userId, string team) => new()
    {
        LeagueId = LeagueId, UserId = userId, Team = team,
        Pick = PickType.Spread, NflWeek = Week, Season = Season,
        User = new ApplicationUser { UserName = userId }
    };

    private static ILeagueRepository BuildRepoWithPicks(DateTimeOffset bufMiaKickoff, params NflPicks[] picks)
    {
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetNflPicksAsync(LeagueId, Season, Week).Returns([.. picks]);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(bufMiaKickoff));
        return repo;
    }

    private static async Task<List<NflPickDto>> GetLeaguePicks(ILeagueRepository repo, ClaimsPrincipal? principal = null)
    {
        var result = await BuildController(repo, principal ?? BuildPrincipal(UserId)).GetLeaguePicks(LeagueId, Season, Week);
        return Assert.IsAssignableFrom<IEnumerable<NflPickDto>>(Assert.IsType<OkObjectResult>(result.Result).Value).ToList();
    }

    [Fact]
    public async Task GetLeaguePicks_BeforeKickoff_ShowsOnlyTheCallersOwn()
    {
        var kickoff = DateTimeOffset.UtcNow.AddHours(2);
        var repo = BuildRepoWithPicks(kickoff, MakeNflPick(UserId, "BUF"), MakeNflPick(OtherUserId, "MIA"));

        Assert.Equal(UserId, Assert.Single(await GetLeaguePicks(repo)).UserId);
    }

    [Fact]
    public async Task GetLeaguePicks_AfterKickoff_ShowsEveryones()
    {
        var kickoff = DateTimeOffset.UtcNow.AddMinutes(-30);
        var repo = BuildRepoWithPicks(kickoff, MakeNflPick(UserId, "BUF"), MakeNflPick(OtherUserId, "MIA"));

        Assert.Equal(2, (await GetLeaguePicks(repo)).Count);
    }

    [Fact]
    public async Task GetLeaguePicks_AdminSeesAllPicksBeforeKickoff()
    {
        var kickoff = DateTimeOffset.UtcNow.AddHours(2);
        var repo = BuildRepoWithPicks(kickoff, MakeNflPick(UserId, "BUF"), MakeNflPick(OtherUserId, "MIA"));
        repo.UserExistsInLeagueAsync(Arg.Any<string>(), LeagueId).Returns(false); // admin isn't a member
        var admin = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "admin-001"), new Claim(ClaimTypes.Role, "Administrator")], "Test"));

        Assert.Equal(2, (await GetLeaguePicks(repo, admin)).Count);
    }

    // ── AddPicks — cap enforcement now delegates to the atomic TryAddNflPicksAsync guard ──────

    /// <summary>
    /// TryAddNflPicksAsync is the authoritative cap check (atomic, advisory-lock-held — see
    /// PickConcurrencyGuard); this test just confirms the controller surfaces its "no room" result
    /// as a 400, exactly as the old inline count check did. The real concurrency guarantee itself
    /// can only be proven against real Postgres (Testcontainers) — see PickConcurrencyTests.
    /// </summary>
    [Fact]
    public async Task AddPicks_WhenTryAddNflPicksAsyncReportsNoRoom_ReturnsBadRequest()
    {
        var repo = BuildAddPicksRepo();
        repo.TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), UserId, LeagueId, Season, Week, Arg.Any<int>())
            .Returns(false);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("Too many picks", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// frizat-d47: the cap is the control-table row's RequiredPicks, not a rule keyed on the week
    /// number — change the row and the cap follows (week 2 here, which the old rule fixed at 4).
    /// </summary>
    [Fact]
    public async Task AddPicks_CapsAtTheCurrentWeekRowsRequiredPicks()
    {
        var repo = BuildAddPicksRepo();

        var controller = BuildController(repo, BuildPrincipal(UserId));
        await controller.AddPicks([MakePick("BUF")], BuildCurrentWeekService(requiredPicks: 2));

        await repo.Received(1).TryAddNflPicksAsync(Arg.Any<IEnumerable<NflPicks>>(), UserId, LeagueId, Season, Week, 2);
    }

    // ── RemoveMyPick — self-service pick removal ───────────────────────────────────────────────

    [Fact]
    public async Task RemoveMyPick_WhenGameHasNotKickedOff_RemovesPickAndReturnsNoContent()
    {
        var futureKickoff = DateTimeOffset.UtcNow.AddHours(2);
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(futureKickoff));
        repo.TryRemoveNflPickAsync(UserId, LeagueId, Season, Week, "BUF", PickType.Spread).Returns(true);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.RemoveMyPick(MakePick("BUF"));

        Assert.IsType<NoContentResult>(result);
        await repo.Received(1).TryRemoveNflPickAsync(UserId, LeagueId, Season, Week, "BUF", PickType.Spread);
    }

    [Fact]
    public async Task RemoveMyPick_WhenGameHasKickedOff_ReturnsBadRequest_AndNeverCallsRemove()
    {
        var pastKickoff = DateTimeOffset.UtcNow.AddHours(-2);
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(pastKickoff));

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.RemoveMyPick(MakePick("BUF"));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("kicked off", badRequest.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        await repo.DidNotReceive().TryRemoveNflPickAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<PickType>());
    }

    /// <summary>
    /// A user can never remove a pick they don't own: the repository lookup inside
    /// TryRemoveNflPickAsync is always scoped to the authenticated caller's own userId (never the
    /// DTO's), so a spoofed DTO simply finds nothing to remove. This test locks in that the
    /// controller passes the JWT claim id, not any value from the request body.
    /// </summary>
    [Fact]
    public async Task RemoveMyPick_UsesJwtClaimUserId_NotDtoUserId()
    {
        const string jwtUserId = "jwt-user-id";
        const string attackerUserId = "attacker-user-id";
        var futureKickoff = DateTimeOffset.UtcNow.AddHours(2);

        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(jwtUserId, LeagueId).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(futureKickoff));

        var dto = new NflPickDto {
            LeagueId = LeagueId, UserId = attackerUserId, Team = "BUF",
            Pick = PickType.Spread, NflWeek = Week, Season = Season,
        };

        var controller = BuildController(repo, BuildPrincipal(jwtUserId));
        await controller.RemoveMyPick(dto);

        await repo.Received(1).TryRemoveNflPickAsync(jwtUserId, LeagueId, Season, Week, "BUF", PickType.Spread);
    }

    /// <summary>
    /// Idempotent: removing a pick that's already gone (double-fire, retried request) is a
    /// no-op success, not an error — TryRemoveNflPickAsync returning false just means "nothing to
    /// remove," which the endpoint still reports as 204.
    /// </summary>
    [Fact]
    public async Task RemoveMyPick_WhenPickAlreadyRemoved_StillReturnsNoContent()
    {
        var futureKickoff = DateTimeOffset.UtcNow.AddHours(2);
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(true);
        repo.GetNflSpreadsAsync(Season, Week).Returns(MakeSpreads(futureKickoff));
        repo.TryRemoveNflPickAsync(UserId, LeagueId, Season, Week, "BUF", PickType.Spread).Returns(false);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.RemoveMyPick(MakePick("BUF"));

        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task RemoveMyPick_ReturnsForbid_WhenUserNotInLeague()
    {
        var repo = Substitute.For<ILeagueRepository>();
        repo.UserExistsInLeagueAsync(UserId, LeagueId).Returns(false);

        var controller = BuildController(repo, BuildPrincipal(UserId));
        var result = await controller.RemoveMyPick(MakePick("BUF"));

        Assert.IsType<ForbidResult>(result);
        await repo.DidNotReceive().TryRemoveNflPickAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<PickType>());
    }
}
