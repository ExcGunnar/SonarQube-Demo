using System.Text.Json.Serialization;

namespace SonarDemo.Api.Models;

/// <summary>
/// The "current_weather" block returned by the Open-Meteo forecast API.
/// </summary>
public class CurrentWeather
{
    [JsonPropertyName("temperature")]
    public double Temperature { get; set; }

    [JsonPropertyName("windspeed")]
    public double WindSpeed { get; set; }

    [JsonPropertyName("weathercode")]
    public int WeatherCode { get; set; }

    [JsonPropertyName("time")]
    public string? Time { get; set; }
}

/// <summary>
/// Envelope returned by the Open-Meteo forecast endpoint when current_weather=true.
/// </summary>
public class WeatherForecast
{
    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }

    [JsonPropertyName("current_weather")]
    public CurrentWeather? CurrentWeather { get; set; }
}
