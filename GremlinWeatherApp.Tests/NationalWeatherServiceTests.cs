using System.Net;
using System.Text;
using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Tests;

public sealed class NationalWeatherServiceTests
{
    private const string PointsJson = """
    {
      "properties": {
        "forecast": "https://api.weather.gov/gridpoints/SEW/124,67/forecast",
        "forecastHourly": "https://api.weather.gov/gridpoints/SEW/124,67/forecastHourly",
        "observationStations": "https://api.weather.gov/gridpoints/SEW/124,67/stations",
        "relativeLocation": {
          "properties": {
            "city": "Seattle",
            "state": "WA"
          }
        }
      }
    }
    """;

    private const string HourlyJson = """
    {
      "properties": {
        "periods": [
          {
            "startTime": "2026-12-18T14:00:00-08:00",
            "isDaytime": true,
            "temperature": 48,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 40 },
            "dewpoint": { "unitCode": "wmoUnit:degC", "value": 5.0 },
            "relativeHumidity": { "unitCode": "wmoUnit:percent", "value": 76 },
            "windSpeed": "10 mph",
            "windDirection": "SW",
            "icon": "https://api.weather.gov/icons/land/day/rain_showers,40",
            "shortForecast": "Chance Rain Showers"
          },
          {
            "startTime": "2026-12-18T15:00:00-08:00",
            "isDaytime": true,
            "temperature": 49,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 50 },
            "dewpoint": { "unitCode": "wmoUnit:degC", "value": 5.5 },
            "relativeHumidity": { "unitCode": "wmoUnit:percent", "value": 78 },
            "windSpeed": "12 mph",
            "windDirection": "SW",
            "icon": "https://api.weather.gov/icons/land/day/rain,50",
            "shortForecast": "Light Rain"
          }
        ]
      }
    }
    """;

    private const string DailyJson = """
    {
      "properties": {
        "periods": [
          {
            "name": "This Afternoon",
            "startTime": "2026-12-18T14:00:00-08:00",
            "isDaytime": true,
            "temperature": 50,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 45 },
            "windSpeed": "8 to 12 mph",
            "windDirection": "SW",
            "icon": "https://api.weather.gov/icons/land/day/rain_showers,45",
            "shortForecast": "Chance Rain Showers",
            "detailedForecast": "A chance of rain showers this afternoon. Mostly cloudy, with a high near 50."
          },
          {
            "name": "Tonight",
            "startTime": "2026-12-18T18:00:00-08:00",
            "isDaytime": false,
            "temperature": 40,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 60 },
            "windSpeed": "10 mph",
            "windDirection": "S",
            "icon": "https://api.weather.gov/icons/land/night/rain,60",
            "shortForecast": "Rain Likely",
            "detailedForecast": "Rain likely tonight. Low around 40."
          },
          {
            "name": "Saturday",
            "startTime": "2026-12-19T06:00:00-08:00",
            "isDaytime": true,
            "temperature": 52,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 20 },
            "windSpeed": "6 mph",
            "windDirection": "W",
            "icon": "https://api.weather.gov/icons/land/day/sct,20",
            "shortForecast": "Partly Sunny",
            "detailedForecast": "Partly sunny, with a high near 52."
          },
          {
            "name": "Saturday Night",
            "startTime": "2026-12-19T18:00:00-08:00",
            "isDaytime": false,
            "temperature": 38,
            "temperatureUnit": "F",
            "probabilityOfPrecipitation": { "unitCode": "wmoUnit:percent", "value": 10 },
            "windSpeed": "5 mph",
            "windDirection": "NW",
            "icon": "https://api.weather.gov/icons/land/night/few",
            "shortForecast": "Partly Cloudy",
            "detailedForecast": "Partly cloudy, with a low around 38."
          }
        ]
      }
    }
    """;

    private const string StationsJson = """
    {
      "features": [
        { "properties": { "stationIdentifier": "KSEA" } }
      ]
    }
    """;

    private const string LatestObsJson = """
    {
      "properties": {
        "timestamp": "2026-12-18T22:53:00+00:00",
        "textDescription": "Light Rain",
        "temperature": { "unitCode": "wmoUnit:degC", "value": 9.4 },
        "dewpoint": { "unitCode": "wmoUnit:degC", "value": 6.1 },
        "windDirection": { "unitCode": "wmoUnit:degree_(angle)", "value": 210 },
        "windSpeed": { "unitCode": "wmoUnit:m_s-1", "value": 4.5 },
        "barometricPressure": { "unitCode": "wmoUnit:Pa", "value": 101320 },
        "relativeHumidity": { "unitCode": "wmoUnit:percent", "value": 80.2 },
        "windChill": { "unitCode": "wmoUnit:degC", "value": 7.2 }
      }
    }
    """;

    [Fact]
    public async Task GetForecastAsync_FetchesNwsPointsHourlyDailyAndObservationWithUserAgent()
    {
        var seenUserAgents = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            seenUserAgents.Add(req.Headers.UserAgent.ToString());
            var url = req.RequestUri!.ToString();

            var body = url switch
            {
                _ when url.Contains("/points/") => PointsJson,
                _ when url.EndsWith("/forecastHourly") => HourlyJson,
                _ when url.EndsWith("/forecast") => DailyJson,
                _ when url.EndsWith("/stations") => StationsJson,
                _ when url.EndsWith("/observations/latest") => LatestObsJson,
                _ => throw new InvalidOperationException($"Unexpected URL: {url}")
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/geo+json")
            };
        });

        using var http = new HttpClient(handler);
        var service = new NationalWeatherService(http);

        var gpsLocation = new WeatherLocation("Current Location", null, null, 47.6062, -122.3321);
        var forecast = await service.GetForecastAsync(gpsLocation);

        Assert.Equal(5, seenUserAgents.Count);
        Assert.All(seenUserAgents, ua => Assert.Contains("GremlinWeatherApp", ua));

        // Enriched from NWS relativeLocation
        Assert.Equal("Seattle", forecast.Location.Name);
        Assert.Equal("WA", forecast.Location.Region);

        // Live station observation values
        Assert.Equal(9.4, forecast.Current.TemperatureC, precision: 2);
        Assert.Equal(7.2, forecast.Current.FeelsLikeC, precision: 2);
        Assert.Equal(6.1, forecast.Current.DewPointC!.Value, precision: 2);
        Assert.Equal(1013.2, forecast.Current.SurfacePressureHpa!.Value, precision: 1);
        Assert.Equal(80, forecast.Current.HumidityPercent);
        Assert.Equal(16.2, forecast.Current.WindSpeedKmh, precision: 1);
        Assert.Equal("SSW", forecast.Current.WindDirection);
        Assert.Contains("chance of rain showers", forecast.Current.DetailedForecast!, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(forecast.Current.Sunrise);
        Assert.NotNull(forecast.Current.Sunset);

        // Hourly
        Assert.Equal(2, forecast.Hourly.Count);
        Assert.True(forecast.Hourly[0].IsCurrentHour);
        Assert.Equal(40, forecast.Hourly[0].PrecipitationProbability);

        // Daily aggregated from 12-hour day/night periods
        Assert.Equal(2, forecast.Daily.Count);
        Assert.True(forecast.Daily[0].IsToday);
        Assert.Equal(10.0, forecast.Daily[0].HighC, precision: 1); // 50°F
        Assert.Equal(4.4, forecast.Daily[0].LowC, precision: 1);   // 40°F
        Assert.Equal(60, forecast.Daily[0].PrecipitationProbabilityMax);
    }

    [Fact]
    public async Task GetForecastAsync_ThrowsUnsupportedLocationException_WhenPointsReturns404()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var service = new NationalWeatherService(http);

        var london = new WeatherLocation("London", null, "UK", 51.5072, -0.1276);

        await Assert.ThrowsAsync<UnsupportedLocationException>(() => service.GetForecastAsync(london));
    }

    [Fact]
    public async Task SearchLocationsAsync_FallsBackToBuiltInUsCities_WhenGeocoderFails()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var http = new HttpClient(handler);
        var service = new NationalWeatherService(http);

        var results = await service.SearchLocationsAsync("Denver");

        Assert.Single(results);
        Assert.Equal("Denver", results[0].Name);
        Assert.Equal("CO", results[0].Region);
    }

    [Fact]
    public async Task GetActiveAlertsAsync_ParsesFiltersExpiredAndSortsBySeverity()
    {
        var futureIso = DateTimeOffset.UtcNow.AddHours(3).ToString("O");
        var pastIso = DateTimeOffset.UtcNow.AddHours(-2).ToString("O");
        var alertsJson = $$"""
        {
          "features": [
            {
              "id": "alert-minor",
              "properties": {
                "id": "alert-minor",
                "event": "Wind Advisory",
                "severity": "Minor",
                "urgency": "Expected",
                "headline": "Wind Advisory in effect",
                "description": "Gusty winds expected.",
                "instruction": "Secure loose objects.",
                "expires": "{{futureIso}}"
              }
            },
            {
              "id": "alert-extreme",
              "properties": {
                "id": "alert-extreme",
                "event": "Tornado Warning",
                "severity": "Extreme",
                "urgency": "Immediate",
                "headline": "Tornado Warning issued immediately",
                "description": "Take cover now.",
                "instruction": "Move to an interior room on the lowest floor.",
                "senderName": "NWS Norman OK",
                "expires": "{{futureIso}}"
              }
            },
            {
              "id": "alert-expired",
              "properties": {
                "id": "alert-expired",
                "event": "Flash Flood Warning",
                "severity": "Severe",
                "headline": "Old expired alert",
                "expires": "{{pastIso}}"
              }
            }
          ]
        }
        """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(alertsJson, Encoding.UTF8, "application/geo+json")
        });

        using var http = new HttpClient(handler);
        var service = new NationalWeatherService(http);

        var alerts = await service.GetActiveAlertsAsync(WeatherLocation.Default);

        Assert.Equal(2, alerts.Count);
        Assert.Equal("Tornado Warning", alerts[0].Event);
        Assert.Equal(AlertSeverity.Extreme, alerts[0].Severity);
        Assert.Equal("Wind Advisory", alerts[1].Event);
        Assert.Equal(AlertSeverity.Minor, alerts[1].Severity);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }
}
