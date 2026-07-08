using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using SonarDemo.Api.Clients;
using SonarDemo.Api.Data;
using SonarDemo.Api.Models;
using SonarDemo.Api.Options;
using SonarDemo.Api.Services;

namespace SonarDemo.Api.Tests;

/// <summary>
/// Intentionally narrow test suite: only the happy path of WeatherService is covered.
/// OpenMeteoClient, LookupHistoryRepository, WeatherController, and the many branches
/// of WeatherService's error/edge paths are deliberately left untested for this demo.
/// </summary>
public class WeatherServiceTests
{
    private static WeatherService CreateService(
        Mock<IWeatherClient> weatherClient,
        Mock<ILookupHistoryRepository> historyRepository,
        int historyLimit = 20)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new WeatherOptions { HistoryLimit = historyLimit });
        var logger = new Mock<ILogger<WeatherService>>();

        return new WeatherService(weatherClient.Object, historyRepository.Object, options, logger.Object);
    }

    [Fact]
    public async Task GetCurrentWeatherForCityAsync_ClearSkyHappyPath_ReturnsMappedWeatherResponse()
    {
        // Arrange
        var geocodeResult = new GeocodeResult
        {
            Name = "London",
            Country = "United Kingdom",
            Latitude = 51.5072,
            Longitude = -0.1276
        };

        var forecast = new WeatherForecast
        {
            Latitude = 51.5072,
            Longitude = -0.1276,
            CurrentWeather = new CurrentWeather
            {
                Temperature = 18.5,
                WindSpeed = 10.0,
                WeatherCode = 0
            }
        };

        var weatherClient = new Mock<IWeatherClient>();
        weatherClient
            .Setup(c => c.GeocodeCityAsync("London", It.IsAny<CancellationToken>()))
            .ReturnsAsync(geocodeResult);
        weatherClient
            .Setup(c => c.GetCurrentWeatherAsync(geocodeResult.Latitude, geocodeResult.Longitude, It.IsAny<CancellationToken>()))
            .ReturnsAsync(forecast);

        var historyRepository = new Mock<ILookupHistoryRepository>();
        historyRepository
            .Setup(r => r.AddAsync(It.IsAny<LookupHistoryEntry>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(weatherClient, historyRepository);

        // Act
        var result = await service.GetCurrentWeatherForCityAsync("London", CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("London", result!.City);
        Assert.Equal("London", result.ResolvedName);
        Assert.Equal("United Kingdom", result.Country);
        Assert.Equal(51.5072, result.Latitude);
        Assert.Equal(-0.1276, result.Longitude);
        Assert.Equal(18.5, result.TemperatureC);
        Assert.Equal(10.0, result.WindSpeedKmh);
        Assert.Equal(0, result.WeatherCode);
        Assert.Equal("Clear sky", result.Description);

        historyRepository.Verify(
            r => r.AddAsync(
                It.Is<LookupHistoryEntry>(e => e.City == "London" && e.ResolvedName == "London"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetCurrentWeatherForCityAsync_SlightRainHappyPath_ReturnsMappedDescription()
    {
        // Arrange
        var geocodeResult = new GeocodeResult
        {
            Name = "Seattle",
            Country = "United States",
            Latitude = 47.6062,
            Longitude = -122.3321
        };

        var forecast = new WeatherForecast
        {
            Latitude = 47.6062,
            Longitude = -122.3321,
            CurrentWeather = new CurrentWeather
            {
                Temperature = 12.0,
                WindSpeed = 15.0,
                WeatherCode = 61
            }
        };

        var weatherClient = new Mock<IWeatherClient>();
        weatherClient
            .Setup(c => c.GeocodeCityAsync("Seattle", It.IsAny<CancellationToken>()))
            .ReturnsAsync(geocodeResult);
        weatherClient
            .Setup(c => c.GetCurrentWeatherAsync(geocodeResult.Latitude, geocodeResult.Longitude, It.IsAny<CancellationToken>()))
            .ReturnsAsync(forecast);

        var historyRepository = new Mock<ILookupHistoryRepository>();
        historyRepository
            .Setup(r => r.AddAsync(It.IsAny<LookupHistoryEntry>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(weatherClient, historyRepository);

        // Act
        var result = await service.GetCurrentWeatherForCityAsync("Seattle", CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Slight rain", result!.Description);
    }

    [Fact]
    public async Task GetHistoryAsync_DelegatesToRepositoryWithConfiguredHistoryLimit()
    {
        // Arrange
        var expectedEntries = new List<LookupHistoryEntry>
        {
            new() { Id = 1, City = "Paris", ResolvedName = "Paris", TemperatureC = 15.0, TimestampUtc = DateTime.UtcNow }
        };

        var weatherClient = new Mock<IWeatherClient>();
        var historyRepository = new Mock<ILookupHistoryRepository>();
        historyRepository
            .Setup(r => r.GetRecentAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<LookupHistoryEntry>)expectedEntries);

        var service = CreateService(weatherClient, historyRepository, historyLimit: 7);

        // Act
        var result = await service.GetHistoryAsync(CancellationToken.None);

        // Assert
        Assert.Same(expectedEntries, result);
        historyRepository.Verify(r => r.GetRecentAsync(7, It.IsAny<CancellationToken>()), Times.Once);
    }
}
