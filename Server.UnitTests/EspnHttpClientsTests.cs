using FourPlayWebApp.Server.Services;

namespace FourPlayWebApp.Server.UnitTests;

// The three ESPN HttpClients (NFL scoreboard, CFB scoreboard, odds) share one configuration, so a
// change ESPN forces on us is made once for both sports. 2026-12-02: ESPN's Akamai edge started
// answering site.api.espn.com with 403 for our server (Railway) whatever the User-Agent, while the
// twin host site.web.api.espn.com serves the same /apis/site/v2 JSON. The scoreboards read from it.
public class EspnHttpClientsTests {
    [Fact]
    public void Scoreboards_ReadFromSiteWebApi_OverHttps_WithTheSharedUserAgent() {
        using var client = new HttpClient();
        EspnHttpClients.ConfigureScoreboard(client);

        Assert.Equal(new Uri("https://site.web.api.espn.com"), client.BaseAddress);
        Assert.Equal("curl/8.14.1", client.DefaultRequestHeaders.UserAgent.ToString());
    }

    [Fact]
    public void Odds_ReadFromTheCoreApi_WithTheSameUserAgent() {
        using var client = new HttpClient();
        EspnHttpClients.ConfigureOdds(client);

        Assert.Equal(new Uri("https://sports.core.api.espn.com"), client.BaseAddress);
        Assert.Equal("curl/8.14.1", client.DefaultRequestHeaders.UserAgent.ToString());
    }
}
