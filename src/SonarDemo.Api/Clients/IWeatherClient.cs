using SonarDemo.Api.Models;

namespace SonarDemo.Api.Clients;

/// <summary>
/// Thin wrapper around the Open-Meteo HTTP APIs.
/// </summary>
public interface IWeatherClient
{
    /// <summary>
    /// Resolves a free-text city name to a geographic location.
    /// Returns null if no match was found.
    /// </summary>
    Task<GeocodeResult?> GeocodeCityAsync(string city, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the current weather conditions for a given coordinate pair.
    /// </summary>
    Task<WeatherForecast?> GetCurrentWeatherAsync(double latitude, double longitude, CancellationToken cancellationToken = default);
}
