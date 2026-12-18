using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Tests;

public sealed class SevereWeatherAlertMonitorTests
{
    private static WeatherAlert CreateAlert(string id, AlertSeverity severity, string eventName = "Severe Thunderstorm Warning") =>
        new(
            Id: id,
            Event: eventName,
            Severity: severity,
            Urgency: "Immediate",
            Headline: $"{eventName} issued",
            Description: "Seek shelter immediately.",
            Instruction: "Move indoors.",
            AreaDescription: "King County",
            SenderName: "NWS Seattle WA",
            Effective: DateTimeOffset.UtcNow.AddMinutes(-10),
            Expires: DateTimeOffset.UtcNow.AddHours(2));

    [Fact]
    public async Task CheckAndNotifyAsync_OnlyNotifiesMatchingSeverity_AndDeduplicatesById()
    {
        var alerts = new[]
        {
            CreateAlert("urn:alert:severe-1", AlertSeverity.Severe, "Severe Thunderstorm Warning"),
            CreateAlert("urn:alert:minor-1", AlertSeverity.Minor, "Wind Advisory")
        };

        var weather = new StubWeatherService(alerts);
        var notifier = new RecordingNotifier();
        var prefs = new InMemoryAlertPreferences(new AlertNotificationSettings(
            IsEnabled: true,
            Threshold: AlertNotificationThreshold.SevereAndExtreme));

        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        // First check: notifies only Severe (skips Minor under SevereAndExtreme threshold)
        var first = await monitor.CheckAndNotifyAsync(WeatherLocation.Default);
        Assert.Equal(2, first.ActiveAlerts.Count);
        Assert.Equal(1, first.NotificationsSent);
        Assert.Single(notifier.SentAlerts);
        Assert.Equal("urn:alert:severe-1", notifier.SentAlerts[0].Id);

        // Second check: same alert already notified -> 0 duplicate notifications
        var second = await monitor.CheckAndNotifyAsync(WeatherLocation.Default);
        Assert.Equal(0, second.NotificationsSent);
        Assert.Single(notifier.SentAlerts);

        // Switch threshold to AllAlerts -> now Minor alert notifies, Severe still deduplicated
        prefs.SetAlertSettings(new AlertNotificationSettings(IsEnabled: true, Threshold: AlertNotificationThreshold.AllAlerts));
        var third = await monitor.CheckAndNotifyAsync(WeatherLocation.Default);
        Assert.Equal(1, third.NotificationsSent);
        Assert.Equal(2, notifier.SentAlerts.Count);
        Assert.Equal("urn:alert:minor-1", notifier.SentAlerts[1].Id);
    }

    [Fact]
    public async Task CheckAndNotifyAsync_DoesNotSendNotifications_WhenDisabled()
    {
        var alerts = new[] { CreateAlert("urn:alert:extreme-1", AlertSeverity.Extreme, "Tornado Warning") };
        var weather = new StubWeatherService(alerts);
        var notifier = new RecordingNotifier();
        var prefs = new InMemoryAlertPreferences(new AlertNotificationSettings(IsEnabled: false));

        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);
        var result = await monitor.CheckAndNotifyAsync(WeatherLocation.Default);

        Assert.Single(result.ActiveAlerts);
        Assert.Equal(0, result.NotificationsSent);
        Assert.Empty(notifier.SentAlerts);
    }

    private sealed class StubWeatherService : IWeatherService
    {
        private readonly IReadOnlyList<WeatherAlert> _alerts;

        public StubWeatherService(IReadOnlyList<WeatherAlert> alerts) => _alerts = alerts;

        public Task<WeatherForecast> GetForecastAsync(WeatherLocation location, CancellationToken cancellationToken = default)
            => Task.FromResult(SampleWeatherProvider.CreateFallbackForecast(location));

        public Task<IReadOnlyList<WeatherAlert>> GetActiveAlertsAsync(WeatherLocation location, CancellationToken cancellationToken = default)
            => Task.FromResult(_alerts);

        public Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WeatherLocation>>([]);
    }

    private sealed class RecordingNotifier : ISevereWeatherNotifier
    {
        public bool IsSupported => true;
        public List<WeatherAlert> SentAlerts { get; } = [];

        public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SendAlertNotificationAsync(WeatherAlert alert, WeatherLocation location, CancellationToken cancellationToken = default)
        {
            SentAlerts.Add(alert);
            return Task.FromResult(true);
        }

        public Task<bool> SendTestNotificationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private sealed class InMemoryAlertPreferences : IPreferencesStore
    {
        private AlertNotificationSettings _settings;
        private HashSet<string> _notifiedIds = new(StringComparer.OrdinalIgnoreCase);

        public InMemoryAlertPreferences(AlertNotificationSettings settings) => _settings = settings;

        public TemperatureUnit GetPreferredUnit() => TemperatureUnit.Fahrenheit;
        public void SetPreferredUnit(TemperatureUnit unit) { }
        public WeatherLocation? GetSavedLocation() => null;
        public void SetSavedLocation(WeatherLocation location) { }
        public AlertNotificationSettings GetAlertSettings() => _settings;
        public void SetAlertSettings(AlertNotificationSettings settings) => _settings = settings;
        public IReadOnlySet<string> GetNotifiedAlertIds() => _notifiedIds;
        public void SaveNotifiedAlertIds(IEnumerable<string> alertIds) => _notifiedIds = new HashSet<string>(alertIds, StringComparer.OrdinalIgnoreCase);
    }
}
