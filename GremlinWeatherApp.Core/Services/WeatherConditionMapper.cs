using System.Globalization;
using System.Text.RegularExpressions;
using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

public static partial class WeatherConditionMapper
{
    public static WeatherCondition FromNwsForecast(string? shortForecast, string? iconUrl = null, bool isDay = true)
    {
        var text = string.IsNullOrWhiteSpace(shortForecast) ? "Fair" : shortForecast.Trim();
        var lower = text.ToLowerInvariant();
        var iconLower = (iconUrl ?? string.Empty).ToLowerInvariant();

        if (lower.Contains("thunder") || lower.Contains("t-storm") || iconLower.Contains("tsra"))
        {
            return new(text, "Storm", "⛈️", "#A78BFA", isDay);
        }

        if (lower.Contains("blizzard") || lower.Contains("heavy snow") || iconLower.Contains("blizzard"))
        {
            return new(text, "Heavy Snow", "❄️", "#E0F2FE", isDay);
        }

        if (lower.Contains("snow") || lower.Contains("flurr") || iconLower.Contains("snow"))
        {
            return new(text, "Snow", "🌨️", "#BAE6FD", isDay);
        }

        if (lower.Contains("freezing") || lower.Contains("sleet") || lower.Contains("ice") || lower.Contains("wintry") || iconLower.Contains("fzra") || iconLower.Contains("sleet"))
        {
            return new(text, "Wintry Mix", "🌧️", "#67E8F9", isDay);
        }

        if (lower.Contains("heavy rain"))
        {
            return new(text, "Heavy Rain", "🌧️", "#0284C7", isDay);
        }

        if (lower.Contains("shower") || lower.Contains("drizzle") || iconLower.Contains("rain_showers"))
        {
            return new(text, "Showers", "🌦️", "#38BDF8", isDay);
        }

        if (lower.Contains("rain") || iconLower.Contains("/rain"))
        {
            return new(text, "Rain", "🌧️", "#0EA5E9", isDay);
        }

        if (lower.Contains("fog") || lower.Contains("haze") || lower.Contains("mist") || lower.Contains("smoke") || iconLower.Contains("fog") || iconLower.Contains("haze"))
        {
            return new(text, "Fog", "🌫️", "#94A3B8", isDay);
        }

        if (lower.Contains("overcast") || lower.Contains("mostly cloudy") || lower.Equals("cloudy") || iconLower.Contains("ovc") || iconLower.Contains("bkn"))
        {
            return new(text, "Cloudy", "☁️", "#94A3B8", isDay);
        }

        if (lower.Contains("partly cloudy") || lower.Contains("partly sunny") || lower.Contains("clouds") || iconLower.Contains("sct"))
        {
            return new(text, "Partly Cloudy", isDay ? "⛅" : "☁️", "#93C5FD", isDay);
        }

        if (lower.Contains("mostly sunny") || lower.Contains("mostly clear") || lower.Contains("few") || iconLower.Contains("few"))
        {
            return new(text, "Mostly Clear", isDay ? "🌤️" : "🌙", isDay ? "#FBBF24" : "#818CF8", isDay);
        }

        if (lower.Contains("sunny") || lower.Contains("clear") || lower.Contains("fair") || iconLower.Contains("skc"))
        {
            return new(text, "Clear", isDay ? "☀️" : "🌙", isDay ? "#FBBF24" : "#818CF8", isDay);
        }

        if (lower.Contains("wind") || lower.Contains("breezy"))
        {
            return new(text, "Windy", "💨", "#93C5FD", isDay);
        }

        return new(text, "Variable", isDay ? "⛅" : "☁️", "#94A3B8", isDay);
    }

    public static double ToCelsius(double value, string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
        {
            return value;
        }

        if (unit.Equals("F", StringComparison.OrdinalIgnoreCase) ||
            unit.Contains("degF", StringComparison.OrdinalIgnoreCase))
        {
            return (value - 32.0) * 5.0 / 9.0;
        }

        return value;
    }

    public static double ConvertTemperature(double celsius, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? (celsius * 9.0 / 5.0) + 32.0 : celsius;

    public static string FormatTemperature(double celsius, TemperatureUnit unit) =>
        $"{Math.Round(ConvertTemperature(celsius, unit)):0}°";

    public static string FormatWindSpeed(double kmh, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit
            ? $"{Math.Round(kmh * 0.621371):0} mph"
            : $"{Math.Round(kmh):0} km/h";

    public static double ParseNwsWindSpeedKmh(string? windSpeedText)
    {
        if (string.IsNullOrWhiteSpace(windSpeedText))
        {
            return 0;
        }

        var matches = NumberRegex().Matches(windSpeedText);
        if (matches.Count == 0)
        {
            return 0;
        }

        double sum = 0;
        int count = 0;
        foreach (Match m in matches)
        {
            if (double.TryParse(m.Value, CultureInfo.InvariantCulture, out var parsed))
            {
                sum += parsed;
                count++;
            }
        }

        if (count == 0)
        {
            return 0;
        }

        var avg = sum / count;
        var lower = windSpeedText.ToLowerInvariant();
        if (lower.Contains("km/h") || lower.Contains("kph"))
        {
            return avg;
        }

        if (lower.Contains("kt") || lower.Contains("knot"))
        {
            return avg * 1.852;
        }

        // NWS forecast text defaults to mph (e.g. "10 mph" or "5 to 15 mph")
        return avg * 1.60934;
    }

    public static double ConvertObservationWindToKmh(double value, string? unitCode)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
        {
            return value;
        }

        if (unitCode.Contains("m_s-1", StringComparison.OrdinalIgnoreCase))
        {
            return value * 3.6;
        }

        if (unitCode.Contains("mi_h-1", StringComparison.OrdinalIgnoreCase) ||
            unitCode.Contains("mph", StringComparison.OrdinalIgnoreCase))
        {
            return value * 1.60934;
        }

        if (unitCode.Contains("kt", StringComparison.OrdinalIgnoreCase))
        {
            return value * 1.852;
        }

        // wmoUnit:km_h-1
        return value;
    }

    public static string GetWindCompass(double degrees)
    {
        string[] directions = ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];
        var normalized = ((degrees % 360.0) + 360.0) % 360.0;
        var index = (int)Math.Round(normalized / 22.5) % 16;
        return directions[index];
    }

    public static double ComputeApparentTemperatureC(double tempC, double humidityPercent, double windKmh)
    {
        var tempF = ConvertTemperature(tempC, TemperatureUnit.Fahrenheit);
        var windMph = windKmh * 0.621371;

        // NWS Wind Chill formula (T <= 50°F and wind > 3 mph)
        if (tempF <= 50.0 && windMph > 3.0)
        {
            var windPow = Math.Pow(windMph, 0.16);
            var wcF = 35.74 + (0.6215 * tempF) - (35.75 * windPow) + (0.4275 * tempF * windPow);
            return ToCelsius(wcF, "F");
        }

        // Rothfusz Heat Index formula (T >= 80°F and RH >= 40%)
        if (tempF >= 80.0 && humidityPercent >= 40.0)
        {
            var rh = humidityPercent;
            var hiF = -42.379 + 2.04901523 * tempF + 10.14333127 * rh
                - 0.22475541 * tempF * rh - 0.00683783 * tempF * tempF
                - 0.05481717 * rh * rh + 0.00122874 * tempF * tempF * rh
                + 0.00085282 * tempF * rh * rh - 0.00000199 * tempF * tempF * rh * rh;
            return ToCelsius(hiF, "F");
        }

        return tempC;
    }

    public static string GetDewPointDescription(double dewPointC) => dewPointC switch
    {
        < 10.0 => "Crisp & dry",
        < 15.5 => "Comfortable",
        < 18.5 => "Noticeable humidity",
        < 21.0 => "Muggy",
        _ => "Oppressive"
    };

    public static string GetHumidityDescription(int humidityPercent) => humidityPercent switch
    {
        < 30 => "Dry air",
        <= 60 => "Comfortable",
        <= 75 => "Slightly humid",
        _ => "Humid"
    };

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex NumberRegex();
}
