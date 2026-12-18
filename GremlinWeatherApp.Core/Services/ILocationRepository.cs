using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

/// <summary>
/// Persists the user's active weather location and multiple saved locations in a local on-device database.
/// </summary>
public interface ILocationRepository
{
    Task<WeatherLocation?> GetActiveLocationAsync(CancellationToken cancellationToken = default);

    Task SaveActiveLocationAsync(WeatherLocation location, bool markAsSaved = false, CancellationToken cancellationToken = default);

    Task SaveLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default);

    Task RemoveSavedLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default);

    Task<bool> IsLocationSavedAsync(WeatherLocation location, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WeatherLocation>> GetSavedLocationsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WeatherLocation>> GetRecentLocationsAsync(int maxCount = 8, CancellationToken cancellationToken = default);

    Task DeleteLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default);
}
