using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using FourPlayWebApp.Shared.Helpers.Extensions;
using FourPlayWebApp.Shared.Models;
using FourPlayWebApp.Shared.Models.Enum;
using Xunit;

namespace FourPlayWebApp.Server.UnitTests;

// frizat-fcx.2: every sport-specific fact lives in one place (Sports), and every per-sport lookup
// covers every LeagueType. These run over every enum value, so adding a sport (CBB) turns them red
// at each spot that still needs it, instead of the new sport silently being treated as NFL.
public class SportsTests {
    public static TheoryData<LeagueType> EverySport => new(Enum.GetValues<LeagueType>());

    [Theory]
    [MemberData(nameof(EverySport))]
    public void EverySport_HasExactlyOneDefinition(LeagueType sport) {
        Assert.Equal(sport, Sports.Of(sport).Sport);
        Assert.Single(Sports.All, d => d.Sport == sport);
    }

    [Theory]
    [MemberData(nameof(EverySport))]
    public void EverySport_HasItsOwnScoresJob(LeagueType sport) {
        var others = Enum.GetValues<LeagueType>().Where(s => s != sport).Select(ScoresJobs.For);
        Assert.DoesNotContain(ScoresJobs.For(sport), others);
    }

    [Theory]
    [MemberData(nameof(EverySport))]
    public void EverySport_KeepsItsOwnLiveSnapshot(LeagueType sport) {
        var store = new LiveScoreSnapshotStore();
        var mine = new EspnScores();
        foreach (var other in Enum.GetValues<LeagueType>().Where(s => s != sport)) store.Exchange(other, new EspnScores());

        Assert.Null(store.Exchange(sport, mine));
        Assert.Same(mine, store.Exchange(sport, new EspnScores()));
    }

    [Theory]
    [MemberData(nameof(EverySport))]
    public void EverySport_HasALiveScoresSource(LeagueType sport) {
        var sources = new LiveScoresSources(NSubstitute.Substitute.For<IEspnCacheService>(), NSubstitute.Substitute.For<ICfbCacheService>());
        Assert.NotNull(sources.For(sport));
        Assert.Single(sources.All, s => s.Sport == sport);
    }

    [Theory]
    [MemberData(nameof(EverySport))]
    public void EverySport_HasLivePicks(LeagueType sport) => Assert.NotNull(LivePicks().For(sport));

    // Each sport gets its own source, not merely some source.
    [Fact]
    public void EachSport_GetsItsOwnLiveCacheAndPicks() {
        var nflCache = NSubstitute.Substitute.For<IEspnCacheService>();
        var cfbCache = NSubstitute.Substitute.For<ICfbCacheService>();
        var sources = new LiveScoresSources(nflCache, cfbCache);
        Assert.Same(nflCache, sources.For(LeagueType.Nfl));
        Assert.Same(cfbCache, sources.For(LeagueType.Cfb));

        var picks = LivePicks();
        Assert.IsType<NflLivePicks>(picks.For(LeagueType.Nfl));
        Assert.IsType<CfbLivePicks>(picks.For(LeagueType.Cfb));
    }

    private static SportLivePicks LivePicks() => new(
        new NflLivePicks(NSubstitute.Substitute.For<INflCurrentWeekService>(), NSubstitute.Substitute.For<ILeagueRepository>()),
        new CfbLivePicks(NSubstitute.Substitute.For<ICfbCurrentSlateService>(), NSubstitute.Substitute.For<ICfbPicksRepository>(), NSubstitute.Substitute.For<ICfbRepository>()));

    [Theory]
    [InlineData(LeagueType.Nfl, "NFL")]
    [InlineData(LeagueType.Cfb, "CFB")]
    public void Label(LeagueType sport, string expected) => Assert.Equal(expected, sport.Label());

    [Theory]
    [InlineData(LeagueType.Nfl, 200, 20)]
    [InlineData(LeagueType.Cfb, 100, 10)]
    public void LeagueCost(LeagueType sport, int baseCost, int perHead) =>
        Assert.Equal((baseCost, perHead), Sports.Of(sport).LeagueCost);

    [Theory]
    [InlineData("ivleague.xyz", LeagueType.Nfl)]
    [InlineData("dev.ivleague.xyz", LeagueType.Nfl)]
    [InlineData("localhost", LeagueType.Nfl)]
    [InlineData("cfb.ivleague.xyz", LeagueType.Cfb)]
    [InlineData("cfb.dev.ivleague.xyz", LeagueType.Cfb)]
    [InlineData("CFB.localhost", LeagueType.Cfb)]
    // A host that merely contains a sport's name isn't that sport's subdomain.
    [InlineData("cfbfan.example.com", LeagueType.Nfl)]
    public void FromHost(string host, LeagueType expected) => Assert.Equal(expected, Sports.FromHost(host));
}
