namespace GremlinWeatherApp.Core.Models;

public enum AlertSeverity
{
    Unknown = 0,
    Minor = 1,
    Moderate = 2,
    Severe = 3,
    Extreme = 4
}

public enum AlertNotificationThreshold
{
    SevereAndExtreme,
    AllAlerts
}

public sealed record AlertNotificationSettings(
    bool IsEnabled = false,
    AlertNotificationThreshold Threshold = AlertNotificationThreshold.SevereAndExtreme,
    int PollIntervalMinutes = 15);

public sealed record WeatherAlert(
    string Id,
    string Event,
    AlertSeverity Severity,
    string Urgency,
    string Headline,
    string Description,
    string? Instruction,
    string? AreaDescription,
    string? SenderName,
    DateTimeOffset? Effective,
    DateTimeOffset? Expires)
{
    public bool IsSevereOrExtreme => Severity is AlertSeverity.Severe or AlertSeverity.Extreme;

    public bool MatchesThreshold(AlertNotificationThreshold threshold) => threshold switch
    {
        AlertNotificationThreshold.AllAlerts => true,
        AlertNotificationThreshold.SevereAndExtreme => IsSevereOrExtreme,
        _ => IsSevereOrExtreme
    };

    public string SeverityLabel => Severity switch
    {
        AlertSeverity.Extreme => "EXTREME",
        AlertSeverity.Severe => "SEVERE",
        AlertSeverity.Moderate => "MODERATE",
        AlertSeverity.Minor => "ADVISORY",
        _ => "ALERT"
    };

    public string IconGlyph => Severity switch
    {
        AlertSeverity.Extreme => "🚨",
        AlertSeverity.Severe => "⛈️",
        AlertSeverity.Moderate => "⚠️",
        _ => "ℹ️"
    };

    public string AccentHex => Severity switch
    {
        AlertSeverity.Extreme => "#EF4444",
        AlertSeverity.Severe => "#F97316",
        AlertSeverity.Moderate => "#F59E0B",
        _ => "#38BDF8"
    };

    public string SurfaceHex => Severity switch
    {
        AlertSeverity.Extreme => "#2D1218",
        AlertSeverity.Severe => "#2E1A12",
        AlertSeverity.Moderate => "#292012",
        _ => "#13233A"
    };

    public static AlertSeverity ParseSeverity(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "extreme" => AlertSeverity.Extreme,
        "severe" => AlertSeverity.Severe,
        "moderate" => AlertSeverity.Moderate,
        "minor" => AlertSeverity.Minor,
        _ => AlertSeverity.Unknown
    };
}
