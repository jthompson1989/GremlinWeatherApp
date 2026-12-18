using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;
using GremlinWeatherApp.Core.ViewModels;

namespace GremlinWeatherApp.Tests;

public sealed class MainViewModelTests
{
    [Fact]
    public async Task InitializeAsync_LoadsForecast_AndToggleUnitUpdatesDisplayWithoutRefetch()
    {
        var forecast = SampleWeatherProvider.CreateFallbackForecast(
            WeatherLocation.Default,
            new DateTime(2026, 12, 18, 12, 0, 0)) with { IsOfflineFallback = false };

        var weather = new FakeWeatherService(_ => Task.FromResult(forecast));
        var location = new FakeLocationService(null);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, prefs, notifier, monitor);
        await vm.InitializeAsync();

        Assert.True(vm.HasForecast);
        Assert.False(vm.HasStatusBanner);
        Assert.True(vm.HasDetailedForecast);
        Assert.Equal(1, weather.ForecastCalls);
        Assert.Equal("°F", vm.UnitToggleLabel);
        Assert.Equal("52°", vm.CurrentTemperatureDisplay);
        Assert.Equal("42°", vm.DewPointDisplay);
        Assert.Equal(12, vm.HourlyForecast.Count);
        Assert.Equal("Now", vm.HourlyForecast[0].TimeLabel);
        Assert.Equal(7, vm.DailyForecast.Count);
        Assert.All(vm.DailyForecast, d =>
        {
            Assert.InRange(d.RangeStartRatio, 0.0, 1.0);
            Assert.InRange(d.RangeEndRatio, d.RangeStartRatio, 1.0);
        });

        vm.ToggleUnit();

        Assert.Equal("°C", vm.UnitToggleLabel);
        Assert.Equal("11°", vm.CurrentTemperatureDisplay);
        Assert.Equal("6°", vm.DewPointDisplay);
        Assert.Equal(TemperatureUnit.Celsius, prefs.GetPreferredUnit());
        Assert.Equal(1, weather.ForecastCalls);
    }

    [Fact]
    public async Task InitializeAsync_FallsBackGracefullyWhenServiceFails()
    {
        var weather = new FakeWeatherService(_ => Task.FromException<WeatherForecast>(new HttpRequestException("offline")));
        var location = new FakeLocationService(null);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, prefs, notifier, monitor);
        await vm.InitializeAsync();

        Assert.True(vm.HasForecast);
        Assert.True(vm.HasStatusBanner);
        Assert.Contains("NWS", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(vm.HourlyForecast);
        Assert.NotEmpty(vm.DailyForecast);
    }

    [Fact]
    public async Task SelectLocationAsync_ShowsClearBanner_ForNonUsLocation()
    {
        var weather = new FakeWeatherService(_ =>
            Task.FromException<WeatherForecast>(new UnsupportedLocationException("National Weather Service forecasts are available for U.S. locations only.")));
        var location = new FakeLocationService(null);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, prefs, notifier, monitor);
        await vm.SelectLocationAsync(new WeatherLocation("London", null, "UK", 51.5072, -0.1276));

        Assert.True(vm.HasStatusBanner);
        Assert.Contains("U.S. locations only", vm.StatusMessage);
    }

    [Fact]
    public async Task ToggleAlertNotificationsAsync_EnablesAlertsAndDispatchesActiveSevereAlert()
    {
        var severeAlert = new WeatherAlert(
            Id: "nws-tornado-1",
            Event: "Tornado Warning",
            Severity: AlertSeverity.Extreme,
            Urgency: "Immediate",
            Headline: "Tornado Warning in effect",
            Description: "Seek shelter immediately.",
            Instruction: "Move to a basement or interior room.",
            AreaDescription: "Travis County",
            SenderName: "NWS Austin/San Antonio TX",
            Effective: DateTimeOffset.UtcNow.AddMinutes(-5),
            Expires: DateTimeOffset.UtcNow.AddHours(1));

        var weather = new FakeWeatherService(
            loc => Task.FromResult(SampleWeatherProvider.CreateFallbackForecast(loc) with { IsOfflineFallback = false }),
            [severeAlert]);
        var location = new FakeLocationService(null);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, prefs, notifier, monitor);

        await vm.ToggleAlertNotificationsAsync();

        Assert.True(vm.AlertsEnabled);
        Assert.True(prefs.GetAlertSettings().IsEnabled);
        Assert.True(vm.HasActiveAlerts);
        Assert.Single(vm.ActiveAlerts);
        Assert.Single(notifier.SentAlerts);
        Assert.Equal("nws-tornado-1", notifier.SentAlerts[0].Id);

        await vm.SendTestNotificationAsync();
        Assert.Equal(1, notifier.TestNotificationsSent);
    }

    [Fact]
    public async Task SelectLocationAsync_PersistsLocationAndRefreshesForecast()
    {
        var denver = new WeatherLocation("Denver", "CO", "United States", 39.7392, -104.9903);
        var weather = new FakeWeatherService(loc => Task.FromResult(
            SampleWeatherProvider.CreateFallbackForecast(loc) with { IsOfflineFallback = false }));
        var location = new FakeLocationService(denver);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, prefs, notifier, monitor);
        vm.IsSearchOpen = true;

        await vm.SelectLocationAsync(denver);

        Assert.False(vm.IsSearchOpen);
        Assert.Equal("Denver", vm.LocationName);
        Assert.Equal(denver, prefs.GetSavedLocation());
        Assert.Equal(1, weather.ForecastCalls);
    }

    private sealed class FakeWeatherService : IWeatherService
    {
        private readonly Func<WeatherLocation, Task<WeatherForecast>> _handler;
        private readonly IReadOnlyList<WeatherAlert> _alerts;

        public FakeWeatherService(
            Func<WeatherLocation, Task<WeatherForecast>> handler,
            IReadOnlyList<WeatherAlert>? alerts = null)
        {
            _handler = handler;
            _alerts = alerts ?? [];
        }

        public int ForecastCalls { get; private set; }

        public Task<WeatherForecast> GetForecastAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            ForecastCalls++;
            return _handler(location);
        }

        public Task<IReadOnlyList<WeatherAlert>> GetActiveAlertsAsync(WeatherLocation location, CancellationToken cancellationToken = default)
            => Task.FromResult(_alerts);

        public Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WeatherLocation>>([]);
    }

    private sealed class FakeLocationService : ILocationService
    {
        private readonly WeatherLocation? _location;

        public FakeLocationService(WeatherLocation? location)
        {
            _location = location;
        }

        public Task<WeatherLocation?> GetCurrentLocationAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_location);
    }

    private sealed class FakeNotifier : ISevereWeatherNotifier
    {
        public bool IsSupported => true;
        public List<WeatherAlert> SentAlerts { get; } = [];
        public int TestNotificationsSent { get; private set; }

        public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SendAlertNotificationAsync(WeatherAlert alert, WeatherLocation location, CancellationToken cancellationToken = default)
        {
            SentAlerts.Add(alert);
            return Task.FromResult(true);
        }

        public Task<bool> SendTestNotificationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            TestNotificationsSent++;
            return Task.FromResult(true);
        }
    }

    private sealed class InMemoryPreferencesStore : IPreferencesStore
    {
        private TemperatureUnit _unit = TemperatureUnit.Fahrenheit;
        private WeatherLocation? _location;
        private AlertNotificationSettings _alertSettings = new();
        private HashSet<string> _notifiedIds = new(StringComparer.OrdinalIgnoreCase);

        public TemperatureUnit GetPreferredUnit() => _unit;
        public void SetPreferredUnit(TemperatureUnit unit) => _unit = unit;
        public WeatherLocation? GetSavedLocation() => _location;
        public void SetSavedLocation(WeatherLocation location) => _location = location;
        public AlertNotificationSettings GetAlertSettings() => _alertSettings;
        public void SetAlertSettings(AlertNotificationSettings settings) => _alertSettings = settings;
        public IReadOnlySet<string> GetNotifiedAlertIds() => _notifiedIds;
        public void SaveNotifiedAlertIds(IEnumerable<string> alertIds) => _notifiedIds = new HashSet<string>(alertIds, StringComparer.OrdinalIgnoreCase);
    }
}
