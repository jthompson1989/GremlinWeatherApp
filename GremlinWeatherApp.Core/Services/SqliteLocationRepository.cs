using System.Globalization;
using GremlinWeatherApp.Core.Models;
using Microsoft.Data.Sqlite;

namespace GremlinWeatherApp.Core.Services;

/// <summary>
/// SQLite-backed implementation of <see cref="ILocationRepository"/> supporting multiple saved locations on the device.
/// </summary>
public sealed class SqliteLocationRepository : ILocationRepository, IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _initialized;

    public SqliteLocationRepository(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path must be provided.", nameof(databasePath));
        }

        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
    }

    public async Task<WeatherLocation?> GetActiveLocationAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Name, Region, Country, Latitude, Longitude
            FROM SavedLocations
            ORDER BY IsActive DESC, IsSaved DESC, UpdatedAtUtc DESC
            LIMIT 1;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return ReadLocation(reader);
    }

    public async Task SaveActiveLocationAsync(
        WeatherLocation location,
        bool markAsSaved = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        await EnsureInitializedAsync(cancellationToken);

        var normalizedLat = NormalizeCoordinate(location.Latitude);
        var normalizedLon = NormalizeCoordinate(location.Longitude);
        var nowIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var clearCmd = connection.CreateCommand())
        {
            clearCmd.Transaction = transaction;
            clearCmd.CommandText = "UPDATE SavedLocations SET IsActive = 0 WHERE IsActive = 1;";
            await clearCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var upsertCmd = connection.CreateCommand())
        {
            upsertCmd.Transaction = transaction;
            upsertCmd.CommandText = """
                INSERT INTO SavedLocations (Name, Region, Country, Latitude, Longitude, IsActive, IsSaved, UpdatedAtUtc)
                VALUES ($name, $region, $country, $lat, $lon, 1, $isSaved, $updatedAtUtc)
                ON CONFLICT(Latitude, Longitude) DO UPDATE SET
                    Name = excluded.Name,
                    Region = excluded.Region,
                    Country = excluded.Country,
                    IsActive = 1,
                    IsSaved = CASE WHEN excluded.IsSaved = 1 THEN 1 ELSE SavedLocations.IsSaved END,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            upsertCmd.Parameters.AddWithValue("$name", location.Name);
            upsertCmd.Parameters.AddWithValue("$region", (object?)location.Region ?? DBNull.Value);
            upsertCmd.Parameters.AddWithValue("$country", (object?)location.Country ?? DBNull.Value);
            upsertCmd.Parameters.AddWithValue("$lat", normalizedLat);
            upsertCmd.Parameters.AddWithValue("$lon", normalizedLon);
            upsertCmd.Parameters.AddWithValue("$isSaved", markAsSaved ? 1 : 0);
            upsertCmd.Parameters.AddWithValue("$updatedAtUtc", nowIso);

            await upsertCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        await EnsureInitializedAsync(cancellationToken);

        var normalizedLat = NormalizeCoordinate(location.Latitude);
        var normalizedLon = NormalizeCoordinate(location.Longitude);
        var nowIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var upsertCmd = connection.CreateCommand();
        upsertCmd.CommandText = """
            INSERT INTO SavedLocations (Name, Region, Country, Latitude, Longitude, IsActive, IsSaved, UpdatedAtUtc)
            VALUES ($name, $region, $country, $lat, $lon, 0, 1, $updatedAtUtc)
            ON CONFLICT(Latitude, Longitude) DO UPDATE SET
                Name = excluded.Name,
                Region = excluded.Region,
                Country = excluded.Country,
                IsSaved = 1,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """;
        upsertCmd.Parameters.AddWithValue("$name", location.Name);
        upsertCmd.Parameters.AddWithValue("$region", (object?)location.Region ?? DBNull.Value);
        upsertCmd.Parameters.AddWithValue("$country", (object?)location.Country ?? DBNull.Value);
        upsertCmd.Parameters.AddWithValue("$lat", normalizedLat);
        upsertCmd.Parameters.AddWithValue("$lon", normalizedLon);
        upsertCmd.Parameters.AddWithValue("$updatedAtUtc", nowIso);

        await upsertCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RemoveSavedLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        await EnsureInitializedAsync(cancellationToken);

        var normalizedLat = NormalizeCoordinate(location.Latitude);
        var normalizedLon = NormalizeCoordinate(location.Longitude);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        // Keep row only if it is currently active (unmarked as saved); otherwise remove it cleanly
        await using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = transaction;
            updateCmd.CommandText = """
                UPDATE SavedLocations
                SET IsSaved = 0
                WHERE Latitude = $lat AND Longitude = $lon AND IsActive = 1;
                """;
            updateCmd.Parameters.AddWithValue("$lat", normalizedLat);
            updateCmd.Parameters.AddWithValue("$lon", normalizedLon);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = transaction;
            deleteCmd.CommandText = """
                DELETE FROM SavedLocations
                WHERE Latitude = $lat AND Longitude = $lon AND IsActive = 0;
                """;
            deleteCmd.Parameters.AddWithValue("$lat", normalizedLat);
            deleteCmd.Parameters.AddWithValue("$lon", normalizedLon);
            await deleteCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> IsLocationSavedAsync(WeatherLocation location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT IsSaved
            FROM SavedLocations
            WHERE Latitude = $lat AND Longitude = $lon
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$lat", NormalizeCoordinate(location.Latitude));
        command.Parameters.AddWithValue("$lon", NormalizeCoordinate(location.Longitude));

        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is long val && val == 1;
    }

    public async Task<IReadOnlyList<WeatherLocation>> GetSavedLocationsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Name, Region, Country, Latitude, Longitude
            FROM SavedLocations
            WHERE IsSaved = 1
            ORDER BY IsActive DESC, UpdatedAtUtc DESC;
            """;

        var results = new List<WeatherLocation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(ReadLocation(reader));
        }

        return results;
    }

    public async Task<IReadOnlyList<WeatherLocation>> GetRecentLocationsAsync(
        int maxCount = 8,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Name, Region, Country, Latitude, Longitude
            FROM SavedLocations
            ORDER BY IsActive DESC, UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(maxCount, 1, 50));

        var results = new List<WeatherLocation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(ReadLocation(reader));
        }

        return results;
    }

    public async Task DeleteLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM SavedLocations WHERE Latitude = $lat AND Longitude = $lon;";
        command.Parameters.AddWithValue("$lat", NormalizeCoordinate(location.Latitude));
        command.Parameters.AddWithValue("$lon", NormalizeCoordinate(location.Longitude));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initGate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode = WAL;
                CREATE TABLE IF NOT EXISTS SavedLocations (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Region TEXT NULL,
                    Country TEXT NULL,
                    Latitude REAL NOT NULL,
                    Longitude REAL NOT NULL,
                    IsActive INTEGER NOT NULL DEFAULT 0,
                    IsSaved INTEGER NOT NULL DEFAULT 1,
                    UpdatedAtUtc TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS IX_SavedLocations_Coords
                    ON SavedLocations (Latitude, Longitude);
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);

            // Migrate databases created prior to adding the IsSaved column
            var hasIsSavedColumn = false;
            await using (var pragmaCmd = connection.CreateCommand())
            {
                pragmaCmd.CommandText = "PRAGMA table_info(SavedLocations);";
                await using var reader = await pragmaCmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (string.Equals(reader.GetString(1), "IsSaved", StringComparison.OrdinalIgnoreCase))
                    {
                        hasIsSavedColumn = true;
                        break;
                    }
                }
            }

            if (!hasIsSavedColumn)
            {
                await using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE SavedLocations ADD COLUMN IsSaved INTEGER NOT NULL DEFAULT 1;";
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private static WeatherLocation ReadLocation(SqliteDataReader reader) =>
        new(
            Name: reader.GetString(0),
            Region: reader.IsDBNull(1) ? null : reader.GetString(1),
            Country: reader.IsDBNull(2) ? null : reader.GetString(2),
            Latitude: reader.GetDouble(3),
            Longitude: reader.GetDouble(4));

    private static double NormalizeCoordinate(double value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    public void Dispose()
    {
        _initGate.Dispose();
    }
}
