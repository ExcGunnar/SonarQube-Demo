using SonarDemo.Api.Models;

namespace SonarDemo.Api.Services;

/// <summary>
/// Coordinates geocoding, current-weather lookup, and history persistence.
/// </summary>
public interface IWeatherService
{
    /// <summary>
    /// Looks up the current weather for a city. Returns null if the city could not be resolved.
    /// </summary>
    Task<WeatherResponse?> GetCurrentWeatherForCityAsync(string city, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the most recent lookup history entries.
    /// </summary>
    Task<IReadOnlyList<LookupHistoryEntry>> GetHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns lookup history entries matching a city name.
    /// </summary>
    Task<IReadOnlyList<LookupHistoryEntry>> SearchHistoryByCityAsync(string city, CancellationToken cancellationToken = default);
}
