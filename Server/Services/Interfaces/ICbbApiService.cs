using FourPlayWebApp.Shared.Models;

namespace FourPlayWebApp.Server.Services.Interfaces;

/// <summary>frizat-fcx.4: ESPN's men's college basketball scoreboard, NCAA Tournament games only.</summary>
public interface ICbbApiService {
    /// <summary>Every tournament game ESPN lists on each (Eastern) day from start to end.</summary>
    Task<EspnScores?> GetTournamentGamesAsync(DateOnly startDate, DateOnly endDate);
}
