using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Models.Data;
using FourPlayWebApp.Shared.Models.Enum;

namespace FourPlayWebApp.Server.Services;

/// <param name="Season">Season year.</param>
/// <param name="Id">The value FK-scoped repository calls key on — NflSeasonWeekConfig.WeekId for
/// NFL, the CfbSeasonWeekConfigs row id for CFB.</param>
/// <param name="RequiredPicks">The period's control-table pick count (frizat-d47), which picks
/// its tease tier (JuiceTiers.For).</param>
public readonly record struct LivePeriod(int Season, int Id, int RequiredPicks);

/// <summary>One live pick: whose, in which league, and the bet.</summary>
public sealed record LivePick(int PickId, string UserId, int LeagueId, PickRow Pick);

/// <summary>
/// frizat-fcx.2: what LivePickTransitionService needs from one sport — its current period, the
/// picks on some teams, and the period's spreads. One implementation per sport; the shared
/// transition logic never branches on sport.
/// </summary>
public interface ISportLivePicks {
    Task<LivePeriod?> ResolvePeriodAsync();
    Task<IReadOnlyList<LivePick>> GetPicksForTeamsAsync(LivePeriod period, IReadOnlyCollection<string> teams);
    Task<IReadOnlyList<IOddsRow>> GetSpreadsAsync(LivePeriod period);
}

public sealed class NflLivePicks(INflCurrentWeekService currentWeek, ILeagueRepository leagueRepository) : ISportLivePicks {
    public async Task<LivePeriod?> ResolvePeriodAsync() {
        var week = await currentWeek.GetCurrentWeekAsync();
        return new LivePeriod(week.Season, week.WeekId, week.RequiredPicks);
    }

    public async Task<IReadOnlyList<LivePick>> GetPicksForTeamsAsync(LivePeriod period, IReadOnlyCollection<string> teams) =>
        (await leagueRepository.GetNflPicksForTeamsAsync(period.Season, period.Id, teams))
            .Select(p => new LivePick(p.Id, p.UserId, p.LeagueId, new PickRow(p.Team, p.Pick))).ToList();

    public async Task<IReadOnlyList<IOddsRow>> GetSpreadsAsync(LivePeriod period) =>
        (await leagueRepository.GetNflSpreadsAsync(period.Season, period.Id) ?? []).Cast<IOddsRow>().ToList();
}

public sealed class CfbLivePicks(ICfbCurrentSlateService currentSlate, ICfbPicksRepository picksRepository, ICfbRepository cfbRepository) : ISportLivePicks {
    public async Task<LivePeriod?> ResolvePeriodAsync() {
        var slate = await currentSlate.GetCurrentSlateAsync();
        return slate is null ? null : new LivePeriod(slate.Season, slate.Id, slate.RequiredPicks);
    }

    public async Task<IReadOnlyList<LivePick>> GetPicksForTeamsAsync(LivePeriod period, IReadOnlyCollection<string> teams) =>
        (await picksRepository.GetCfbPicksForTeamsAsync(period.Season, period.Id, teams))
            .Select(p => new LivePick(p.Id, p.UserId, p.LeagueId, new PickRow(p.Team, p.PickType))).ToList();

    public async Task<IReadOnlyList<IOddsRow>> GetSpreadsAsync(LivePeriod period) =>
        (await cfbRepository.GetLeagueEligibleSpreadsForSeasonAsync(period.Season))
            .Where(s => s.CfbSlateId == period.Id).Cast<IOddsRow>().ToList();
}

/// <summary>Which ISportLivePicks serves each sport. For throws for a sport without one.</summary>
public sealed class SportLivePicks(NflLivePicks nfl, CfbLivePicks cfb) {
    private readonly IReadOnlyDictionary<LeagueType, ISportLivePicks> _bySport = new Dictionary<LeagueType, ISportLivePicks> {
        [LeagueType.Nfl] = nfl,
        [LeagueType.Cfb] = cfb,
    };

    public ISportLivePicks For(LeagueType sport) =>
        _bySport.TryGetValue(sport, out var picks) ? picks
            : throw new ArgumentOutOfRangeException(nameof(sport), sport, "No live picks source for this sport");
}
