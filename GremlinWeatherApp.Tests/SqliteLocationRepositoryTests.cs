using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;
using Microsoft.Data.Sqlite;

namespace GremlinWeatherApp.Tests;

public sealed class SqliteLocationRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public SqliteLocationRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gremlin_weather_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "gremlin_weather.db3");
    }

    [Fact]
    public async Task SaveMultipleLocations_PersistsAllAcrossRepositoryInstances()
    {
        var seattle = new WeatherLocation("Seattle", "WA", "United States", 47.6062, -122.3321);
        var austin = new WeatherLocation("Austin", "TX", "United States", 30.2672, -97.7431);
        var denver = new WeatherLocation("Denver", "CO", "United States", 39.7392, -104.9903);

        using (var repo = new SqliteLocationRepository(_dbPath))
        {
            Assert.Null(await repo.GetActiveLocationAsync());
            await repo.SaveActiveLocationAsync(seattle, markAsSaved: true);
            await repo.SaveLocationAsync(austin);
            await repo.SaveLocationAsync(denver);
        }

        Assert.True(File.Exists(_dbPath));

        using (var reopened = new SqliteLocationRepository(_dbPath))
        {
            var active = await reopened.GetActiveLocationAsync();
            Assert.NotNull(active);
            Assert.Equal("Seattle", active!.Name);

            var saved = await reopened.GetSavedLocationsAsync();
            Assert.Equal(3, saved.Count);
            Assert.Equal("Seattle", saved[0].Name); // active city ordered first
            Assert.Contains(saved, l => l.Name == "Austin");
            Assert.Contains(saved, l => l.Name == "Denver");
            Assert.True(await reopened.IsLocationSavedAsync(austin));
        }
    }

    [Fact]
    public async Task SaveActiveLocation_PreservesExistingSavedStatus_AndDeduplicatesCoordinates()
    {
        var seattle = new WeatherLocation("Seattle", "WA", "United States", 47.6062, -122.3321);
        var denver = new WeatherLocation("Denver", "CO", "United States", 39.7392, -104.9903);
        var denverEnriched = new WeatherLocation("Denver Metro", "Colorado", "United States", 39.73921, -104.99032);

        using var repo = new SqliteLocationRepository(_dbPath);

        await repo.SaveLocationAsync(seattle);
        await repo.SaveLocationAsync(denver);
        // Switching active with markAsSaved: false must NOT unsave an already-saved location
        await repo.SaveActiveLocationAsync(denverEnriched, markAsSaved: false);

        Assert.True(await repo.IsLocationSavedAsync(denverEnriched));
        Assert.True(await repo.IsLocationSavedAsync(seattle));

        var saved = await repo.GetSavedLocationsAsync();
        Assert.Equal(2, saved.Count);
        Assert.Equal("Denver Metro", saved[0].Name);
        Assert.Equal("Seattle", saved[1].Name);
    }

    [Fact]
    public async Task RemoveSavedLocation_RemovesFromSavedListWhileKeepingActiveRowIfActive()
    {
        var chicago = new WeatherLocation("Chicago", "IL", "United States", 41.8781, -87.6298);
        var miami = new WeatherLocation("Miami", "FL", "United States", 25.7617, -80.1918);

        using var repo = new SqliteLocationRepository(_dbPath);
        await repo.SaveActiveLocationAsync(chicago, markAsSaved: true);
        await repo.SaveLocationAsync(miami);

        // Removing inactive saved location deletes it from SavedLocations
        await repo.RemoveSavedLocationAsync(miami);
        Assert.False(await repo.IsLocationSavedAsync(miami));
        Assert.Single(await repo.GetSavedLocationsAsync());

        // Removing active saved location unmarks IsSaved while active lookup still returns Chicago
        await repo.RemoveSavedLocationAsync(chicago);
        Assert.False(await repo.IsLocationSavedAsync(chicago));
        Assert.Empty(await repo.GetSavedLocationsAsync());
        Assert.Equal("Chicago", (await repo.GetActiveLocationAsync())?.Name);
    }

    [Fact]
    public async Task ExistingDatabaseWithoutIsSavedColumn_MigratesAutomatically()
    {
        // Seed legacy schema without IsSaved column
        var cs = new SqliteConnectionStringBuilder { DataSource = _dbPath, Pooling = false }.ToString();
        await using (var conn = new SqliteConnection(cs))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE SavedLocations (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Region TEXT NULL,
                    Country TEXT NULL,
                    Latitude REAL NOT NULL,
                    Longitude REAL NOT NULL,
                    IsActive INTEGER NOT NULL DEFAULT 0,
                    UpdatedAtUtc TEXT NOT NULL
                );
                CREATE UNIQUE INDEX IX_SavedLocations_Coords ON SavedLocations (Latitude, Longitude);
                INSERT INTO SavedLocations (Name, Region, Country, Latitude, Longitude, IsActive, UpdatedAtUtc)
                VALUES ('Boston', 'MA', 'United States', 42.3601, -71.0589, 1, '2026-12-18T12:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        using var repo = new SqliteLocationRepository(_dbPath);
        var saved = await repo.GetSavedLocationsAsync();
        Assert.Single(saved);
        Assert.Equal("Boston", saved[0].Name);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }
}
