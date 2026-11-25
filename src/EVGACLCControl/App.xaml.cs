using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using EVGACLCControl.Core.Hardware;
using EVGACLCControl.Core.Services;
using EVGACLCControl.Services;
using EVGACLCControl.ViewModels;
using H.NotifyIcon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using Microsoft.Windows.AppLifecycle;

namespace EVGACLCControl;

public partial class App : Application
{
    private MainWindow? window;
    private ControllerViewModel? viewModel;
    private ServiceProvider? services;
    private TaskbarIcon? tray;
    private AppInstance? primaryInstance;
    private bool exiting;

    private static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EVGACLCControl");

    public App()
    {
        UnhandledException += (_, args) => RecordError(args.Exception);
        try { InitializeComponent(); }
        catch (Exception error)
        {
            RecordError(error);
            throw;
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { await LaunchAsync(); }
        catch (Exception error)
        {
            RecordError(error);
            throw;
        }
    }

    private static void RecordError(Exception error)
    {
        Trace.TraceError("{0}", error);
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(Path.Combine(DataDirectory, "last-error.log"), $"{DateTimeOffset.Now:O}{Environment.NewLine}{error}");
        }
        catch (Exception secondary) when (secondary is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError("Could not write the application error log: {0}", secondary);
        }
    }

    private async Task LaunchAsync()
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        primaryInstance = AppInstance.FindOrRegisterForKey("EVGACLCControl.Main");
        if (!primaryInstance.IsCurrent)
        {
            try { await primaryInstance.RedirectActivationToAsync(activation); }
            finally { Exit(); }
            return;
        }

        string[] flags = Environment.GetCommandLineArgs();
        bool background = flags.Contains("--background", StringComparer.OrdinalIgnoreCase);
        bool simulate = flags.Contains("--simulate", StringComparer.OrdinalIgnoreCase);
        var registrations = new ServiceCollection();
        registrations.AddSingleton(new ProfileStore(DataDirectory));
        registrations.AddSingleton<ICoolerDeviceFactory, WindowsCoolerFactory>();
        registrations.AddSingleton<CoolerController>();
        registrations.AddSingleton<StartupRegistration>();
        registrations.AddSingleton<WindowsNotifications>();
        registrations.AddSingleton<ControllerViewModel>();
        services = registrations.BuildServiceProvider();

        viewModel = services.GetRequiredService<ControllerViewModel>();
        window = new MainWindow(viewModel);
        primaryInstance.Activated += OnRedirectedActivation;
        window.AppWindow.Closing += OnWindowClosing;
        viewModel.PropertyChanged += OnViewModelChanged;
        string? notificationWarning = services.GetRequiredService<WindowsNotifications>().Register(QueueShowWindow);
        await viewModel.InitializeAsync(window.DispatcherQueue, simulate);
        if (notificationWarning is not null)
            viewModel.Report(notificationWarning, true);

        try
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception error)
        {
            viewModel.Report($"Windows power events are unavailable. {error.Message}", true);
        }

        try
        {
            tray = new TaskbarIcon
            {
                ToolTipText = viewModel.TrayTooltip,
                IconSource = new BitmapImage(new Uri("ms-appx:///Assets/Cooler.ico")),
                LeftClickCommand = new RelayCommand(QueueShowWindow)
            };
            RefreshTrayMenu();
            tray.ForceCreate(enablesEfficiencyMode: false);
        }
        catch (Exception error)
        {
            tray?.Dispose();
            tray = null;
            viewModel.Report($"The notification area icon could not be created. {error.Message}", true);
        }

        if (!background || tray is null)
            ShowWindow();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume)
            viewModel?.Resume();
    }

    private void OnRedirectedActivation(object? sender, AppActivationArguments args) => QueueShowWindow();

    private void QueueShowWindow() => window?.DispatcherQueue.TryEnqueue(ShowWindow);

    private void ShowWindow()
    {
        if (exiting || window is null)
            return;
        window.AppWindow.Show();
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        window.Activate();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (tray is null || viewModel is null)
            return;
        switch (args.PropertyName)
        {
            case nameof(ControllerViewModel.TrayTooltip):
                tray.ToolTipText = viewModel.TrayTooltip;
                break;
            case nameof(ControllerViewModel.Profiles):
            case nameof(ControllerViewModel.ActiveProfileId):
            case nameof(ControllerViewModel.ManualBoost):
                RefreshTrayMenu();
                break;
        }
    }

    private void RefreshTrayMenu()
    {
        if (tray is null || viewModel is null)
            return;
        var vm = viewModel;
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Open EVGA CLC Control", Command = new RelayCommand(QueueShowWindow) });
        menu.Items.Add(new MenuFlyoutItem
        {
            Text = vm.ManualBoost ? "Turn K-Boost off" : "Turn K-Boost on",
            Command = vm.ToggleBoostCommand
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var profile in vm.Profiles)
        {
            menu.Items.Add(new MenuFlyoutItem
            {
                Text = profile.Id == vm.ActiveProfileId ? $"✓ {profile.Name}" : profile.Name,
                Command = new AsyncRelayCommand(() => vm.ActivateProfileAsync(profile.Id))
            });
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Exit", Command = new AsyncRelayCommand(ExitAsync) });
        tray.ContextFlyout = menu;
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (exiting)
            return;
        args.Cancel = true;
        window?.DispatcherQueue.TryEnqueue(() =>
        {
            if (exiting)
                return;
            if (viewModel is { MinimizeToTray: true } && tray is not null)
                sender.Hide();
            else
                _ = ExitAsync();
        });
    }

    private async Task ExitAsync()
    {
        if (exiting)
            return;
        exiting = true;
        try
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            if (primaryInstance is not null)
                primaryInstance.Activated -= OnRedirectedActivation;
            if (viewModel is not null)
            {
                viewModel.PropertyChanged -= OnViewModelChanged;
                await viewModel.ShutdownAsync();
            }
            tray?.Dispose();
            if (services is not null)
                await services.DisposeAsync();
        }
        catch (Exception error) { Trace.TraceError("Controller shutdown failed: {0}", error); }
        finally
        {
            window?.Close();
            Exit();
        }
    }
}
