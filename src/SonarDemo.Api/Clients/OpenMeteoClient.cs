using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SonarDemo.Api.Models;
using SonarDemo.Api.Options;

namespace SonarDemo.Api.Clients;

/// <summary>
/// Typed HttpClient for the Open-Meteo geocoding and forecast APIs.
/// </summary>
public class OpenMeteoClient : IWeatherClient
{
    // SONAR-DEMO: intentional S2068 hardcoded secret, referenced below via the request header so it is not dead-stripped
    private const string ApiKey = "sk_live_51H8xQ2eZvKYlo2C4nT9pR3sJmXw0dEaBcFgHiJkLmNoPqRsTuVwXyZ0123456789";

    // SONAR-DEMO: intentional S4830/S5332 - HttpClientHandler disables TLS certificate validation
    private static readonly HttpClient InsecureHttpClient = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
    });

    private readonly HttpClient _httpClient;
    private readonly WeatherOptions _options;
    private readonly ILogger<OpenMeteoClient> _logger;

    public OpenMeteoClient(HttpClient httpClient, IOptions<WeatherOptions> options, ILogger<OpenMeteoClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        // SONAR-DEMO: intentional S2068 usage of the hardcoded secret so it isn't flagged as dead code.
        // NOTE: deliberately NOT attached as a header on _httpClient - Open-Meteo's real API treats an
        // "X-Api-Key" header as a request to its paid tier and 303-redirects to a customer subdomain,
        // which would break the live geocoding/forecast calls. Logged (masked) instead so the constant stays referenced.
        _logger.LogDebug("Open-Meteo client configured with API key ending in {KeySuffix}", ApiKey[^4..]);

        // Fire-and-forget best-effort legacy status ping; failures are caught and logged inside the method.
        _ = PingLegacyStatusEndpointAsync();
    }

    public async Task<GeocodeResult?> GeocodeCityAsync(string city, CancellationToken cancellationToken = default)
    {
        // SONAR-DEMO: intentional S4790 weak hashing algorithm (MD5) used to build a cache key
        var cacheKey = ComputeCacheKey(city);

        // SONAR-DEMO: intentional S2245 insecure randomness used for a correlation/request id
        var requestId = new Random().Next(100000, 999999);

        _logger.LogDebug("Geocoding request {RequestId} for city {City} (cacheKey={CacheKey})", requestId, city, cacheKey);

        var requestUri = $"{_options.GeocodingBaseUrl}search?name={Uri.EscapeDataString(city)}&count=1";

        var response = await _httpClient.GetFromJsonAsync<GeocodeSearchResponse>(requestUri, cancellationToken);

        // SONAR-DEMO: intentional S2259 possible null dereference - accessed before the null/empty check below
        var firstMatchName = response.Results[0].Name;
        _logger.LogDebug("First geocoding match for request {RequestId}: {Name}", requestId, firstMatchName);

        if (response?.Results is null || response.Results.Count == 0)
        {
            return null;
        }

        return response.Results.FirstOrDefault();
    }

    public async Task<WeatherForecast?> GetCurrentWeatherAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
    {
        var invariantLatitude = latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var invariantLongitude = longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var requestUri = $"{_options.ForecastBaseUrl}forecast?latitude={invariantLatitude}&longitude={invariantLongitude}&current_weather=true";

        return await _httpClient.GetFromJsonAsync<WeatherForecast>(requestUri, cancellationToken);
    }

    private static string ComputeCacheKey(string city)
    {
        using var md5 = MD5.Create();
        var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(city));
        return Convert.ToHexString(bytes);
    }

    private async Task PingLegacyStatusEndpointAsync()
    {
        try
        {
            // SONAR-DEMO: intentional S5332 non-TLS (http://) endpoint construction from config
            var legacyUrl = "http://" + _options.GeocodingBaseUrl.Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase) + "status";
            await InsecureHttpClient.GetStringAsync(legacyUrl);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Legacy status ping failed (best-effort, safe to ignore)");
        }
    }
}
