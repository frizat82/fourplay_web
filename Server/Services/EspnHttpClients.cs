namespace FourPlayWebApp.Server.Services;

/// <summary>
/// The one configuration of every ESPN HttpClient: NFL and CFB scoreboards (EspnApiService,
/// CfbApiService) and the odds API (EspnCoreOddsService). Used by Program.cs's registrations and
/// by EspnContractTests, so the contract tests hit exactly the hosts production does. ESPN's
/// endpoints are unofficial and its edge (Akamai) changes what it lets through without notice: see
/// the history in Program.cs's "Odds and Scores" region before changing anything here.
/// </summary>
public static class EspnHttpClients {
    /// <summary>
    /// The scoreboards' host. Same /apis/site/v2 JSON as site.api.espn.com, which has refused our
    /// server with 403 since 2026-12-02 whatever the User-Agent.
    /// </summary>
    public const string ScoreboardHost = "https://site.web.api.espn.com";
    public const string OddsHost = "https://sports.core.api.espn.com";
    /// <summary>A default HTTP-library signature: no User-Agent, or a branded one, was refused (2026-08-05).</summary>
    public const string UserAgent = "curl/8.14.1";

    public static void ConfigureScoreboard(HttpClient client) => Configure(client, ScoreboardHost);
    public static void ConfigureOdds(HttpClient client) => Configure(client, OddsHost);

    private static void Configure(HttpClient client, string host) {
        client.BaseAddress = new Uri(host);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }
}
