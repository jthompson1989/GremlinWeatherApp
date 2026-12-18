namespace GremlinWeatherApp.Core.Models;

public enum TemperatureUnit
{
    Fahrenheit,
    Celsius
}

public sealed record WeatherLocation(
    string Name,
    string? Region,
    string? Country,
    double Latitude,
    double Longitude)
{
    public string DisplayName
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Name))
            {
                parts.Add(Name.Trim());
            }

            if (!string.IsNullOrWhiteSpace(Region) &&
                !string.Equals(Region.Trim(), Name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(Region.Trim());
            }
            else if (!string.IsNullOrWhiteSpace(Country))
            {
                parts.Add(Country.Trim());
            }

            return parts.Count > 0 ? string.Join(", ", parts) : $"{Latitude:F2}, {Longitude:F2}";
        }
    }

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Region))
            {
                parts.Add(Region.Trim());
            }

            if (!string.IsNullOrWhiteSpace(Country))
            {
                parts.Add(Country.Trim());
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : $"{Latitude:F2}°, {Longitude:F2}°";
        }
    }

    public static WeatherLocation Default { get; } = new(
        "Seattle",
        "WA",
        "United States",
        47.6062,
        -122.3321);

    /// <summary>
    /// Major U.S. cities supported by the National Weather Service (api.weather.gov).
    /// </summary>
    public static IReadOnlyList<WeatherLocation> FeaturedCities { get; } =
    [
        new("Seattle", "WA", "United States", 47.6062, -122.3321),
        new("New York", "NY", "United States", 40.7128, -74.0060),
        new("Austin", "TX", "United States", 30.2672, -97.7431),
        new("Chicago", "IL", "United States", 41.8781, -87.6298),
        new("Denver", "CO", "United States", 39.7392, -104.9903),
        new("Miami", "FL", "United States", 25.7617, -80.1918),
        new("San Francisco", "CA", "United States", 37.7749, -122.4194)
    ];

    public static IReadOnlyList<WeatherLocation> BuiltInUsCities { get; } =
    [
        .. FeaturedCities,
        new("Los Angeles", "CA", "United States", 34.0522, -118.2437),
        new("San Diego", "CA", "United States", 32.7157, -117.1611),
        new("Phoenix", "AZ", "United States", 33.4484, -112.0740),
        new("Dallas", "TX", "United States", 32.7767, -96.7970),
        new("Houston", "TX", "United States", 29.7604, -95.3698),
        new("San Antonio", "TX", "United States", 29.4241, -98.4936),
        new("Boston", "MA", "United States", 42.3601, -71.0589),
        new("Philadelphia", "PA", "United States", 39.9526, -75.1652),
        new("Washington", "DC", "United States", 38.9072, -77.0369),
        new("Atlanta", "GA", "United States", 33.7490, -84.3880),
        new("Nashville", "TN", "United States", 36.1627, -86.7816),
        new("Minneapolis", "MN", "United States", 44.9778, -93.2650),
        new("Detroit", "MI", "United States", 42.3314, -83.0458),
        new("Portland", "OR", "United States", 45.5152, -122.6784),
        new("Las Vegas", "NV", "United States", 36.1699, -115.1398),
        new("Salt Lake City", "UT", "United States", 40.7608, -111.8910),
        new("New Orleans", "LA", "United States", 29.9511, -90.0715),
        new("Charlotte", "NC", "United States", 35.2271, -80.8431),
        new("Orlando", "FL", "United States", 28.5383, -81.3792),
        new("Tampa", "FL", "United States", 27.9506, -82.4572),
        new("Kansas City", "MO", "United States", 39.0997, -94.5786),
        new("St. Louis", "MO", "United States", 38.6270, -90.1994),
        new("Anchorage", "AK", "United States", 61.2181, -149.9003),
        new("Honolulu", "HI", "United States", 21.3069, -157.8583)
    ];
}

public sealed record WeatherCondition(
    string Description,
    string ShortLabel,
    string IconGlyph,
    string AccentHex,
    bool IsDay);

public sealed record CurrentWeather(
    double TemperatureC,
    double FeelsLikeC,
    int HumidityPercent,
    double WindSpeedKmh,
    string WindDirection,
    double? SurfacePressureHpa,
    double? DewPointC,
    int PrecipitationChancePercent,
    WeatherCondition Condition,
    DateTime ObservedAt,
    DateTime? Sunrise,
    DateTime? Sunset,
    string? DetailedForecast = null);

public sealed record HourlyForecastItem(
    DateTime Time,
    double TemperatureC,
    int PrecipitationProbability,
    WeatherCondition Condition,
    bool IsCurrentHour);

public sealed record DailyForecastItem(
    DateOnly Date,
    double HighC,
    double LowC,
    int PrecipitationProbabilityMax,
    WeatherCondition Condition,
    bool IsToday,
    string? DetailedForecast = null);

public sealed record WeatherForecast(
    WeatherLocation Location,
    CurrentWeather Current,
    IReadOnlyList<HourlyForecastItem> Hourly,
    IReadOnlyList<DailyForecastItem> Daily,
    DateTime FetchedAtUtc,
    bool IsOfflineFallback = false);
