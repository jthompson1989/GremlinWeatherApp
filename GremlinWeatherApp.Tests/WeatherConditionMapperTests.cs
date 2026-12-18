using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Tests;

public sealed class WeatherConditionMapperTests
{
    [Fact]
    public void FromNwsForecast_ClearAndSunny_DiffersBetweenDayAndNight()
    {
        var day = WeatherConditionMapper.FromNwsForecast("Sunny", isDay: true);
        var night = WeatherConditionMapper.FromNwsForecast("Clear", isDay: false);

        Assert.Equal("Sunny", day.Description);
        Assert.Equal("☀️", day.IconGlyph);
        Assert.Equal("Clear", night.Description);
        Assert.Equal("🌙", night.IconGlyph);
    }

    [Theory]
    [InlineData("Chance Rain Showers", "🌦️")]
    [InlineData("Thunderstorms Likely", "⛈️")]
    [InlineData("Light Snow", "🌨️")]
    [InlineData("Patchy Fog", "🌫️")]
    [InlineData("Mostly Cloudy", "☁️")]
    public void FromNwsForecast_MapsConditionsToExpectedGlyph(string shortForecast, string expectedGlyph)
    {
        var condition = WeatherConditionMapper.FromNwsForecast(shortForecast, isDay: true);
        Assert.Equal(expectedGlyph, condition.IconGlyph);
    }

    [Theory]
    [InlineData(32, "F", 0)]
    [InlineData(68, "wmoUnit:degF", 20)]
    [InlineData(15, "wmoUnit:degC", 15)]
    public void ToCelsius_ConvertsUnitVariants(double value, string unit, double expectedC)
    {
        Assert.Equal(expectedC, WeatherConditionMapper.ToCelsius(value, unit), precision: 2);
    }

    [Theory]
    [InlineData("10 mph", 16.0934)]
    [InlineData("5 to 15 mph", 16.0934)]
    [InlineData("18 km/h", 18.0)]
    [InlineData("Calm", 0.0)]
    public void ParseNwsWindSpeedKmh_ParsesSingleAndRangeSpeeds(string windText, double expectedKmh)
    {
        Assert.Equal(expectedKmh, WeatherConditionMapper.ParseNwsWindSpeedKmh(windText), precision: 2);
    }

    [Fact]
    public void ConvertObservationWindToKmh_HandlesMetersPerSecondAndKmh()
    {
        Assert.Equal(18.0, WeatherConditionMapper.ConvertObservationWindToKmh(5.0, "wmoUnit:m_s-1"), precision: 2);
        Assert.Equal(22.0, WeatherConditionMapper.ConvertObservationWindToKmh(22.0, "wmoUnit:km_h-1"), precision: 2);
    }

    [Fact]
    public void ComputeApparentTemperatureC_AppliesWindChillInColdWeather()
    {
        var apparent = WeatherConditionMapper.ComputeApparentTemperatureC(tempC: 0.0, humidityPercent: 60, windKmh: 24.0);
        Assert.True(apparent < 0.0);
    }

    [Fact]
    public void SolarCalculator_ComputesReasonableSunriseAndSunsetForSeattleInDecember()
    {
        var (sunrise, sunset) = SolarCalculator.CalculateSunriseSunset(
            latitude: 47.6062,
            longitude: -122.3321,
            date: new DateOnly(2026, 12, 18),
            utcOffset: TimeSpan.FromHours(-8));

        Assert.NotNull(sunrise);
        Assert.NotNull(sunset);
        Assert.InRange(sunrise!.Value.Hour, 7, 8);
        Assert.InRange(sunset!.Value.Hour, 16, 17);
    }
}
