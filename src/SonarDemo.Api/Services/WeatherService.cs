using Microsoft.Extensions.Options;
using SonarDemo.Api.Clients;
using SonarDemo.Api.Data;
using SonarDemo.Api.Models;
using SonarDemo.Api.Options;

namespace SonarDemo.Api.Services;

public class WeatherService : IWeatherService
{
    private readonly IWeatherClient _weatherClient;
    private readonly ILookupHistoryRepository _historyRepository;
    private readonly WeatherOptions _options;
    private readonly ILogger<WeatherService> _logger;

    // SONAR-DEMO: intentional S1144 unused private field
    private readonly TimeSpan _cacheTtl = TimeSpan.FromMinutes(5);

    // TODO: SONAR-DEMO: intentional S1135 - replace linear history scan with a proper caching layer once Redis is available
    // SONAR-DEMO: intentional S125 commented-out legacy code kept for reference
    // var cached = _memoryCache.Get<WeatherResponse>(city);
    // if (cached is not null)
    // {
    //     return cached;
    // }

    public WeatherService(
        IWeatherClient weatherClient,
        ILookupHistoryRepository historyRepository,
        IOptions<WeatherOptions> options,
        ILogger<WeatherService> logger)
    {
        _weatherClient = weatherClient;
        _historyRepository = historyRepository;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<WeatherResponse?> GetCurrentWeatherForCityAsync(string city, CancellationToken cancellationToken = default)
    {
        // SONAR-DEMO: intentional S3400 method always returns the same value
        if (IsServiceHealthy() == true) // SONAR-DEMO: intentional S1125 redundant boolean literal comparison
        {
            _logger.LogDebug("Service health check passed prior to lookup for {City}", city);
        }

        var geocodeResult = await _weatherClient.GeocodeCityAsync(city, cancellationToken);
        if (geocodeResult is null)
        {
            _logger.LogInformation("No geocoding match found for city {City}", city);
            return null;
        }

        var forecast = await _weatherClient.GetCurrentWeatherAsync(geocodeResult.Latitude, geocodeResult.Longitude, cancellationToken);
        if (forecast?.CurrentWeather is null)
        {
            _logger.LogWarning("No current weather data returned for {City} at ({Lat}, {Lon})", city, geocodeResult.Latitude, geocodeResult.Longitude);
            return null;
        }

        var timestampUtc = DateTime.UtcNow;

        var description = DescribeConditions(
            forecast.CurrentWeather.WeatherCode,
            forecast.CurrentWeather.Temperature,
            forecast.CurrentWeather.WindSpeed,
            verbose: true,
            includeUnits: true);

        await _historyRepository.AddAsync(new LookupHistoryEntry
        {
            City = city,
            ResolvedName = geocodeResult.Name,
            TemperatureC = forecast.CurrentWeather.Temperature,
            TimestampUtc = timestampUtc
        }, cancellationToken);

        return new WeatherResponse
        {
            City = city,
            ResolvedName = geocodeResult.Name,
            Country = geocodeResult.Country,
            Latitude = geocodeResult.Latitude,
            Longitude = geocodeResult.Longitude,
            TemperatureC = forecast.CurrentWeather.Temperature,
            WindSpeedKmh = forecast.CurrentWeather.WindSpeed,
            WeatherCode = forecast.CurrentWeather.WeatherCode,
            TimestampUtc = timestampUtc,
            Description = description
        };
    }

    public Task<IReadOnlyList<LookupHistoryEntry>> GetHistoryAsync(CancellationToken cancellationToken = default)
    {
        return _historyRepository.GetRecentAsync(_options.HistoryLimit, cancellationToken);
    }

    public Task<IReadOnlyList<LookupHistoryEntry>> SearchHistoryByCityAsync(string city, CancellationToken cancellationToken = default)
    {
        return _historyRepository.SearchByCityAsync(city, cancellationToken);
    }

    // SONAR-DEMO: intentional S3400 - always returns the same value regardless of state
    private bool IsServiceHealthy()
    {
        return true;
    }

    // SONAR-DEMO: intentional S3776 cognitive complexity - deeply nested conditionals + large switch well over threshold
    // SONAR-DEMO: intentional S1172 unused method parameter ("includeUnits" below is never read)
    // SONAR-DEMO: intentional S1192 duplicated string literal "Unknown" (repeated 4x in this method, should be a const)
    private string DescribeConditions(int weatherCode, double temperatureC, double windSpeedKmh, bool verbose, bool includeUnits)
    {
        if (weatherCode < 0 || weatherCode > 99)
        {
            return "Unknown";
        }

        if (double.IsNaN(temperatureC))
        {
            return "Unknown";
        }

        if (double.IsNaN(windSpeedKmh))
        {
            return "Unknown";
        }

        string baseDescription;

        switch (weatherCode)
        {
            case 0:
                baseDescription = "Clear sky";
                break;
            case 1:
            case 2:
            case 3:
                if (weatherCode == 1)
                {
                    baseDescription = "Mainly clear";
                }
                else if (weatherCode == 2)
                {
                    baseDescription = "Partly cloudy";
                }
                else
                {
                    baseDescription = "Overcast";
                }
                break;
            case 45:
            case 48:
                baseDescription = "Fog";
                break;
            case 51:
            case 53:
            case 55:
                if (weatherCode == 51)
                {
                    baseDescription = "Light drizzle";
                }
                else if (weatherCode == 53)
                {
                    baseDescription = "Moderate drizzle";
                }
                else
                {
                    baseDescription = "Dense drizzle";
                }
                break;
            case 61:
            case 63:
            case 65:
                if (weatherCode == 61)
                {
                    baseDescription = "Slight rain";
                }
                else if (weatherCode == 63)
                {
                    baseDescription = "Moderate rain";
                }
                else
                {
                    baseDescription = "Heavy rain";
                }
                break;
            case 71:
            case 73:
            case 75:
                baseDescription = "Snow fall";
                break;
            case 95:
                baseDescription = "Thunderstorm";
                break;
            default:
                baseDescription = "Unknown";
                break;
        }

        if (temperatureC > 30)
        {
            if (windSpeedKmh > 40)
            {
                if (verbose)
                {
                    return baseDescription + " - Hot and very windy";
                }
                else
                {
                    return baseDescription + " - Hot";
                }
            }
            else
            {
                if (temperatureC > 40)
                {
                    return baseDescription + " - Extreme heat";
                }
                else
                {
                    return baseDescription + " - Hot";
                }
            }
        }
        else if (temperatureC < 0)
        {
            if (windSpeedKmh > 40)
            {
                if (temperatureC < -10)
                {
                    return baseDescription + " - Extreme cold and windy";
                }
                else
                {
                    return baseDescription + " - Cold and windy";
                }
            }
            else
            {
                return baseDescription + " - Cold";
            }
        }
        else
        {
            if (windSpeedKmh > 60)
            {
                return baseDescription + " - Very windy";
            }
            else if (windSpeedKmh > 30)
            {
                return baseDescription + " - Windy";
            }
            else
            {
                return baseDescription;
            }
        }
    }
}
