using GremlinWeatherApp.Core.Models;

namespace GremlinWeatherApp.Core.Services;

public sealed record AlertCheckResult(
    IReadOnlyList<WeatherAlert> ActiveAlerts,
    int NotificationsSent);

/// <summary>
/// Polls NWS active alerts for the user's location, deduplicates previously sent alerts,
/// and dispatches native OS notifications for new severe weather alerts.
/// </summary>
public sealed class SevereWeatherAlertMonitor : IDisposable
{
    private const int MaxStoredAlertIds = 100;

    private readonly IWeatherService _weatherService;
    private readonly ISevereWeatherNotifier _notifier;
    private readonly IPreferencesStore _preferencesStore;
    private readonly SemaphoreSlim _checkGate = new(1, 1);

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public SevereWeatherAlertMonitor(
        IWeatherService weatherService,
        ISevereWeatherNotifier notifier,
        IPreferencesStore preferencesStore)
    {
        _weatherService = weatherService;
        _notifier = notifier;
        _preferencesStore = preferencesStore;
    }

    public event EventHandler<AlertCheckResult>? AlertsChecked;

    public async Task<AlertCheckResult> CheckAndNotifyAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        await _checkGate.WaitAsync(cancellationToken);
        try
        {
            var alerts = await _weatherService.GetActiveAlertsAsync(location, cancellationToken);
            var settings = _preferencesStore.GetAlertSettings();
            var sentCount = 0;

            if (settings.IsEnabled && alerts.Count > 0)
            {
                var notifiedIds = new List<string>(_preferencesStore.GetNotifiedAlertIds());
                var notifiedSet = new HashSet<string>(notifiedIds, StringComparer.OrdinalIgnoreCase);

                foreach (var alert in alerts)
                {
                    if (!alert.MatchesThreshold(settings.Threshold))
                    {
                        continue;
                    }

                    if (!notifiedSet.Add(alert.Id))
                    {
                        continue;
                    }

                    var sent = await _notifier.SendAlertNotificationAsync(alert, location, cancellationToken);
                    if (sent)
                    {
                        notifiedIds.Add(alert.Id);
                        sentCount++;
                    }
                    else
                    {
                        notifiedSet.Remove(alert.Id);
                    }
                }

                if (sentCount > 0)
                {
                    if (notifiedIds.Count > MaxStoredAlertIds)
                    {
                        notifiedIds = notifiedIds.Skip(notifiedIds.Count - MaxStoredAlertIds).ToList();
                    }

                    _preferencesStore.SaveNotifiedAlertIds(notifiedIds);
                }
            }

            return new AlertCheckResult(alerts, sentCount);
        }
        finally
        {
            _checkGate.Release();
        }
    }

    public void StartPeriodicMonitoring(Func<WeatherLocation> locationProvider)
    {
        StopPeriodicMonitoring();

        var settings = _preferencesStore.GetAlertSettings();
        if (!settings.IsEnabled)
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Clamp(settings.PollIntervalMinutes, 5, 120));
        _loopCts = new CancellationTokenSource();
        var token = _loopCts.Token;

        _loopTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    try
                    {
                        var location = locationProvider();
                        var result = await CheckAndNotifyAsync(location, token);
                        AlertsChecked?.Invoke(this, result);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        break;
                    }
                    catch
                    {
                        // Swallow transient network errors; next tick will retry automatically.
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown or toggle off.
            }
        }, token);
    }

    public void StopPeriodicMonitoring()
    {
        if (_loopCts is null)
        {
            return;
        }

        try
        {
            _loopCts.Cancel();
        }
        catch
        {
            // Ignore cancellation race.
        }
        finally
        {
            _loopCts.Dispose();
            _loopCts = null;
            _loopTask = null;
        }
    }

    public void Dispose()
    {
        StopPeriodicMonitoring();
        _checkGate.Dispose();
    }
}
