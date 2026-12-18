using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Services;

public sealed class MauiLocationService : ILocationService
{
    public async Task<WeatherLocation?> GetCurrentLocationAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var location = await Geolocation.Default.GetLastKnownLocationAsync();
            if (location is null)
            {
                var request = new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10));
                location = await Geolocation.Default.GetLocationAsync(request, cancellationToken);
            }

            if (location is null)
            {
                return null;
            }

            string name = "Current Location";
            string? region = null;
            string? country = null;

            try
            {
                var placemarks = await Geocoding.Default.GetPlacemarksAsync(location.Latitude, location.Longitude);
                var placemark = placemarks?.FirstOrDefault();
                if (placemark is not null)
                {
                    name = placemark.Locality
                        ?? placemark.SubAdminArea
                        ?? placemark.AdminArea
                        ?? name;
                    region = placemark.AdminArea;
                    country = placemark.CountryName;
                }
            }
            catch
            {
                // Reverse geocoding is best-effort; fall back to coordinates label.
            }

            return new WeatherLocation(name, region, country, location.Latitude, location.Longitude);
        }
        catch
        {
            return null;
        }
    }
}
