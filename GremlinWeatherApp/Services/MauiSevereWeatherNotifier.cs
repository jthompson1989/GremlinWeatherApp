using GremlinWeatherApp.Core.Models;
using GremlinWeatherApp.Core.Services;

#if WINDOWS
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
#elif ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
#elif IOS || MACCATALYST
using UserNotifications;
#endif

namespace GremlinWeatherApp.Services;

public sealed class MauiSevereWeatherNotifier : ISevereWeatherNotifier, IDisposable
{
#if WINDOWS
    private readonly object _sync = new();
    private bool _registered;
#elif ANDROID
    private const string ChannelId = "gremlin_severe_weather_alerts";
    private const string ChannelName = "Severe Weather Alerts";
    private bool _channelCreated;
#endif

    public bool IsSupported =>
#if WINDOWS || ANDROID || IOS || MACCATALYST
        true;
#else
        false;
#endif

    public async Task<bool> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
#if WINDOWS
        await Task.CompletedTask;
        return EnsureWindowsRegistered();
#elif ANDROID
        EnsureAndroidChannel();
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var status = await MainThread.InvokeOnMainThreadAsync(async () =>
                await Permissions.RequestAsync<AndroidPostNotificationsPermission>());
            return status == PermissionStatus.Granted;
        }

        return true;
#elif IOS || MACCATALYST
        try
        {
            var (granted, _) = await UNUserNotificationCenter.Current.RequestAuthorizationAsync(
                UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge);
            return granted;
        }
        catch
        {
            return false;
        }
#else
        await Task.CompletedTask;
        return false;
#endif
    }

    public async Task<bool> SendAlertNotificationAsync(
        WeatherAlert alert,
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        var title = $"{alert.IconGlyph} {alert.Event}";
        var body = !string.IsNullOrWhiteSpace(alert.Instruction)
            ? $"{location.DisplayName}: {alert.Headline}\n{Truncate(alert.Instruction, 160)}"
            : $"{location.DisplayName}: {alert.Headline}";

        return await DispatchNativeNotificationAsync(
            alert.Id,
            title,
            body,
            isUrgent: alert.IsSevereOrExtreme,
            cancellationToken);
    }

    public Task<bool> SendTestNotificationAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        var sampleAlert = new WeatherAlert(
            Id: $"test-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}",
            Event: "Severe Weather Test Alert",
            Severity: AlertSeverity.Severe,
            Urgency: "Immediate",
            Headline: $"Push alerts are active for {location.DisplayName}.",
            Description: "This is a test notification from Gremlin Weather.",
            Instruction: "You will be notified automatically when NWS issues severe weather alerts for your selected location.",
            AreaDescription: location.DisplayName,
            SenderName: "Gremlin Weather",
            Effective: DateTimeOffset.Now,
            Expires: DateTimeOffset.Now.AddHours(1));

        return SendAlertNotificationAsync(sampleAlert, location, cancellationToken);
    }

    private async Task<bool> DispatchNativeNotificationAsync(
        string notificationId,
        string title,
        string body,
        bool isUrgent,
        CancellationToken cancellationToken)
    {
#if WINDOWS
        await Task.CompletedTask;
        if (!EnsureWindowsRegistered())
        {
            return false;
        }

        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("alertId", notificationId)
                .AddText(title)
                .AddText(body);

            if (isUrgent)
            {
                builder.SetScenario(AppNotificationScenario.Urgent);
            }

            var notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return true;
        }
        catch
        {
            return false;
        }
#elif ANDROID
        await Task.CompletedTask;
        try
        {
            EnsureAndroidChannel();
            var context = Android.App.Application.Context;

            var builder = new NotificationCompat.Builder(context, ChannelId);
            builder.SetContentTitle(title);
            builder.SetContentText(body);
            builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(body));
            builder.SetSmallIcon(Android.Resource.Drawable.IcDialogAlert);
            builder.SetPriority(isUrgent ? NotificationCompat.PriorityHigh : NotificationCompat.PriorityDefault);
            builder.SetAutoCancel(true);

            var notification = builder.Build();
            var manager = NotificationManagerCompat.From(context);
            if (notification is null || manager is null)
            {
                return false;
            }

            manager.Notify(Math.Abs(notificationId.GetHashCode()), notification);
            return true;
        }
        catch
        {
            return false;
        }
#elif IOS || MACCATALYST
        try
        {
            var content = new UNMutableNotificationContent
            {
                Title = title,
                Body = body,
                Sound = UNNotificationSound.Default
            };

            if (isUrgent && OperatingSystem.IsIOSVersionAtLeast(15))
            {
                content.InterruptionLevel = UNNotificationInterruptionLevel.TimeSensitive;
            }

            var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(1, false);
            var request = UNNotificationRequest.FromIdentifier(notificationId, content, trigger);
            await UNUserNotificationCenter.Current.AddNotificationRequestAsync(request);
            return true;
        }
        catch
        {
            return false;
        }
#else
        await Task.CompletedTask;
        return false;
#endif
    }

#if WINDOWS
    private bool EnsureWindowsRegistered()
    {
        lock (_sync)
        {
            if (_registered)
            {
                return true;
            }

            try
            {
                AppNotificationManager.Default.NotificationInvoked += OnWindowsNotificationInvoked;
                AppNotificationManager.Default.Register();
                _registered = true;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static void OnWindowsNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        // App window is activated by Windows when the user taps the severe weather toast.
    }
#elif ANDROID
    private void EnsureAndroidChannel()
    {
        if (_channelCreated || !OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        var context = Android.App.Application.Context;
        if (context.GetSystemService(Context.NotificationService) is NotificationManager manager)
        {
            var channel = new NotificationChannel(ChannelId, ChannelName, NotificationImportance.High)
            {
                Description = "Real-time severe weather warnings and watches from the National Weather Service."
            };
            manager.CreateNotificationChannel(channel);
            _channelCreated = true;
        }
    }

    private sealed class AndroidPostNotificationsPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(33)
                ? [(Android.Manifest.Permission.PostNotifications, true)]
                : [];
    }
#endif

    private static string Truncate(string text, int maxLength)
    {
        var singleLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return singleLine.Length <= maxLength
            ? singleLine
            : $"{singleLine[..(maxLength - 1)].TrimEnd()}…";
    }

    public void Dispose()
    {
#if WINDOWS
        lock (_sync)
        {
            if (_registered)
            {
                try
                {
                    AppNotificationManager.Default.NotificationInvoked -= OnWindowsNotificationInvoked;
                    AppNotificationManager.Default.Unregister();
                }
                catch
                {
                    // Ignore shutdown errors.
                }
                finally
                {
                    _registered = false;
                }
            }
        }
#endif
    }
}
