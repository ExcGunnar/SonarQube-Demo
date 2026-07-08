using System.Text.Json.Serialization;

namespace SonarDemo.Api.Models;

/// <summary>
/// A single location match returned by the Open-Meteo geocoding API.
/// </summary>
public class GeocodeResult
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }
}

/// <summary>
/// Envelope returned by the Open-Meteo geocoding search endpoint.
/// </summary>
public class GeocodeSearchResponse
{
    [JsonPropertyName("results")]
    public List<GeocodeResult>? Results { get; set; }
}
