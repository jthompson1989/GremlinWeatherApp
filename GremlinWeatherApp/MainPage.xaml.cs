using GremlinWeatherApp.Core.ViewModels;

namespace GremlinWeatherApp;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;
    private bool _hasCompletedInitialLoad;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        Loaded += OnPageLoaded;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (!_hasCompletedInitialLoad)
        {
            await ScrollToTopAsync();
        }

        await _viewModel.InitializeAsync();

        if (!_hasCompletedInitialLoad)
        {
            _hasCompletedInitialLoad = true;
            Dispatcher.Dispatch(async () =>
            {
                await Task.Yield();
                await ScrollToTopAsync();
            });
        }
    }

    private void OnPageLoaded(object? sender, EventArgs e)
    {
        Dispatcher.Dispatch(async () => await ScrollToTopAsync());
    }

    private async Task ScrollToTopAsync()
    {
        try
        {
            await MainScrollView.ScrollToAsync(0, 0, animated: false);
            await HourlyScrollView.ScrollToAsync(0, 0, animated: false);
        }
        catch
        {
            // Ignore if view is not yet attached or is tearing down.
        }
    }
}
