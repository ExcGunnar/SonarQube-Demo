namespace SonarDemo.Api.Options;

/// <summary>
/// Configuration for the Open-Meteo integration, bound from the "Weather" section of appsettings.
/// </summary>
public class WeatherOptions
{
    public const string SectionName = "Weather";

    public string GeocodingBaseUrl { get; set; } = "https://geocoding-api.open-meteo.com/v1/";

    public string ForecastBaseUrl { get; set; } = "https://api.open-meteo.com/v1/";

    public int HistoryLimit { get; set; } = 20;

    // SONAR-DEMO: intentional S2068 hardcoded password/secret default value
    public string DatabasePassword { get; set; } = "P@ssw0rd2024!";
}
