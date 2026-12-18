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
        var repo = new InMemoryLocationRepository();
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);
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
    public async Task MultiLocationSaving_SupportsSavingSwitchingAndRemovingMultipleCities()
    {
        var seattle = new WeatherLocation("Seattle", "WA", "United States", 47.6062, -122.3321);
        var austin = new WeatherLocation("Austin", "TX", "United States", 30.2672, -97.7431);
        var denver = new WeatherLocation("Denver", "CO", "United States", 39.7392, -104.9903);

        var repo = new InMemoryLocationRepository(seattle, isSaved: true);
        var weather = new FakeWeatherService(loc => Task.FromResult(
            SampleWeatherProvider.CreateFallbackForecast(loc) with { IsOfflineFallback = false }));
        var location = new FakeLocationService(null);
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);
        await vm.InitializeAsync();

        Assert.Equal("Seattle", vm.LocationName);
        Assert.True(vm.IsCurrentLocationSaved);
        Assert.Single(vm.SavedLocations);
        Assert.False(vm.ShowSavedLocationsBar);

        // Save two additional cities
        await vm.SaveLocationAsync(austin);
        await vm.SaveLocationAsync(denver);

        Assert.Equal(3, vm.SavedLocations.Count);
        Assert.True(vm.ShowSavedLocationsBar);
        Assert.Equal("SAVED LOCATIONS (3)", vm.SavedLocationsHeader);

        // Switch to Austin from SavedLocations
        var austinItem = vm.SavedLocations.Single(s => s.Name == "Austin");
        await vm.SelectSavedLocationAsync(austinItem);

        Assert.Equal("Austin", vm.LocationName);
        Assert.True(vm.IsCurrentLocationSaved);
        Assert.True(vm.SavedLocations.Single(s => s.Name == "Austin").IsActive);

        // Remove active saved city -> falls back to next remaining saved city
        await vm.RemoveSavedLocationAsync(vm.SavedLocations.Single(s => s.Name == "Austin"));
        Assert.Equal(2, vm.SavedLocations.Count);
        Assert.DoesNotContain(vm.SavedLocations, s => s.Name == "Austin");
        Assert.NotEqual("Austin", vm.LocationName);
    }

    [Fact]
    public async Task InitializeAsync_FallsBackGracefullyWhenServiceFails()
    {
        var weather = new FakeWeatherService(_ => Task.FromException<WeatherForecast>(new HttpRequestException("offline")));
        var location = new FakeLocationService(null);
        var repo = new InMemoryLocationRepository();
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);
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
        var repo = new InMemoryLocationRepository();
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);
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
        var repo = new InMemoryLocationRepository();
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);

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
    public async Task ToggleSaveCurrentLocationAsync_TogglesStarAndPersistsToDatabase()
    {
        var denver = new WeatherLocation("Denver", "CO", "United States", 39.7392, -104.9903);
        var weather = new FakeWeatherService(loc => Task.FromResult(
            SampleWeatherProvider.CreateFallbackForecast(loc) with { IsOfflineFallback = false }));
        var location = new FakeLocationService(denver);
        var repo = new InMemoryLocationRepository();
        var prefs = new InMemoryPreferencesStore();
        var notifier = new FakeNotifier();
        using var monitor = new SevereWeatherAlertMonitor(weather, notifier, prefs);

        var vm = new MainViewModel(weather, location, repo, prefs, notifier, monitor);
        await vm.SelectLocationAsync(denver);

        Assert.False(vm.IsCurrentLocationSaved);
        Assert.Equal("☆", vm.SaveLocationGlyph);

        await vm.ToggleSaveCurrentLocationAsync();
        Assert.True(vm.IsCurrentLocationSaved);
        Assert.Equal("★", vm.SaveLocationGlyph);
        Assert.Single(vm.SavedLocations);

        await vm.ToggleSaveCurrentLocationAsync();
        Assert.False(vm.IsCurrentLocationSaved);
        Assert.Empty(vm.SavedLocations);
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

    private sealed class InMemoryLocationRepository : ILocationRepository
    {
        private sealed record Entry(WeatherLocation Location, bool IsActive, bool IsSaved);
        private readonly List<Entry> _entries = [];

        public InMemoryLocationRepository(WeatherLocation? initial = null, bool isSaved = false)
        {
            if (initial is not null)
            {
                _entries.Add(new Entry(initial, IsActive: true, IsSaved: isSaved));
            }
        }

        public Task<WeatherLocation?> GetActiveLocationAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_entries.OrderByDescending(e => e.IsActive).ThenByDescending(e => e.IsSaved).FirstOrDefault()?.Location);

        public Task SaveActiveLocationAsync(WeatherLocation location, bool markAsSaved = false, CancellationToken cancellationToken = default)
        {
            var existing = FindIndex(location);
            var wasSaved = existing >= 0 && _entries[existing].IsSaved;
            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i] = _entries[i] with { IsActive = false };
            }

            if (existing >= 0)
            {
                _entries.RemoveAt(existing);
            }

            _entries.Insert(0, new Entry(location, IsActive: true, IsSaved: markAsSaved || wasSaved));
            return Task.CompletedTask;
        }

        public Task SaveLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            var existing = FindIndex(location);
            var wasActive = existing >= 0 && _entries[existing].IsActive;
            if (existing >= 0)
            {
                _entries[existing] = new Entry(location, IsActive: wasActive, IsSaved: true);
            }
            else
            {
                _entries.Add(new Entry(location, IsActive: false, IsSaved: true));
            }

            return Task.CompletedTask;
        }

        public Task RemoveSavedLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            var existing = FindIndex(location);
            if (existing >= 0)
            {
                if (_entries[existing].IsActive)
                {
                    _entries[existing] = _entries[existing] with { IsSaved = false };
                }
                else
                {
                    _entries.RemoveAt(existing);
                }
            }

            return Task.CompletedTask;
        }

        public Task<bool> IsLocationSavedAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            var existing = FindIndex(location);
            return Task.FromResult(existing >= 0 && _entries[existing].IsSaved);
        }

        public Task<IReadOnlyList<WeatherLocation>> GetSavedLocationsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WeatherLocation>>(
                _entries.Where(e => e.IsSaved).OrderByDescending(e => e.IsActive).Select(e => e.Location).ToList());

        public Task<IReadOnlyList<WeatherLocation>> GetRecentLocationsAsync(int maxCount = 8, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WeatherLocation>>(
                _entries.OrderByDescending(e => e.IsActive).Take(maxCount).Select(e => e.Location).ToList());

        public Task DeleteLocationAsync(WeatherLocation location, CancellationToken cancellationToken = default)
        {
            var existing = FindIndex(location);
            if (existing >= 0)
            {
                _entries.RemoveAt(existing);
            }

            return Task.CompletedTask;
        }

        private int FindIndex(WeatherLocation location) =>
            _entries.FindIndex(e =>
                Math.Abs(Math.Round(e.Location.Latitude, 4) - Math.Round(location.Latitude, 4)) < 0.0001 &&
                Math.Abs(Math.Round(e.Location.Longitude, 4) - Math.Round(location.Longitude, 4)) < 0.0001);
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
