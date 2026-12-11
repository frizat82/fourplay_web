using System.Text.Json;
using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services;

/// <summary>
/// frizat-fcx.4: one ESPN scoreboard GET, shared by the CFB and CBB API services: through the day
/// cache (EspnDayCache), a failed response reported to the caller's failure scope (so a 403 reads
/// as "ESPN refused us") and logged, the body parsed with ESPN's wire-value converters. (NFL's
/// EspnApiService has its own: it throws on failure and strips the Pro Bowl.)
/// </summary>
internal sealed class EspnScoreboardReader(HttpClient httpClient, ILogger logger, EspnDayCache? dayCache, string name) {
    // Must deserialize with EspnApiServiceJsonConverter.Settings — its converters handle ESPN's
    // wire values (e.g. "away" for HomeAway, "STATUS_IN_PROGRESS" for TypeName) that don't match
    // PascalCase enum member names under default System.Text.Json enum parsing (see
    // EspnContractTests + EspnJsonConverterTests, frizat-703.5).
    private static readonly JsonSerializerOptions Options = EspnApiServiceJsonConverter.Settings;

    public Task<EspnScores?> GetAsync(string url) => dayCache.GetOrFetchDayAsync(url, () => FetchAndParseAsync(url));

    private async Task<EspnScores?> FetchAndParseAsync(string url) {
        try {
            var response = await httpClient.GetAsync(url);
            if (!response.IsSuccessStatusCode) {
                EspnDayCache.ReportStatus(response.StatusCode);
                logger.LogError("{Service}: Error {ReasonPhrase} fetching {Url}", name, response.ReasonPhrase, url);
                return null;
            }
            return JsonSerializer.Deserialize<EspnScores>(await response.Content.ReadAsStringAsync(), Options);
        } catch (HttpRequestException e) {
            logger.LogError(e, "{Service}: HTTP request error fetching {Url}", name, url);
            return null;
        }
    }
}
