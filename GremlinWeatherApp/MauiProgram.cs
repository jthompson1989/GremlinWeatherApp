using GremlinWeatherApp.Core.Services;
using GremlinWeatherApp.Core.ViewModels;
using GremlinWeatherApp.Services;
using Microsoft.Extensions.Logging;

namespace GremlinWeatherApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        builder.Services.AddSingleton(_ => new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        });
        builder.Services.AddSingleton<IWeatherService, NationalWeatherService>();
        builder.Services.AddSingleton<ILocationService, MauiLocationService>();
        builder.Services.AddSingleton<ILocationRepository>(_ =>
            new SqliteLocationRepository(Path.Combine(FileSystem.AppDataDirectory, "gremlin_weather.db3")));
        builder.Services.AddSingleton<IPreferencesStore, MauiPreferencesStore>();
        builder.Services.AddSingleton<ISevereWeatherNotifier, MauiSevereWeatherNotifier>();
        builder.Services.AddSingleton<SevereWeatherAlertMonitor>();
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
