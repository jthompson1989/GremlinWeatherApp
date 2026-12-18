using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

public static class SampleWeatherProvider
{
    public static WeatherForecast CreateFallbackForecast(WeatherLocation location, DateTime? referenceLocalTime = null)
    {
        var now = referenceLocalTime ?? DateTime.Now;
        var currentHour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0);
        var isDay = now.Hour is >= 7 and < 19;

        var baseTempC = 11.0;
        var current = new CurrentWeather(
            TemperatureC: baseTempC,
            FeelsLikeC: 9.2,
            HumidityPercent: 68,
            WindSpeedKmh: 16.5,
            WindDirection: "SW",
            SurfacePressureHpa: 1015,
            DewPointC: 5.5,
            PrecipitationChancePercent: 25,
            Condition: WeatherConditionMapper.FromNwsForecast("Partly Cloudy", isDay: isDay),
            ObservedAt: now,
            Sunrise: new DateTime(now.Year, now.Month, now.Day, 7, 42, 0),
            Sunset: new DateTime(now.Year, now.Month, now.Day, 16, 38, 0),
            DetailedForecast: "Partly cloudy with a chance of light showers later. Southwest wind around 10 mph.");

        string[] hourlyForecasts =
        [
            "Partly Cloudy", "Partly Cloudy", "Mostly Cloudy", "Chance Light Rain",
            "Light Rain", "Mostly Cloudy", "Partly Cloudy", "Mostly Clear",
            "Clear", "Clear", "Mostly Clear", "Partly Cloudy"
        ];
        double[] tempOffsets = [0, -0.4, -0.9, -1.2, -1.5, -1.3, -0.7, 0.2, 1.4, 2.3, 2.8, 2.5];
        int[] precipChances = [20, 25, 35, 60, 55, 30, 15, 10, 5, 5, 10, 15];

        var hourly = new List<HourlyForecastItem>(hourlyForecasts.Length);
        for (var i = 0; i < hourlyForecasts.Length; i++)
        {
            var slotTime = currentHour.AddHours(i);
            var slotIsDay = slotTime.Hour is >= 7 and < 19;
            hourly.Add(new HourlyForecastItem(
                Time: slotTime,
                TemperatureC: baseTempC + tempOffsets[i],
                PrecipitationProbability: precipChances[i],
                Condition: WeatherConditionMapper.FromNwsForecast(hourlyForecasts[i], isDay: slotIsDay),
                IsCurrentHour: i == 0));
        }

        (string Forecast, double High, double Low, int Precip)[] dailySpecs =
        [
            ("Partly Cloudy", 13.5, 6.2, 25),
            ("Light Rain", 11.8, 5.4, 70),
            ("Mostly Cloudy", 10.6, 4.1, 30),
            ("Mostly Sunny", 12.9, 3.8, 10),
            ("Sunny", 14.4, 5.0, 5),
            ("Partly Cloudy", 13.1, 6.0, 20),
            ("Chance Rain Showers", 11.2, 4.8, 65)
        ];

        var today = DateOnly.FromDateTime(now);
        var daily = new List<DailyForecastItem>(dailySpecs.Length);
        for (var i = 0; i < dailySpecs.Length; i++)
        {
            var spec = dailySpecs[i];
            daily.Add(new DailyForecastItem(
                Date: today.AddDays(i),
                HighC: spec.High,
                LowC: spec.Low,
                PrecipitationProbabilityMax: spec.Precip,
                Condition: WeatherConditionMapper.FromNwsForecast(spec.Forecast, isDay: true),
                IsToday: i == 0));
        }

        return new WeatherForecast(
            Location: location,
            Current: current,
            Hourly: hourly,
            Daily: daily,
            FetchedAtUtc: DateTime.UtcNow,
            IsOfflineFallback: true);
    }
}
