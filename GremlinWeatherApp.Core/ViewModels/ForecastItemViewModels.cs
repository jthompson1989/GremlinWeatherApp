using System.Globalization;
using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

namespace GremlinWeatherApp.Core.ViewModels;

public sealed class HourlyForecastViewModel
{
    public HourlyForecastViewModel(HourlyForecastItem item, TemperatureUnit unit)
    {
        TimeLabel = item.IsCurrentHour
            ? "Now"
            : item.Time.ToString("h tt", CultureInfo.InvariantCulture);
        TemperatureDisplay = WeatherConditionMapper.FormatTemperature(item.TemperatureC, unit);
        IconGlyph = item.Condition.IconGlyph;
        ConditionLabel = item.Condition.ShortLabel;
        PrecipitationProbability = item.PrecipitationProbability;
        PrecipitationDisplay = item.PrecipitationProbability >= 10 ? $"{item.PrecipitationProbability}%" : string.Empty;
        HasPrecipitation = item.PrecipitationProbability >= 10;
        IsCurrentHour = item.IsCurrentHour;
    }

    public string TimeLabel { get; }
    public string TemperatureDisplay { get; }
    public string IconGlyph { get; }
    public string ConditionLabel { get; }
    public int PrecipitationProbability { get; }
    public string PrecipitationDisplay { get; }
    public bool HasPrecipitation { get; }
    public bool IsCurrentHour { get; }
}

public sealed class DailyForecastViewModel
{
    public DailyForecastViewModel(
        DailyForecastItem item,
        TemperatureUnit unit,
        double weekMinC,
        double weekMaxC)
    {
        DayLabel = item.IsToday
            ? "Today"
            : item.Date.ToString("ddd", CultureInfo.InvariantCulture);
        DateLabel = item.Date.ToString("MMM d", CultureInfo.InvariantCulture);
        IconGlyph = item.Condition.IconGlyph;
        ConditionLabel = item.Condition.Description;
        LowDisplay = WeatherConditionMapper.FormatTemperature(item.LowC, unit);
        HighDisplay = WeatherConditionMapper.FormatTemperature(item.HighC, unit);
        PrecipitationProbability = item.PrecipitationProbabilityMax;
        PrecipitationDisplay = item.PrecipitationProbabilityMax >= 15
            ? $"{item.PrecipitationProbabilityMax}%"
            : string.Empty;
        HasPrecipitation = item.PrecipitationProbabilityMax >= 15;
        IsToday = item.IsToday;

        var span = Math.Max(weekMaxC - weekMinC, 1.0);
        RangeStartRatio = Math.Clamp((item.LowC - weekMinC) / span, 0.0, 1.0);
        RangeEndRatio = Math.Clamp((item.HighC - weekMinC) / span, RangeStartRatio, 1.0);

        if (RangeEndRatio - RangeStartRatio < 0.08)
        {
            var center = (RangeStartRatio + RangeEndRatio) / 2.0;
            RangeStartRatio = Math.Clamp(center - 0.04, 0.0, 0.92);
            RangeEndRatio = Math.Clamp(RangeStartRatio + 0.08, 0.08, 1.0);
        }
    }

    public string DayLabel { get; }
    public string DateLabel { get; }
    public string IconGlyph { get; }
    public string ConditionLabel { get; }
    public string LowDisplay { get; }
    public string HighDisplay { get; }
    public int PrecipitationProbability { get; }
    public string PrecipitationDisplay { get; }
    public bool HasPrecipitation { get; }
    public bool IsToday { get; }
    public double RangeStartRatio { get; }
    public double RangeEndRatio { get; }
}

public sealed class WeatherAlertViewModel : ObservableObject
{
    private bool _isExpanded;

    public WeatherAlertViewModel(WeatherAlert alert)
    {
        Id = alert.Id;
        Event = alert.Event;
        SeverityLabel = alert.SeverityLabel;
        IconGlyph = alert.IconGlyph;
        Headline = alert.Headline;
        Description = alert.Description;
        Instruction = alert.Instruction ?? string.Empty;
        HasInstruction = !string.IsNullOrWhiteSpace(alert.Instruction);
        SenderName = alert.SenderName ?? "National Weather Service";
        AccentHex = alert.AccentHex;
        SurfaceHex = alert.SurfaceHex;
        IsSevereOrExtreme = alert.IsSevereOrExtreme;

        ExpiresDisplay = alert.Expires.HasValue
            ? $"Until {alert.Expires.Value.LocalDateTime.ToString("ddd h:mm tt", CultureInfo.InvariantCulture)}"
            : "Active now";

        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    public string Id { get; }
    public string Event { get; }
    public string SeverityLabel { get; }
    public string IconGlyph { get; }
    public string Headline { get; }
    public string Description { get; }
    public string Instruction { get; }
    public bool HasInstruction { get; }
    public string SenderName { get; }
    public string ExpiresDisplay { get; }
    public string AccentHex { get; }
    public string SurfaceHex { get; }
    public bool IsSevereOrExtreme { get; }

    public RelayCommand ToggleExpandCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpandToggleLabel));
            }
        }
    }

    public string ExpandToggleLabel => IsExpanded ? "Hide details ▴" : "Safety details ▾";
}

public sealed class SavedLocationItemViewModel
{
    public SavedLocationItemViewModel(WeatherLocation location, bool isActive)
    {
        Location = location;
        IsActive = isActive;
    }

    public WeatherLocation Location { get; }
    public bool IsActive { get; }
    public string Name => Location.Name;
    public string DisplayName => Location.DisplayName;
    public string Subtitle => Location.Subtitle;
}
