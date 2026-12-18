using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

public sealed class UnsupportedLocationException : Exception
{
    public UnsupportedLocationException(string message) : base(message)
    {
    }
}

public sealed class NationalWeatherService : IWeatherService
{
    private const string PointsBaseUrl = "https://api.weather.gov/points";
    private const string AlertsBaseUrl = "https://api.weather.gov/alerts/active";
    private const string NominatimBaseUrl = "https://nominatim.openstreetmap.org/search";

    public const string DefaultUserAgent = "GremlinWeatherApp/1.0 (https://github.com/gremlinweatherapp; weather@gremlinweather.app)";

    private readonly HttpClient _httpClient;

    public NationalWeatherService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<WeatherForecast> GetForecastAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        var lat = location.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        var lon = location.Longitude.ToString("0.####", CultureInfo.InvariantCulture);

        var pointsUrl = $"{PointsBaseUrl}/{lat},{lon}";
        var points = await GetJsonAsync<NwsPointsResponse>(pointsUrl, cancellationToken, allow404AsUnsupported: true);

        var props = points?.Properties
            ?? throw new InvalidOperationException("NWS /points response did not contain location metadata.");

        if (string.IsNullOrWhiteSpace(props.ForecastHourly) || string.IsNullOrWhiteSpace(props.Forecast))
        {
            throw new InvalidOperationException("NWS /points response did not include forecast URLs.");
        }

        // Enrich generic GPS location names using NWS relativeLocation metadata
        var resolvedLocation = ResolveLocation(location, props.RelativeLocation?.Properties);

        // Fetch hourly forecast, 7-day period forecast, and latest live station observation in parallel
        var hourlyTask = GetJsonAsync<NwsForecastResponse>(props.ForecastHourly, cancellationToken);
        var dailyTask = GetJsonAsync<NwsForecastResponse>(props.Forecast, cancellationToken);
        var obsTask = TryGetLatestObservationAsync(props.ObservationStations, cancellationToken);

        await Task.WhenAll(hourlyTask, dailyTask, obsTask);

        var hourlyPeriods = hourlyTask.Result?.Properties?.Periods ?? [];
        var dailyPeriods = dailyTask.Result?.Properties?.Periods ?? [];
        var latestObs = obsTask.Result;

        if (hourlyPeriods.Count == 0 && dailyPeriods.Count == 0)
        {
            throw new InvalidOperationException("NWS forecast endpoints returned no forecast periods.");
        }

        return MapForecast(resolvedLocation, hourlyPeriods, dailyPeriods, latestObs);
    }

    public async Task<IReadOnlyList<WeatherAlert>> GetActiveAlertsAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        var lat = location.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        var lon = location.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        var url = $"{AlertsBaseUrl}?point={lat},{lon}";

        using var request = CreateRequest(url, "application/geo+json");
        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<NwsAlertsResponse>(cancellationToken);
        if (dto?.Features is null || dto.Features.Count == 0)
        {
            return [];
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var alerts = new List<WeatherAlert>();

        foreach (var feature in dto.Features)
        {
            var props = feature.Properties;
            if (props is null || string.IsNullOrWhiteSpace(props.Event))
            {
                continue;
            }

            var expires = ParseDateTimeOffset(props.Expires);
            if (expires.HasValue && expires.Value <= nowUtc)
            {
                continue;
            }

            var effective = ParseDateTimeOffset(props.Effective);
            var id = !string.IsNullOrWhiteSpace(props.Id)
                ? props.Id
                : !string.IsNullOrWhiteSpace(feature.Id)
                    ? feature.Id
                    : $"{props.Event}-{effective?.ToUnixTimeSeconds() ?? 0}";

            var headline = !string.IsNullOrWhiteSpace(props.Headline)
                ? props.Headline.Trim()
                : $"{props.Event.Trim()} in effect";

            alerts.Add(new WeatherAlert(
                Id: id,
                Event: props.Event.Trim(),
                Severity: WeatherAlert.ParseSeverity(props.Severity),
                Urgency: string.IsNullOrWhiteSpace(props.Urgency) ? "Unknown" : props.Urgency.Trim(),
                Headline: headline,
                Description: (props.Description ?? string.Empty).Trim(),
                Instruction: string.IsNullOrWhiteSpace(props.Instruction) ? null : props.Instruction.Trim(),
                AreaDescription: string.IsNullOrWhiteSpace(props.AreaDesc) ? null : props.AreaDesc.Trim(),
                SenderName: string.IsNullOrWhiteSpace(props.SenderName) ? null : props.SenderName.Trim(),
                Effective: effective,
                Expires: expires));
        }

        return alerts
            .OrderByDescending(a => a.Severity)
            .ThenBy(a => a.Expires ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    public async Task<IReadOnlyList<WeatherLocation>> SearchLocationsAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var trimmed = query?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 2)
        {
            return [];
        }

        try
        {
            var encoded = Uri.EscapeDataString(trimmed);
            var url = $"{NominatimBaseUrl}?q={encoded}&countrycodes=us&format=json&addressdetails=1&limit=6";

            using var request = CreateRequest(url, "application/json");
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var places = await response.Content.ReadFromJsonAsync<List<NominatimPlace>>(cancellationToken);
                if (places is { Count: > 0 })
                {
                    var mapped = new List<WeatherLocation>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var p in places)
                    {
                        if (!double.TryParse(p.Lat, CultureInfo.InvariantCulture, out var lat) ||
                            !double.TryParse(p.Lon, CultureInfo.InvariantCulture, out var lon))
                        {
                            continue;
                        }

                        var cityName = p.Address?.City
                            ?? p.Address?.Town
                            ?? p.Address?.Village
                            ?? p.Address?.Municipality
                            ?? p.Name
                            ?? p.DisplayName?.Split(',')[0].Trim()
                            ?? trimmed;

                        var state = p.Address?.State;
                        var key = $"{cityName}|{state}";
                        if (!seen.Add(key))
                        {
                            continue;
                        }

                        mapped.Add(new WeatherLocation(cityName, state, "United States", lat, lon));
                    }

                    if (mapped.Count > 0)
                    {
                        return mapped;
                    }
                }
            }
        }
        catch
        {
            // Fall through to local U.S. city catalog matching
        }

        return WeatherLocation.BuiltInUsCities
            .Where(c =>
                c.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                (c.Region?.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ?? false))
            .Take(6)
            .ToList();
    }

    private async Task<NwsObservationProperties?> TryGetLatestObservationAsync(
        string? stationsUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(stationsUrl))
        {
            return null;
        }

        try
        {
            var stations = await GetJsonAsync<NwsStationsResponse>(stationsUrl, cancellationToken);
            var firstStationId = stations?.Features?.FirstOrDefault()?.Properties?.StationIdentifier
                ?? stations?.ObservationStations?.FirstOrDefault()?.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

            if (string.IsNullOrWhiteSpace(firstStationId))
            {
                return null;
            }

            var latestUrl = $"https://api.weather.gov/stations/{Uri.EscapeDataString(firstStationId)}/observations/latest";
            var obs = await GetJsonAsync<NwsObservationResponse>(latestUrl, cancellationToken);
            return obs?.Properties;
        }
        catch
        {
            // Live station observation is an enrichment; hourly forecast alone still provides full weather data.
            return null;
        }
    }

    private async Task<T?> GetJsonAsync<T>(
        string url,
        CancellationToken cancellationToken,
        bool allow404AsUnsupported = false)
    {
        using var request = CreateRequest(url, "application/geo+json");
        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (allow404AsUnsupported && response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new UnsupportedLocationException(
                "National Weather Service forecasts are available for U.S. locations only.");
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static HttpRequestMessage CreateRequest(string url, string acceptMediaType)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Accept", acceptMediaType);
        return request;
    }

    private static WeatherLocation ResolveLocation(WeatherLocation original, NwsRelativeLocationProps? rel)
    {
        if (rel is null)
        {
            return original;
        }

        var useNwsName = string.IsNullOrWhiteSpace(original.Name)
            || original.Name.Equals("Current Location", StringComparison.OrdinalIgnoreCase);

        var name = useNwsName && !string.IsNullOrWhiteSpace(rel.City) ? rel.City : original.Name;
        var region = !string.IsNullOrWhiteSpace(rel.State) ? rel.State : original.Region;

        return original with
        {
            Name = name,
            Region = region,
            Country = "United States"
        };
    }

    private static WeatherForecast MapForecast(
        WeatherLocation location,
        IReadOnlyList<NwsForecastPeriod> hourlyPeriods,
        IReadOnlyList<NwsForecastPeriod> dailyPeriods,
        NwsObservationProperties? latestObs)
    {
        var firstHour = hourlyPeriods.FirstOrDefault();
        var firstDaily = dailyPeriods.FirstOrDefault();

        var referenceOffset = ParseDateTimeOffset(firstHour?.StartTime)
            ?? ParseDateTimeOffset(firstDaily?.StartTime)
            ?? DateTimeOffset.Now;

        var utcOffset = referenceOffset.Offset;
        var observedLocal = referenceOffset.DateTime;

        if (latestObs?.Timestamp is not null &&
            DateTimeOffset.TryParse(latestObs.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var obsDto))
        {
            observedLocal = obsDto.ToOffset(utcOffset).DateTime;
        }

        var hourlyItems = BuildHourlyForecast(hourlyPeriods);
        var dailyItems = BuildDailyForecast(dailyPeriods, hourlyItems);

        // Prefer live station observation metrics when present, falling back cleanly to current NWS hourly period
        var fallbackTempC = firstHour is not null
            ? WeatherConditionMapper.ToCelsius(firstHour.Temperature, firstHour.TemperatureUnit)
            : firstDaily is not null
                ? WeatherConditionMapper.ToCelsius(firstDaily.Temperature, firstDaily.TemperatureUnit)
                : 0;

        var tempC = latestObs?.Temperature?.Value is double obsTemp
            ? WeatherConditionMapper.ToCelsius(obsTemp, latestObs.Temperature.UnitCode)
            : fallbackTempC;

        var humidity = latestObs?.RelativeHumidity?.Value is double obsRh
            ? (int)Math.Clamp(Math.Round(obsRh), 0, 100)
            : firstHour?.RelativeHumidity?.Value is double hourRh
                ? (int)Math.Clamp(Math.Round(hourRh), 0, 100)
                : 0;

        var windKmh = latestObs?.WindSpeed?.Value is double obsWind
            ? WeatherConditionMapper.ConvertObservationWindToKmh(obsWind, latestObs.WindSpeed.UnitCode)
            : WeatherConditionMapper.ParseNwsWindSpeedKmh(firstHour?.WindSpeed ?? firstDaily?.WindSpeed);

        var windDir = latestObs?.WindDirection?.Value is double obsDeg
            ? WeatherConditionMapper.GetWindCompass(obsDeg)
            : !string.IsNullOrWhiteSpace(firstHour?.WindDirection)
                ? firstHour.WindDirection
                : firstDaily?.WindDirection ?? "Calm";

        double? dewPointC = latestObs?.Dewpoint?.Value is double obsDew
            ? WeatherConditionMapper.ToCelsius(obsDew, latestObs.Dewpoint.UnitCode)
            : firstHour?.Dewpoint?.Value is double hourDew
                ? WeatherConditionMapper.ToCelsius(hourDew, firstHour.Dewpoint.UnitCode)
                : null;

        double? pressureHpa = null;
        if (latestObs?.BarometricPressure?.Value is double rawPressure)
        {
            var isPascals = string.IsNullOrWhiteSpace(latestObs.BarometricPressure.UnitCode)
                || (latestObs.BarometricPressure.UnitCode.Contains("Pa", StringComparison.OrdinalIgnoreCase)
                    && !latestObs.BarometricPressure.UnitCode.Contains("hPa", StringComparison.OrdinalIgnoreCase));
            pressureHpa = isPascals ? rawPressure / 100.0 : rawPressure;
        }

        double feelsLikeC;
        if (latestObs?.WindChill?.Value is double wc)
        {
            feelsLikeC = WeatherConditionMapper.ToCelsius(wc, latestObs.WindChill.UnitCode);
        }
        else if (latestObs?.HeatIndex?.Value is double hi)
        {
            feelsLikeC = WeatherConditionMapper.ToCelsius(hi, latestObs.HeatIndex.UnitCode);
        }
        else
        {
            feelsLikeC = WeatherConditionMapper.ComputeApparentTemperatureC(tempC, humidity, windKmh);
        }

        var isDay = firstHour?.IsDaytime ?? firstDaily?.IsDaytime ?? (observedLocal.Hour is >= 7 and < 19);
        var conditionText = !string.IsNullOrWhiteSpace(latestObs?.TextDescription)
            ? latestObs.TextDescription
            : firstHour?.ShortForecast ?? firstDaily?.ShortForecast ?? "Fair";
        var conditionIcon = latestObs?.Icon ?? firstHour?.Icon ?? firstDaily?.Icon;

        var precipChance = (int)Math.Clamp(
            Math.Round(firstHour?.ProbabilityOfPrecipitation?.Value
                ?? firstDaily?.ProbabilityOfPrecipitation?.Value
                ?? 0),
            0,
            100);

        var todayDate = DateOnly.FromDateTime(observedLocal);
        var (sunrise, sunset) = SolarCalculator.CalculateSunriseSunset(
            location.Latitude,
            location.Longitude,
            todayDate,
            utcOffset);

        var current = new CurrentWeather(
            TemperatureC: tempC,
            FeelsLikeC: feelsLikeC,
            HumidityPercent: humidity,
            WindSpeedKmh: windKmh,
            WindDirection: windDir,
            SurfacePressureHpa: pressureHpa,
            DewPointC: dewPointC,
            PrecipitationChancePercent: precipChance,
            Condition: WeatherConditionMapper.FromNwsForecast(conditionText, conditionIcon, isDay),
            ObservedAt: observedLocal,
            Sunrise: sunrise,
            Sunset: sunset,
            DetailedForecast: firstDaily?.DetailedForecast);

        return new WeatherForecast(
            Location: location,
            Current: current,
            Hourly: hourlyItems,
            Daily: dailyItems,
            FetchedAtUtc: DateTime.UtcNow,
            IsOfflineFallback: false);
    }

    private static IReadOnlyList<HourlyForecastItem> BuildHourlyForecast(IReadOnlyList<NwsForecastPeriod> periods)
    {
        const int maxHours = 18;
        var items = new List<HourlyForecastItem>(Math.Min(maxHours, periods.Count));

        for (var i = 0; i < periods.Count && items.Count < maxHours; i++)
        {
            var p = periods[i];
            var start = ParseDateTimeOffset(p.StartTime);
            var localTime = start?.DateTime ?? DateTime.Now.AddHours(i);
            var tempC = WeatherConditionMapper.ToCelsius(p.Temperature, p.TemperatureUnit);
            var precip = (int)Math.Clamp(Math.Round(p.ProbabilityOfPrecipitation?.Value ?? 0), 0, 100);

            items.Add(new HourlyForecastItem(
                Time: localTime,
                TemperatureC: tempC,
                PrecipitationProbability: precip,
                Condition: WeatherConditionMapper.FromNwsForecast(p.ShortForecast, p.Icon, p.IsDaytime),
                IsCurrentHour: items.Count == 0));
        }

        return items;
    }

    private static IReadOnlyList<DailyForecastItem> BuildDailyForecast(
        IReadOnlyList<NwsForecastPeriod> periods,
        IReadOnlyList<HourlyForecastItem> hourlyItems)
    {
        var grouped = new List<(DateOnly Date, List<NwsForecastPeriod> Periods)>();
        var byDate = new Dictionary<DateOnly, List<NwsForecastPeriod>>();

        foreach (var p in periods)
        {
            var start = ParseDateTimeOffset(p.StartTime);
            if (!start.HasValue)
            {
                continue;
            }

            var date = DateOnly.FromDateTime(start.Value.DateTime);
            if (!byDate.TryGetValue(date, out var list))
            {
                list = [];
                byDate[date] = list;
                grouped.Add((date, list));
            }

            list.Add(p);
        }

        const int maxDays = 7;
        var items = new List<DailyForecastItem>(Math.Min(maxDays, grouped.Count));

        for (var i = 0; i < grouped.Count && items.Count < maxDays; i++)
        {
            var (date, dayPeriods) = grouped[i];
            var tempsC = dayPeriods
                .Select(p => WeatherConditionMapper.ToCelsius(p.Temperature, p.TemperatureUnit))
                .ToList();

            // If today only has one 12-hour NWS period remaining (e.g. "Tonight"), blend in today's hourly range
            if (i == 0 && dayPeriods.Count == 1)
            {
                var todayHourlyTemps = hourlyItems
                    .Where(h => DateOnly.FromDateTime(h.Time) == date)
                    .Select(h => h.TemperatureC);
                tempsC.AddRange(todayHourlyTemps);
            }

            var highC = tempsC.Max();
            var lowC = tempsC.Min();

            var precipMax = dayPeriods
                .Select(p => (int)Math.Clamp(Math.Round(p.ProbabilityOfPrecipitation?.Value ?? 0), 0, 100))
                .DefaultIfEmpty(0)
                .Max();

            var representative = dayPeriods.FirstOrDefault(p => p.IsDaytime) ?? dayPeriods[0];

            items.Add(new DailyForecastItem(
                Date: date,
                HighC: highC,
                LowC: lowC,
                PrecipitationProbabilityMax: precipMax,
                Condition: WeatherConditionMapper.FromNwsForecast(
                    representative.ShortForecast,
                    representative.Icon,
                    representative.IsDaytime),
                IsToday: i == 0,
                DetailedForecast: representative.DetailedForecast));
        }

        return items;
    }

    private static DateTimeOffset? ParseDateTimeOffset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : null;
    }

    // NWS GeoJSON DTOs
    private sealed class NwsPointsResponse
    {
        [JsonPropertyName("properties")]
        public NwsPointsProperties? Properties { get; set; }
    }

    private sealed class NwsPointsProperties
    {
        [JsonPropertyName("forecast")]
        public string? Forecast { get; set; }

        [JsonPropertyName("forecastHourly")]
        public string? ForecastHourly { get; set; }

        [JsonPropertyName("observationStations")]
        public string? ObservationStations { get; set; }

        [JsonPropertyName("relativeLocation")]
        public NwsRelativeLocation? RelativeLocation { get; set; }
    }

    private sealed class NwsRelativeLocation
    {
        [JsonPropertyName("properties")]
        public NwsRelativeLocationProps? Properties { get; set; }
    }

    private sealed class NwsRelativeLocationProps
    {
        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("state")]
        public string? State { get; set; }
    }

    private sealed class NwsForecastResponse
    {
        [JsonPropertyName("properties")]
        public NwsForecastProperties? Properties { get; set; }
    }

    private sealed class NwsForecastProperties
    {
        [JsonPropertyName("periods")]
        public List<NwsForecastPeriod>? Periods { get; set; }
    }

    private sealed class NwsForecastPeriod
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("startTime")]
        public string? StartTime { get; set; }

        [JsonPropertyName("isDaytime")]
        public bool IsDaytime { get; set; }

        [JsonPropertyName("temperature")]
        public double Temperature { get; set; }

        [JsonPropertyName("temperatureUnit")]
        public string? TemperatureUnit { get; set; }

        [JsonPropertyName("probabilityOfPrecipitation")]
        public NwsQuantitativeValue? ProbabilityOfPrecipitation { get; set; }

        [JsonPropertyName("dewpoint")]
        public NwsQuantitativeValue? Dewpoint { get; set; }

        [JsonPropertyName("relativeHumidity")]
        public NwsQuantitativeValue? RelativeHumidity { get; set; }

        [JsonPropertyName("windSpeed")]
        public string? WindSpeed { get; set; }

        [JsonPropertyName("windDirection")]
        public string? WindDirection { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("shortForecast")]
        public string? ShortForecast { get; set; }

        [JsonPropertyName("detailedForecast")]
        public string? DetailedForecast { get; set; }
    }

    private sealed class NwsStationsResponse
    {
        [JsonPropertyName("features")]
        public List<NwsStationFeature>? Features { get; set; }

        [JsonPropertyName("observationStations")]
        public List<string>? ObservationStations { get; set; }
    }

    private sealed class NwsStationFeature
    {
        [JsonPropertyName("properties")]
        public NwsStationProps? Properties { get; set; }
    }

    private sealed class NwsStationProps
    {
        [JsonPropertyName("stationIdentifier")]
        public string? StationIdentifier { get; set; }
    }

    private sealed class NwsObservationResponse
    {
        [JsonPropertyName("properties")]
        public NwsObservationProperties? Properties { get; set; }
    }

    private sealed class NwsObservationProperties
    {
        [JsonPropertyName("timestamp")]
        public string? Timestamp { get; set; }

        [JsonPropertyName("textDescription")]
        public string? TextDescription { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("temperature")]
        public NwsQuantitativeValue? Temperature { get; set; }

        [JsonPropertyName("dewpoint")]
        public NwsQuantitativeValue? Dewpoint { get; set; }

        [JsonPropertyName("windDirection")]
        public NwsQuantitativeValue? WindDirection { get; set; }

        [JsonPropertyName("windSpeed")]
        public NwsQuantitativeValue? WindSpeed { get; set; }

        [JsonPropertyName("barometricPressure")]
        public NwsQuantitativeValue? BarometricPressure { get; set; }

        [JsonPropertyName("relativeHumidity")]
        public NwsQuantitativeValue? RelativeHumidity { get; set; }

        [JsonPropertyName("windChill")]
        public NwsQuantitativeValue? WindChill { get; set; }

        [JsonPropertyName("heatIndex")]
        public NwsQuantitativeValue? HeatIndex { get; set; }
    }

    private sealed class NwsQuantitativeValue
    {
        [JsonPropertyName("unitCode")]
        public string? UnitCode { get; set; }

        [JsonPropertyName("value")]
        public double? Value { get; set; }
    }

    // Nominatim U.S. Geocoding DTOs
    private sealed class NominatimPlace
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("lat")]
        public string? Lat { get; set; }

        [JsonPropertyName("lon")]
        public string? Lon { get; set; }

        [JsonPropertyName("address")]
        public NominatimAddress? Address { get; set; }
    }

    private sealed class NominatimAddress
    {
        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("town")]
        public string? Town { get; set; }

        [JsonPropertyName("village")]
        public string? Village { get; set; }

        [JsonPropertyName("municipality")]
        public string? Municipality { get; set; }

        [JsonPropertyName("state")]
        public string? State { get; set; }
    }

    // NWS Active Alerts GeoJSON DTOs
    private sealed class NwsAlertsResponse
    {
        [JsonPropertyName("features")]
        public List<NwsAlertFeature>? Features { get; set; }
    }

    private sealed class NwsAlertFeature
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("properties")]
        public NwsAlertProperties? Properties { get; set; }
    }

    private sealed class NwsAlertProperties
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("event")]
        public string? Event { get; set; }

        [JsonPropertyName("severity")]
        public string? Severity { get; set; }

        [JsonPropertyName("urgency")]
        public string? Urgency { get; set; }

        [JsonPropertyName("headline")]
        public string? Headline { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("instruction")]
        public string? Instruction { get; set; }

        [JsonPropertyName("areaDesc")]
        public string? AreaDesc { get; set; }

        [JsonPropertyName("senderName")]
        public string? SenderName { get; set; }

        [JsonPropertyName("effective")]
        public string? Effective { get; set; }

        [JsonPropertyName("expires")]
        public string? Expires { get; set; }
    }
}
