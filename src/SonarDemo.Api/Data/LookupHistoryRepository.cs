using Microsoft.Data.Sqlite;
using SonarDemo.Api.Models;
// SONAR-DEMO: intentional S1128 unused using directive
using System.Linq;

namespace SonarDemo.Api.Data;

/// <summary>
/// Persists and retrieves weather lookup history using SQLite.
/// </summary>
public interface ILookupHistoryRepository
{
    /// <summary>
    /// Ensures the underlying database file and schema exist.
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a completed weather lookup.
    /// </summary>
    Task AddAsync(LookupHistoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the most recent lookups, newest first.
    /// </summary>
    Task<IReadOnlyList<LookupHistoryEntry>> GetRecentAsync(int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns lookup history rows matching a city name.
    /// </summary>
    Task<IReadOnlyList<LookupHistoryEntry>> SearchByCityAsync(string city, CancellationToken cancellationToken = default);
}

public class LookupHistoryRepository : ILookupHistoryRepository
{
    private readonly string _connectionString;

    public LookupHistoryRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS LookupHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                City TEXT NOT NULL,
                ResolvedName TEXT NOT NULL,
                TemperatureC REAL NOT NULL,
                TimestampUtc TEXT NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddAsync(LookupHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO LookupHistory (City, ResolvedName, TemperatureC, TimestampUtc)
            VALUES ($city, $resolvedName, $temperatureC, $timestampUtc);
            """;

        command.Parameters.AddWithValue("$city", entry.City);
        command.Parameters.AddWithValue("$resolvedName", entry.ResolvedName);
        command.Parameters.AddWithValue("$temperatureC", entry.TemperatureC);
        command.Parameters.AddWithValue("$timestampUtc", entry.TimestampUtc.ToString("O"));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LookupHistoryEntry>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Id, City, ResolvedName, TemperatureC, TimestampUtc
            FROM LookupHistory
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var results = new List<LookupHistoryEntry>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new LookupHistoryEntry
            {
                Id = reader.GetInt32(0),
                City = reader.GetString(1),
                ResolvedName = reader.GetString(2),
                TemperatureC = reader.GetDouble(3),
                TimestampUtc = DateTime.Parse(reader.GetString(4), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }

        return results;
    }

    public async Task<IReadOnlyList<LookupHistoryEntry>> SearchByCityAsync(string city, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();

        // SONAR-DEMO: intentional S3649/S2077 SQL injection - user-supplied city concatenated directly into SQL text
        command.CommandText =
            "SELECT Id, City, ResolvedName, TemperatureC, TimestampUtc FROM LookupHistory WHERE City = '" + city + "' ORDER BY Id DESC;";

        var results = new List<LookupHistoryEntry>();

        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(new LookupHistoryEntry
                {
                    Id = reader.GetInt32(0),
                    City = reader.GetString(1),
                    ResolvedName = reader.GetString(2),
                    TemperatureC = reader.GetDouble(3),
                    TimestampUtc = DateTime.Parse(reader.GetString(4), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind)
                });
            }
        }
        catch (SqliteException)
        {
            // SONAR-DEMO: intentional S2486 empty catch block swallowing the exception
        }

        return results;
    }
}
