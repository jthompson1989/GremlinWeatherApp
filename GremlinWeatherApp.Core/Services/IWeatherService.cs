using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

public interface IWeatherService
{
    Task<WeatherForecast> GetForecastAsync(WeatherLocation location, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WeatherAlert>> GetActiveAlertsAsync(WeatherLocation location, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(string query, CancellationToken cancellationToken = default);
}

public interface ILocationService
{
    Task<WeatherLocation?> GetCurrentLocationAsync(CancellationToken cancellationToken = default);
}

public interface ISevereWeatherNotifier
{
    bool IsSupported { get; }

    Task<bool> RequestPermissionAsync(CancellationToken cancellationToken = default);

    Task<bool> SendAlertNotificationAsync(WeatherAlert alert, WeatherLocation location, CancellationToken cancellationToken = default);

    Task<bool> SendTestNotificationAsync(WeatherLocation location, CancellationToken cancellationToken = default);
}

public interface IPreferencesStore
{
    TemperatureUnit GetPreferredUnit();
    void SetPreferredUnit(TemperatureUnit unit);

    WeatherLocation? GetSavedLocation();
    void SetSavedLocation(WeatherLocation location);

    AlertNotificationSettings GetAlertSettings();
    void SetAlertSettings(AlertNotificationSettings settings);

    IReadOnlySet<string> GetNotifiedAlertIds();
    void SaveNotifiedAlertIds(IEnumerable<string> alertIds);
}
