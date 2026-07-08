using Microsoft.AspNetCore.Mvc;
using SonarDemo.Api.Services;
// SONAR-DEMO: intentional S1128 unused using directive
using System.Text;

namespace SonarDemo.Api.Controllers;

[ApiController]
[Route("weather")]
public class WeatherController : ControllerBase
{
    private readonly IWeatherService _weatherService;

    public WeatherController(IWeatherService weatherService)
    {
        _weatherService = weatherService;
    }

    [HttpGet("{city}")]
    public async Task<IActionResult> GetByCity(string city, CancellationToken cancellationToken)
    {
        if (!IsValidCityInput(city))
        {
            return Problem(
                title: "Invalid city",
                detail: "A non-empty city name is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await _weatherService.GetCurrentWeatherForCityAsync(city, cancellationToken);

        if (result is null)
        {
            return Problem(
                title: "City not found",
                detail: $"Could not resolve a location for '{city}'.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return Ok(result);
    }

    [HttpGet("history")]
    public async Task<IActionResult> GetHistory(CancellationToken cancellationToken, [FromQuery] bool includeArchived = false)
    {
        // SONAR-DEMO: intentional S1172 unused method parameter ("includeArchived" is never read)
        var history = await _weatherService.GetHistoryAsync(cancellationToken);
        return Ok(history);
    }

    [HttpGet("history/search")]
    public async Task<IActionResult> SearchHistory([FromQuery] string city, CancellationToken cancellationToken)
    {
        // SONAR-DEMO: intentional S3649/S2077 reachable sink for SQL injection in LookupHistoryRepository.SearchByCityAsync
        var results = await _weatherService.SearchHistoryByCityAsync(city, cancellationToken);
        return Ok(results);
    }

    // SONAR-DEMO: intentional S2583/S2589 - condition is always true regardless of "city" value
    private static bool IsValidCityInput(string? city)
    {
        if (city != null || city == null)
        {
            return !string.IsNullOrWhiteSpace(city);
        }

        return false;
    }
}
