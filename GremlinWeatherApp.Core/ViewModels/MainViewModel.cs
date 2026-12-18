using System.Collections.ObjectModel;
using System.Globalization;
using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Core.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IWeatherService _weatherService;
    private readonly ILocationService _locationService;
    private readonly ILocationRepository _locationRepository;
    private readonly IPreferencesStore _preferencesStore;
    private readonly ISevereWeatherNotifier _notifier;
    private readonly SevereWeatherAlertMonitor _alertMonitor;
    private readonly SynchronizationContext? _uiContext;

    private WeatherForecast? _forecast;
    private WeatherLocation _activeLocation;
    private TemperatureUnit _unit;
    private AlertNotificationSettings _alertSettings;
    private bool _isLoading;
    private bool _isRefreshing;
    private bool _isSearchOpen;
    private bool _isAlertsPanelOpen;
    private bool _isSearching;
    private bool _isCheckingAlerts;
    private bool _isCurrentLocationSaved;
    private bool _hasStatusBanner;
    private string _statusMessage = string.Empty;
    private string _alertFeedbackMessage = string.Empty;
    private string _searchQuery = string.Empty;
    private bool _initialized;

    public MainViewModel(
        IWeatherService weatherService,
        ILocationService locationService,
        ILocationRepository locationRepository,
        IPreferencesStore preferencesStore,
        ISevereWeatherNotifier notifier,
        SevereWeatherAlertMonitor alertMonitor)
    {
        _weatherService = weatherService;
        _locationService = locationService;
        _locationRepository = locationRepository;
        _preferencesStore = preferencesStore;
        _notifier = notifier;
        _alertMonitor = alertMonitor;
        _uiContext = SynchronizationContext.Current;

        _unit = _preferencesStore.GetPreferredUnit();
        _activeLocation = WeatherLocation.Default;
        _alertSettings = _preferencesStore.GetAlertSettings();

        HourlyForecast = [];
        DailyForecast = [];
        ActiveAlerts = [];
        SearchResults = [];
        SavedLocations = [];
        FeaturedCities = new ObservableCollection<WeatherLocation>(WeatherLocation.FeaturedCities);

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        ToggleUnitCommand = new RelayCommand(ToggleUnit);
        ToggleSearchCommand = new RelayCommand(ToggleSearch);
        ToggleAlertsPanelCommand = new RelayCommand(ToggleAlertsPanel);
        ToggleAlertNotificationsCommand = new AsyncRelayCommand(ToggleAlertNotificationsAsync);
        SetSevereOnlyThresholdCommand = new RelayCommand(() => SetAlertThreshold(AlertNotificationThreshold.SevereAndExtreme));
        SetAllAlertsThresholdCommand = new RelayCommand(() => SetAlertThreshold(AlertNotificationThreshold.AllAlerts));
        CheckAlertsNowCommand = new AsyncRelayCommand(CheckAlertsNowAsync);
        SendTestNotificationCommand = new AsyncRelayCommand(SendTestNotificationAsync);
        SearchCitiesCommand = new AsyncRelayCommand(SearchCitiesAsync);
        SelectLocationCommand = new AsyncRelayCommand<WeatherLocation>(SelectLocationAsync);
        ToggleSaveCurrentLocationCommand = new AsyncRelayCommand(ToggleSaveCurrentLocationAsync);
        SaveLocationCommand = new AsyncRelayCommand<WeatherLocation>(SaveLocationAsync);
        SelectSavedLocationCommand = new AsyncRelayCommand<SavedLocationItemViewModel>(SelectSavedLocationAsync);
        RemoveSavedLocationCommand = new AsyncRelayCommand<SavedLocationItemViewModel>(RemoveSavedLocationAsync);
        UseCurrentLocationCommand = new AsyncRelayCommand(UseCurrentLocationAsync);

        _alertMonitor.AlertsChecked += OnBackgroundAlertsChecked;
    }

    public ObservableCollection<HourlyForecastViewModel> HourlyForecast { get; }
    public ObservableCollection<DailyForecastViewModel> DailyForecast { get; }
    public ObservableCollection<WeatherAlertViewModel> ActiveAlerts { get; }
    public ObservableCollection<WeatherLocation> SearchResults { get; }
    public ObservableCollection<SavedLocationItemViewModel> SavedLocations { get; }
    public ObservableCollection<WeatherLocation> FeaturedCities { get; }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ToggleUnitCommand { get; }
    public RelayCommand ToggleSearchCommand { get; }
    public RelayCommand ToggleAlertsPanelCommand { get; }
    public AsyncRelayCommand ToggleAlertNotificationsCommand { get; }
    public RelayCommand SetSevereOnlyThresholdCommand { get; }
    public RelayCommand SetAllAlertsThresholdCommand { get; }
    public AsyncRelayCommand CheckAlertsNowCommand { get; }
    public AsyncRelayCommand SendTestNotificationCommand { get; }
    public AsyncRelayCommand SearchCitiesCommand { get; }
    public AsyncRelayCommand<WeatherLocation> SelectLocationCommand { get; }
    public AsyncRelayCommand ToggleSaveCurrentLocationCommand { get; }
    public AsyncRelayCommand<WeatherLocation> SaveLocationCommand { get; }
    public AsyncRelayCommand<SavedLocationItemViewModel> SelectSavedLocationCommand { get; }
    public AsyncRelayCommand<SavedLocationItemViewModel> RemoveSavedLocationCommand { get; }
    public AsyncRelayCommand UseCurrentLocationCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        set => SetProperty(ref _isRefreshing, value);
    }

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set => SetProperty(ref _isSearchOpen, value);
    }

    public bool IsAlertsPanelOpen
    {
        get => _isAlertsPanelOpen;
        set => SetProperty(ref _isAlertsPanelOpen, value);
    }

    public bool IsSearching
    {
        get => _isSearching;
        private set => SetProperty(ref _isSearching, value);
    }

    public bool IsCheckingAlerts
    {
        get => _isCheckingAlerts;
        private set => SetProperty(ref _isCheckingAlerts, value);
    }

    public bool HasStatusBanner
    {
        get => _hasStatusBanner;
        private set => SetProperty(ref _hasStatusBanner, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string AlertFeedbackMessage
    {
        get => _alertFeedbackMessage;
        private set
        {
            if (SetProperty(ref _alertFeedbackMessage, value))
            {
                OnPropertyChanged(nameof(HasAlertFeedback));
            }
        }
    }

    public bool HasAlertFeedback => !string.IsNullOrWhiteSpace(AlertFeedbackMessage);

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    SearchResults.Clear();
                    OnPropertyChanged(nameof(HasSearchResults));
                }
            }
        }
    }

    public bool HasSearchResults => SearchResults.Count > 0;
    public bool HasSavedLocations => SavedLocations.Count > 0;
    public bool ShowSavedLocationsBar => SavedLocations.Count > 1;
    public string SavedLocationsHeader => $"SAVED LOCATIONS ({SavedLocations.Count})";

    public bool IsCurrentLocationSaved
    {
        get => _isCurrentLocationSaved;
        private set
        {
            if (SetProperty(ref _isCurrentLocationSaved, value))
            {
                OnPropertyChanged(nameof(SaveLocationGlyph));
                OnPropertyChanged(nameof(SaveLocationTooltip));
            }
        }
    }

    public string SaveLocationGlyph => IsCurrentLocationSaved ? "★" : "☆";
    public string SaveLocationTooltip => IsCurrentLocationSaved ? "Remove from saved locations" : "Save this location";

    public bool HasForecast => _forecast is not null;
    public bool HasActiveAlerts => ActiveAlerts.Count > 0;

    public bool AlertsEnabled => _alertSettings.IsEnabled;
    public bool IsSevereOnlySelected => _alertSettings.Threshold == AlertNotificationThreshold.SevereAndExtreme;
    public bool IsAllAlertsSelected => _alertSettings.Threshold == AlertNotificationThreshold.AllAlerts;

    public string AlertsToggleButtonText => AlertsEnabled ? "Enabled ✓" : "Enable Alerts";

    public string AlertsStatusSummary => AlertsEnabled
        ? $"Monitoring NWS every {_alertSettings.PollIntervalMinutes} min • {(IsSevereOnlySelected ? "Severe & Extreme" : "All Advisories")}"
        : "Off — enable to receive OS alerts for NWS warnings";

    public string AlertBellLabel => HasActiveAlerts
        ? $"🔔 {ActiveAlerts.Count}"
        : "🔔";

    public TemperatureUnit Unit
    {
        get => _unit;
        private set
        {
            if (SetProperty(ref _unit, value))
            {
                _preferencesStore.SetPreferredUnit(value);
                OnPropertyChanged(nameof(UnitToggleLabel));
                ApplyForecastToPresentation();
            }
        }
    }

    public string UnitToggleLabel => Unit == TemperatureUnit.Fahrenheit ? "°F" : "°C";

    public string LocationName => _activeLocation.Name;
    public string LocationSubtitle => _activeLocation.Subtitle;

    public string CurrentTemperatureDisplay =>
        _forecast is null ? "--°" : WeatherConditionMapper.FormatTemperature(_forecast.Current.TemperatureC, Unit);

    public string ConditionDescription =>
        _forecast?.Current.Condition.Description ?? "Loading forecast…";

    public string ConditionGlyph =>
        _forecast?.Current.Condition.IconGlyph ?? "🌙";

    public string FeelsLikeAndRangeDisplay
    {
        get
        {
            if (_forecast is null)
            {
                return string.Empty;
            }

            var feels = WeatherConditionMapper.FormatTemperature(_forecast.Current.FeelsLikeC, Unit);
            if (_forecast.Daily.Count > 0)
            {
                var today = _forecast.Daily[0];
                var high = WeatherConditionMapper.FormatTemperature(today.HighC, Unit);
                var low = WeatherConditionMapper.FormatTemperature(today.LowC, Unit);
                return $"Feels like {feels}  •  H: {high}  L: {low}";
            }

            return $"Feels like {feels}";
        }
    }

    public string UpdatedDisplay
    {
        get
        {
            if (_forecast is null)
            {
                return "Updating…";
            }

            var timeText = _forecast.Current.ObservedAt.ToString("h:mm tt", CultureInfo.InvariantCulture);
            return _forecast.IsOfflineFallback
                ? $"Offline preview • {timeText}"
                : $"NWS • {timeText}";
        }
    }

    public string HumidityDisplay =>
        _forecast is null ? "--%" : $"{_forecast.Current.HumidityPercent}%";

    public string HumidityNote =>
        _forecast is null ? string.Empty : WeatherConditionMapper.GetHumidityDescription(_forecast.Current.HumidityPercent);

    public string WindDisplay =>
        _forecast is null ? "--" : WeatherConditionMapper.FormatWindSpeed(_forecast.Current.WindSpeedKmh, Unit);

    public string WindDirectionNote
    {
        get
        {
            if (_forecast is null)
            {
                return string.Empty;
            }

            if (_forecast.Current.WindSpeedKmh < 1.0 ||
                string.Equals(_forecast.Current.WindDirection, "Calm", StringComparison.OrdinalIgnoreCase))
            {
                return "Calm winds";
            }

            return $"From {_forecast.Current.WindDirection}";
        }
    }

    public string DewPointDisplay =>
        _forecast?.Current.DewPointC is double dp
            ? WeatherConditionMapper.FormatTemperature(dp, Unit)
            : "--°";

    public string DewPointNote =>
        _forecast?.Current.DewPointC is double dp
            ? WeatherConditionMapper.GetDewPointDescription(dp)
            : "Not reported";

    public string PrecipChanceDisplay =>
        _forecast is null ? "--%" : $"{_forecast.Current.PrecipitationChancePercent}%";

    public string PressureNote =>
        _forecast?.Current.SurfacePressureHpa is double hpa
            ? $"{Math.Round(hpa):0} hPa"
            : "Current hour chance";

    public string SunriseDisplay =>
        _forecast?.Current.Sunrise?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "--:--";

    public string SunsetDisplay =>
        _forecast?.Current.Sunset?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "--:--";

    public string DetailedForecast => _forecast?.Current.DetailedForecast ?? string.Empty;
    public bool HasDetailedForecast => !string.IsNullOrWhiteSpace(DetailedForecast);

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        var storedLocation = await _locationRepository.GetActiveLocationAsync();
        if (storedLocation is null)
        {
            var legacyLocation = _preferencesStore.GetSavedLocation();
            if (legacyLocation is not null)
            {
                await _locationRepository.SaveActiveLocationAsync(legacyLocation, markAsSaved: true);
                storedLocation = legacyLocation;
            }
        }

        if (storedLocation is not null)
        {
            _activeLocation = storedLocation;
            OnPropertyChanged(nameof(LocationName));
            OnPropertyChanged(nameof(LocationSubtitle));
        }

        await RefreshSavedLocationsAsync();
        await LoadForecastAsync(_activeLocation, showFullLoader: true);

        if (_alertSettings.IsEnabled)
        {
            _alertMonitor.StartPeriodicMonitoring(() => _activeLocation);
        }
    }

    public async Task RefreshAsync()
    {
        try
        {
            await LoadForecastAsync(_activeLocation, showFullLoader: _forecast is null);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    public void ToggleUnit()
    {
        Unit = Unit == TemperatureUnit.Fahrenheit
            ? TemperatureUnit.Celsius
            : TemperatureUnit.Fahrenheit;
    }

    public void ToggleSearch()
    {
        IsSearchOpen = !IsSearchOpen;
        if (IsSearchOpen)
        {
            IsAlertsPanelOpen = false;
        }
        else
        {
            SearchQuery = string.Empty;
            SearchResults.Clear();
            OnPropertyChanged(nameof(HasSearchResults));
        }
    }

    public void ToggleAlertsPanel()
    {
        IsAlertsPanelOpen = !IsAlertsPanelOpen;
        if (IsAlertsPanelOpen)
        {
            IsSearchOpen = false;
        }
    }

    public async Task ToggleAlertNotificationsAsync()
    {
        if (!_alertSettings.IsEnabled)
        {
            var granted = await _notifier.RequestPermissionAsync();
            if (!granted)
            {
                AlertFeedbackMessage = "Notification permission was denied or unavailable on this device.";
                return;
            }

            _alertSettings = _alertSettings with { IsEnabled = true };
            _preferencesStore.SetAlertSettings(_alertSettings);
            RaiseAlertSettingsChanged();

            AlertFeedbackMessage = $"Severe weather alerts enabled for {_activeLocation.DisplayName}.";
            _alertMonitor.StartPeriodicMonitoring(() => _activeLocation);
            await CheckAlertsNowAsync();
        }
        else
        {
            _alertSettings = _alertSettings with { IsEnabled = false };
            _preferencesStore.SetAlertSettings(_alertSettings);
            _alertMonitor.StopPeriodicMonitoring();
            RaiseAlertSettingsChanged();
            AlertFeedbackMessage = "Severe weather notifications paused.";
        }
    }

    public void SetAlertThreshold(AlertNotificationThreshold threshold)
    {
        if (_alertSettings.Threshold == threshold)
        {
            return;
        }

        _alertSettings = _alertSettings with { Threshold = threshold };
        _preferencesStore.SetAlertSettings(_alertSettings);
        RaiseAlertSettingsChanged();

        AlertFeedbackMessage = threshold == AlertNotificationThreshold.SevereAndExtreme
            ? "Alert filter set to Severe & Extreme warnings."
            : "Alert filter set to all NWS advisories, watches, and warnings.";
    }

    public async Task CheckAlertsNowAsync()
    {
        try
        {
            IsCheckingAlerts = true;
            var result = await _alertMonitor.CheckAndNotifyAsync(_activeLocation);
            ApplyActiveAlerts(result.ActiveAlerts);

            if (result.ActiveAlerts.Count == 0)
            {
                AlertFeedbackMessage = $"No active NWS alerts for {_activeLocation.DisplayName}.";
            }
            else if (result.NotificationsSent > 0)
            {
                AlertFeedbackMessage = $"Found {result.ActiveAlerts.Count} active alert(s) and sent {result.NotificationsSent} push notification(s).";
            }
            else
            {
                AlertFeedbackMessage = $"Found {result.ActiveAlerts.Count} active NWS alert(s) for {_activeLocation.DisplayName}.";
            }
        }
        catch
        {
            AlertFeedbackMessage = "Unable to check NWS alerts right now. Verify your internet connection.";
        }
        finally
        {
            IsCheckingAlerts = false;
        }
    }

    public async Task SendTestNotificationAsync()
    {
        var granted = await _notifier.RequestPermissionAsync();
        if (!granted)
        {
            AlertFeedbackMessage = "Notification permission was denied or unavailable (note: on Windows, unpackaged notifications require running non-elevated).";
            return;
        }

        var sent = await _notifier.SendTestNotificationAsync(_activeLocation);
        AlertFeedbackMessage = sent
            ? $"Test severe weather notification sent for {_activeLocation.DisplayName}!"
            : "Could not display a system notification on this device.";
    }

    public async Task SearchCitiesAsync()
    {
        var query = SearchQuery.Trim();
        if (query.Length < 2)
        {
            SearchResults.Clear();
            OnPropertyChanged(nameof(HasSearchResults));
            return;
        }

        try
        {
            IsSearching = true;
            var results = await _weatherService.SearchLocationsAsync(query);
            SearchResults.Clear();
            foreach (var loc in results)
            {
                SearchResults.Add(loc);
            }

            if (SearchResults.Count == 0)
            {
                ShowBanner($"No U.S. cities found matching \"{query}\".");
            }
            else
            {
                ClearBanner();
            }
        }
        catch
        {
            SearchResults.Clear();
            ShowBanner("Could not search U.S. cities right now. Pick a featured city below.");
        }
        finally
        {
            IsSearching = false;
            OnPropertyChanged(nameof(HasSearchResults));
        }
    }

    public async Task SelectLocationAsync(WeatherLocation? location)
    {
        if (location is null)
        {
            return;
        }

        _activeLocation = location;
        await _locationRepository.SaveActiveLocationAsync(location, markAsSaved: false);
        await RefreshSavedLocationsAsync();

        IsSearchOpen = false;
        SearchQuery = string.Empty;
        SearchResults.Clear();
        OnPropertyChanged(nameof(HasSearchResults));
        OnPropertyChanged(nameof(LocationName));
        OnPropertyChanged(nameof(LocationSubtitle));

        await LoadForecastAsync(location, showFullLoader: true);
    }

    public async Task ToggleSaveCurrentLocationAsync()
    {
        if (IsCurrentLocationSaved)
        {
            await _locationRepository.RemoveSavedLocationAsync(_activeLocation);
        }
        else
        {
            await _locationRepository.SaveActiveLocationAsync(_activeLocation, markAsSaved: true);
        }

        await RefreshSavedLocationsAsync();
    }

    public async Task SaveLocationAsync(WeatherLocation? location)
    {
        if (location is null)
        {
            return;
        }

        await _locationRepository.SaveLocationAsync(location);
        await RefreshSavedLocationsAsync();
    }

    public async Task SelectSavedLocationAsync(SavedLocationItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        await SelectLocationAsync(item.Location);
    }

    public async Task RemoveSavedLocationAsync(SavedLocationItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var wasActive = CoordinatesMatch(item.Location, _activeLocation);
        await _locationRepository.RemoveSavedLocationAsync(item.Location);
        await RefreshSavedLocationsAsync();

        if (wasActive && SavedLocations.Count > 0)
        {
            await SelectLocationAsync(SavedLocations[0].Location);
        }
    }

    public async Task UseCurrentLocationAsync()
    {
        try
        {
            IsLoading = true;
            ClearBanner();

            var detected = await _locationService.GetCurrentLocationAsync();
            if (detected is null)
            {
                ShowBanner("Location access unavailable. Showing your selected city instead.");
                return;
            }

            await SelectLocationAsync(detected);
        }
        catch
        {
            ShowBanner("Unable to determine your GPS location right now.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadForecastAsync(WeatherLocation location, bool showFullLoader)
    {
        try
        {
            if (showFullLoader)
            {
                IsLoading = true;
            }

            ClearBanner();
            var forecastTask = _weatherService.GetForecastAsync(location);
            var alertsTask = TryCheckAlertsAsync(location);

            await Task.WhenAll(forecastTask, alertsTask);

            _forecast = forecastTask.Result;
            _activeLocation = _forecast.Location;
            await _locationRepository.SaveActiveLocationAsync(_activeLocation, markAsSaved: false);
            await RefreshSavedLocationsAsync();
            ApplyForecastToPresentation();

            if (alertsTask.Result is not null)
            {
                ApplyActiveAlerts(alertsTask.Result.ActiveAlerts);
            }
        }
        catch (UnsupportedLocationException ex)
        {
            if (_forecast is null)
            {
                _forecast = SampleWeatherProvider.CreateFallbackForecast(location);
                ApplyForecastToPresentation();
            }

            ApplyActiveAlerts([]);
            ShowBanner(ex.Message);
        }
        catch
        {
            _forecast = SampleWeatherProvider.CreateFallbackForecast(location);
            ApplyForecastToPresentation();
            ShowBanner("Live NWS weather unavailable — showing offline sample forecast. Pull down or tap refresh to retry.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task<AlertCheckResult?> TryCheckAlertsAsync(WeatherLocation location)
    {
        try
        {
            return await _alertMonitor.CheckAndNotifyAsync(location);
        }
        catch
        {
            return null;
        }
    }

    private void OnBackgroundAlertsChecked(object? sender, AlertCheckResult result)
    {
        if (_uiContext is not null)
        {
            _uiContext.Post(_ => ApplyActiveAlerts(result.ActiveAlerts), null);
        }
        else
        {
            ApplyActiveAlerts(result.ActiveAlerts);
        }
    }

    private void ApplyActiveAlerts(IReadOnlyList<WeatherAlert> alerts)
    {
        ActiveAlerts.Clear();
        foreach (var alert in alerts)
        {
            ActiveAlerts.Add(new WeatherAlertViewModel(alert));
        }

        OnPropertyChanged(nameof(HasActiveAlerts));
        OnPropertyChanged(nameof(AlertBellLabel));
    }

    private async Task RefreshSavedLocationsAsync()
    {
        var saved = await _locationRepository.GetSavedLocationsAsync();
        SavedLocations.Clear();
        foreach (var loc in saved)
        {
            SavedLocations.Add(new SavedLocationItemViewModel(loc, CoordinatesMatch(loc, _activeLocation)));
        }

        IsCurrentLocationSaved = await _locationRepository.IsLocationSavedAsync(_activeLocation);
        OnPropertyChanged(nameof(HasSavedLocations));
        OnPropertyChanged(nameof(ShowSavedLocationsBar));
        OnPropertyChanged(nameof(SavedLocationsHeader));
    }

    private static bool CoordinatesMatch(WeatherLocation a, WeatherLocation b) =>
        Math.Abs(Math.Round(a.Latitude, 4) - Math.Round(b.Latitude, 4)) < 0.0001 &&
        Math.Abs(Math.Round(a.Longitude, 4) - Math.Round(b.Longitude, 4)) < 0.0001;

    private void RaiseAlertSettingsChanged()
    {
        OnPropertyChanged(nameof(AlertsEnabled));
        OnPropertyChanged(nameof(IsSevereOnlySelected));
        OnPropertyChanged(nameof(IsAllAlertsSelected));
        OnPropertyChanged(nameof(AlertsToggleButtonText));
        OnPropertyChanged(nameof(AlertsStatusSummary));
    }

    private void ApplyForecastToPresentation()
    {
        HourlyForecast.Clear();
        DailyForecast.Clear();

        if (_forecast is not null)
        {
            foreach (var hour in _forecast.Hourly)
            {
                HourlyForecast.Add(new HourlyForecastViewModel(hour, Unit));
            }

            if (_forecast.Daily.Count > 0)
            {
                var weekMin = _forecast.Daily.Min(d => d.LowC);
                var weekMax = _forecast.Daily.Max(d => d.HighC);
                foreach (var day in _forecast.Daily)
                {
                    DailyForecast.Add(new DailyForecastViewModel(day, Unit, weekMin, weekMax));
                }
            }
        }

        OnPropertyChanged(nameof(HasForecast));
        OnPropertyChanged(nameof(LocationName));
        OnPropertyChanged(nameof(LocationSubtitle));
        OnPropertyChanged(nameof(CurrentTemperatureDisplay));
        OnPropertyChanged(nameof(ConditionDescription));
        OnPropertyChanged(nameof(ConditionGlyph));
        OnPropertyChanged(nameof(FeelsLikeAndRangeDisplay));
        OnPropertyChanged(nameof(UpdatedDisplay));
        OnPropertyChanged(nameof(HumidityDisplay));
        OnPropertyChanged(nameof(HumidityNote));
        OnPropertyChanged(nameof(WindDisplay));
        OnPropertyChanged(nameof(WindDirectionNote));
        OnPropertyChanged(nameof(DewPointDisplay));
        OnPropertyChanged(nameof(DewPointNote));
        OnPropertyChanged(nameof(PrecipChanceDisplay));
        OnPropertyChanged(nameof(PressureNote));
        OnPropertyChanged(nameof(SunriseDisplay));
        OnPropertyChanged(nameof(SunsetDisplay));
        OnPropertyChanged(nameof(DetailedForecast));
        OnPropertyChanged(nameof(HasDetailedForecast));
    }

    private void ShowBanner(string message)
    {
        StatusMessage = message;
        HasStatusBanner = true;
    }

    private void ClearBanner()
    {
        StatusMessage = string.Empty;
        HasStatusBanner = false;
    }
}
