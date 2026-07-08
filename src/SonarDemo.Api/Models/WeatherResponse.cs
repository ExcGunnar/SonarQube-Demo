namespace SonarDemo.Api.Models;

/// <summary>
/// The API's response shape for a resolved weather lookup.
/// </summary>
public class WeatherResponse
{
    public string City { get; set; } = string.Empty;

    public string ResolvedName { get; set; } = string.Empty;

    public string? Country { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public double TemperatureC { get; set; }

    public double WindSpeedKmh { get; set; }

    public int WeatherCode { get; set; }

    public DateTime TimestampUtc { get; set; }

    public string Description { get; set; } = string.Empty;

    // SONAR-DEMO: intentional S1104 public mutable field instead of an auto-property
    public bool IsCached;
}

/// <summary>
/// A single row of historical weather lookup data as persisted in SQLite.
/// </summary>
public class LookupHistoryEntry
{
    public int Id { get; set; }

    public string City { get; set; } = string.Empty;

    public string ResolvedName { get; set; } = string.Empty;

    public double TemperatureC { get; set; }

    public DateTime TimestampUtc { get; set; }
}
