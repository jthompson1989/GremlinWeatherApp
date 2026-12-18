namespace GremlinWeatherApp.Core.Services;

/// <summary>
/// Computes approximate local sunrise and sunset times using NOAA's solar geometry equations.
/// </summary>
public static class SolarCalculator
{
    public static (DateTime? Sunrise, DateTime? Sunset) CalculateSunriseSunset(
        double latitude,
        double longitude,
        DateOnly date,
        TimeSpan utcOffset)
    {
        var dayOfYear = date.DayOfYear;
        var gamma = 2.0 * Math.PI / 365.0 * (dayOfYear - 1);

        // Equation of time (minutes)
        var eqTime = 229.18 * (
            0.000075
            + 0.001868 * Math.Cos(gamma)
            - 0.032077 * Math.Sin(gamma)
            - 0.014615 * Math.Cos(2 * gamma)
            - 0.040849 * Math.Sin(2 * gamma));

        // Solar declination (radians)
        var decl = 0.006918
            - 0.399912 * Math.Cos(gamma)
            + 0.070257 * Math.Sin(gamma)
            - 0.006758 * Math.Cos(2 * gamma)
            + 0.000907 * Math.Sin(2 * gamma)
            - 0.002697 * Math.Cos(3 * gamma)
            + 0.00148 * Math.Sin(3 * gamma);

        var latRad = latitude * Math.PI / 180.0;
        var zenithRad = 90.833 * Math.PI / 180.0;
        var cosHa = (Math.Cos(zenithRad) / (Math.Cos(latRad) * Math.Cos(decl)))
            - (Math.Tan(latRad) * Math.Tan(decl));

        if (cosHa is < -1.0 or > 1.0)
        {
            return (null, null); // Polar day or polar night
        }

        var haDeg = Math.Acos(cosHa) * 180.0 / Math.PI;
        var offsetMinutes = utcOffset.TotalMinutes;

        var sunriseMinutes = 720.0 - (4.0 * (longitude + haDeg)) - eqTime + offsetMinutes;
        var sunsetMinutes = 720.0 - (4.0 * (longitude - haDeg)) - eqTime + offsetMinutes;

        var baseDay = date.ToDateTime(TimeOnly.MinValue);
        return (
            baseDay.AddMinutes(Math.Round(sunriseMinutes)),
            baseDay.AddMinutes(Math.Round(sunsetMinutes)));
    }
}
