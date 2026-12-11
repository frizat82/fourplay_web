// ESPNCoreOddsService.cs

using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Shared.Models;
using Serilog;
using System.Text.Json;

namespace FourPlayWebApp.Server.Services;

public class EspnCoreOddsService(HttpClient httpClient) : IEspnCoreOddsService {
    private readonly JsonSerializerOptions _options = new() {PropertyNameCaseInsensitive = true};

    // One sport's odds league path on ESPN's core API; every per-sport method below goes through Get.
    private const string Nfl = "football/leagues/nfl";
    private const string Cfb = "football/leagues/college-football";
    private const string Cbb = "basketball/leagues/mens-college-basketball";

    public Task<EspnCoreOddsApiResponse?> GetEventsWithOddsAsync(int eventId) => Get<EspnCoreOddsApiResponse>(Nfl, eventId);
    public Task<EspnCoreOddsItem?> GetEventsWithOddsAsync(int eventId, int providerId) => Get<EspnCoreOddsItem>(Nfl, eventId, providerId);
    public Task<EspnCoreOddsApiResponse?> GetCfbEventsWithOddsAsync(int eventId) => Get<EspnCoreOddsApiResponse>(Cfb, eventId);
    public Task<EspnCoreOddsItem?> GetCfbEventsWithOddsAsync(int eventId, int providerId) => Get<EspnCoreOddsItem>(Cfb, eventId, providerId);
    public Task<EspnCoreOddsApiResponse?> GetCbbEventsWithOddsAsync(int eventId) => Get<EspnCoreOddsApiResponse>(Cbb, eventId);
    public Task<EspnCoreOddsItem?> GetCbbEventsWithOddsAsync(int eventId, int providerId) => Get<EspnCoreOddsItem>(Cbb, eventId, providerId);

    // All of a game's odds, or one provider's (DraftKings is 100). Null on any failure, logged.
    private async Task<T?> Get<T>(string league, int eventId, int? providerId = null) where T : class {
        var url = $"/v2/sports/{league}/events/{eventId}/competitions/{eventId}/odds" + (providerId is int p ? $"/{p}" : "");
        try {
            return JsonSerializer.Deserialize<T>(await httpClient.GetStringAsync(url), _options);
        } catch (Exception e) {
            Log.Error(e, "Error fetching {League} odds for event {EventId} provider {ProviderId}", league, eventId, providerId);
            return null;
        }
    }
}
