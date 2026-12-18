using System.Text.Json;
using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Services;

public sealed class MauiPreferencesStore : IPreferencesStore
{
    private const string UnitKey = "weather_temperature_unit";
    private const string LocationKey = "weather_saved_location";
    private const string AlertSettingsKey = "weather_alert_settings";
    private const string NotifiedAlertIdsKey = "weather_notified_alert_ids";

    public TemperatureUnit GetPreferredUnit()
    {
        var raw = Preferences.Default.Get(UnitKey, nameof(TemperatureUnit.Fahrenheit));
        return Enum.TryParse<TemperatureUnit>(raw, out var unit)
            ? unit
            : TemperatureUnit.Fahrenheit;
    }

    public void SetPreferredUnit(TemperatureUnit unit)
    {
        Preferences.Default.Set(UnitKey, unit.ToString());
    }

    public WeatherLocation? GetSavedLocation()
    {
        var json = Preferences.Default.Get(LocationKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WeatherLocation>(json);
        }
        catch
        {
            return null;
        }
    }

    public void SetSavedLocation(WeatherLocation location)
    {
        var json = JsonSerializer.Serialize(location);
        Preferences.Default.Set(LocationKey, json);
    }

    public AlertNotificationSettings GetAlertSettings()
    {
        var json = Preferences.Default.Get(AlertSettingsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AlertNotificationSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<AlertNotificationSettings>(json) ?? new AlertNotificationSettings();
        }
        catch
        {
            return new AlertNotificationSettings();
        }
    }

    public void SetAlertSettings(AlertNotificationSettings settings)
    {
        var json = JsonSerializer.Serialize(settings);
        Preferences.Default.Set(AlertSettingsKey, json);
    }

    public IReadOnlySet<string> GetNotifiedAlertIds()
    {
        var json = Preferences.Default.Get(NotifiedAlertIdsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? [];
            return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void SaveNotifiedAlertIds(IEnumerable<string> alertIds)
    {
        var json = JsonSerializer.Serialize(alertIds.ToList());
        Preferences.Default.Set(NotifiedAlertIdsKey, json);
    }
}
