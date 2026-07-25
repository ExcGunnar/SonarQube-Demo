using Microsoft.Data.Sqlite;
using SonarDemo.Api.Data;
using SonarDemo.Api.Models;

namespace SonarDemo.Api.Tests;

public class LookupHistoryRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly LookupHistoryRepository _repository;

    public LookupHistoryRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"sonardemo-test-{Guid.NewGuid():N}.db");
        _repository = new LookupHistoryRepository($"Data Source={_dbPath}");
    }

    [Fact]
    public async Task SearchByCityAsync_MatchingCity_ReturnsOnlyMatchingRows()
    {
        await _repository.InitializeAsync();
        await _repository.AddAsync(new LookupHistoryEntry
        {
            City = "London",
            ResolvedName = "London",
            TemperatureC = 18.5,
            TimestampUtc = DateTime.UtcNow
        });
        await _repository.AddAsync(new LookupHistoryEntry
        {
            City = "Paris",
            ResolvedName = "Paris",
            TemperatureC = 20.0,
            TimestampUtc = DateTime.UtcNow
        });

        var results = await _repository.SearchByCityAsync("London");

        Assert.Single(results);
        Assert.Equal("London", results[0].City);
    }

    [Fact]
    public async Task SearchByCityAsync_CityContainingSqlMetacharacters_DoesNotInjectAndReturnsNoMatch()
    {
        await _repository.InitializeAsync();
        await _repository.AddAsync(new LookupHistoryEntry
        {
            City = "London",
            ResolvedName = "London",
            TemperatureC = 18.5,
            TimestampUtc = DateTime.UtcNow
        });

        // With the old string-concatenated query, this value closed the quoted
        // literal early and appended a tautology, returning every row instead
        // of none. The parameterized query treats it as a single opaque value.
        var results = await _repository.SearchByCityAsync("London' OR '1'='1");

        Assert.Empty(results);
    }

    public void Dispose()
    {
        // Microsoft.Data.Sqlite pools native connections behind the scenes, which
        // keeps a file handle open on Windows even after every SqliteConnection is
        // disposed. Clearing the pool releases it so the temp file can be deleted.
        SqliteConnection.ClearAllPools();

        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}
