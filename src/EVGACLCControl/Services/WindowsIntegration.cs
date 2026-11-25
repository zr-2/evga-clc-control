using System.Diagnostics;
using EVGACLCControl.Core.Models;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace EVGACLCControl.Services;

public sealed class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "EVGACLCControl";

    private static string Command => $"\"{Environment.ProcessPath ?? throw new InvalidOperationException("The application path is unavailable.")}\" --background";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            if (Command.Length > 260)
                throw new InvalidOperationException("Move the application to a shorter path to enable Windows startup.");
            key.SetValue(Name, Command);
        }
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }
}

public sealed class WindowsNotifications : IDisposable
{
    private AppNotificationManager? manager;
    private Action? showWindow;

    public string? Register(Action onActivated)
    {
        try
        {
            var candidate = AppNotificationManager.Default;
            if (!candidate.Setting.Equals(AppNotificationSetting.Unsupported))
            {
                showWindow = onActivated;
                candidate.NotificationInvoked += OnNotificationInvoked;
                try { candidate.Register(); }
                catch
                {
                    candidate.NotificationInvoked -= OnNotificationInvoked;
                    throw;
                }
                manager = candidate;
                return null;
            }
            return "Windows thermal notifications are unavailable on this system.";
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Notification registration failed: {0}", error);
            return $"Windows thermal notifications could not be registered. {error.Message}";
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        showWindow?.Invoke();

    public void ShowThermalWarning(double temperature, TemperatureUnit unit)
    {
        try
        {
            manager?.Show(new AppNotificationBuilder()
                .AddArgument("action", "dashboard")
                .AddText("Coolant temperature warning")
                .AddText($"The EVGA CLC reported {unit.Format(temperature, "0.0")}.")
                .BuildNotification());
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Unable to show thermal notification: {0}", error);
        }
    }

    public void Dispose()
    {
        if (manager is not { } registered)
            return;
        registered.NotificationInvoked -= OnNotificationInvoked;
        try { registered.Unregister(); }
        catch (Exception error) { Trace.TraceWarning("Notification cleanup failed: {0}", error); }
        manager = null;
    }
}
