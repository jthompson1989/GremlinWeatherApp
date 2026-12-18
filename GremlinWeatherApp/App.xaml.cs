namespace GremlinWeatherApp;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell())
        {
            Title = "Gremlin Weather"
        };

#if WINDOWS || MACCATALYST
        window.Width = 500;
        window.Height = 880;
        window.MinimumWidth = 380;
        window.MinimumHeight = 640;
#endif

        return window;
    }
}
