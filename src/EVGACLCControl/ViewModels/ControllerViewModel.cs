using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EVGACLCControl.Core.Models;
using EVGACLCControl.Core.Services;
using EVGACLCControl.Services;
using Microsoft.UI.Dispatching;

namespace EVGACLCControl.ViewModels;

public sealed partial class ControllerViewModel(
    ProfileStore store, CoolerController controller, StartupRegistration startup, WindowsNotifications notifications)
    : ObservableObject
{
    private ProfileLibrary library = ProfileLibrary.CreateDefault();
    private DispatcherQueue? dispatcher;
    private bool ready;
    private bool forceSimulator;
    private bool simulatorSettingEdited;
    private bool refreshingTemperature;
    private double warningTemperatureCelsius = 45;
    private readonly SemaphoreSlim persistence = new(1, 1);

    [ObservableProperty] private bool isReady;
    [ObservableProperty] private bool manualBoost;
    [ObservableProperty] private string connectionText = "Disconnected";
    [ObservableProperty] private string connectionDetail = "Starting controller…";
    [ObservableProperty] private bool connected;
    [ObservableProperty] private string temperature = "—";
    [ObservableProperty] private string fanRpm = "—";
    [ObservableProperty] private string pumpRpm = "—";
    [ObservableProperty] private string fanDuty = "Duty —";
    [ObservableProperty] private string pumpDuty = "Duty —";
    [ObservableProperty] private string firmware = "—";
    [ObservableProperty] private string activeProfileName = "Balanced";
    [ObservableProperty] private string boostText = "Ready";
    [ObservableProperty] private bool thermalWarning;
    [ObservableProperty] private bool minimizeToTray = true;
    [ObservableProperty] private AppTheme appliedTheme;
    [ObservableProperty] private bool useSimulator;
    [ObservableProperty] private bool closeToTray = true;
    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int temperatureUnitIndex;
    [ObservableProperty] private TemperatureUnit appliedTemperatureUnit;
    [ObservableProperty] private bool thermalNotifications = true;
    [ObservableProperty] private bool autoBoost = true;
    [ObservableProperty] private bool startupEnabled;
    [ObservableProperty] private string notice = "";
    [ObservableProperty] private bool showNotice;
    [ObservableProperty] private bool noticeIsError;
    [ObservableProperty] private CoolerProfile? selectedProfile;
    [ObservableProperty] private IReadOnlyList<CoolerProfile> profiles = Array.Empty<CoolerProfile>();
    [ObservableProperty] private string profileName = "";

    public CoolingEditor Cooling { get; } = new();
    public LightingEditor Lighting { get; } = new();
    public ObservableCollection<CoolerTelemetry> History { get; } = new();
    public string TrayTooltip { get; private set; } = "EVGA CLC Control";
    public Guid ActiveProfileId => library.ActiveId;
    public string WarningTemperatureHeader => $"Warning temperature ({AppliedTemperatureUnit.Symbol()})";
    public double MinimumWarningTemperature => AppliedTemperatureUnit.ToDisplay(30);
    public double MaximumWarningTemperature => AppliedTemperatureUnit.ToDisplay(60);
    public double TemperatureStep => AppliedTemperatureUnit.DisplayStep();
    public string HysteresisText =>
        $"Automatic K-Boost clears once the coolant is {AppliedTemperatureUnit.DisplayStep(2):0.#} {AppliedTemperatureUnit.Symbol()} below the threshold.";

    public double WarningTemperature
    {
        get => AppliedTemperatureUnit.ToDisplay(warningTemperatureCelsius);
        set
        {
            if (!refreshingTemperature)
                SetProperty(ref warningTemperatureCelsius, AppliedTemperatureUnit.ToCelsius(value));
        }
    }

    public async Task InitializeAsync(DispatcherQueue uiDispatcher, bool simulate)
    {
        dispatcher = uiDispatcher;
        forceSimulator = simulate;
        try
        {
            (library, string? warning) = await store.LoadAsync();
            if (warning is not null)
                Report(warning, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report($"Could not load profiles. {error.Message}", true);
        }

        try { StartupEnabled = startup.IsEnabled; }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Report($"Could not read Windows startup registration. {error.Message}", true);
        }

        RefreshProfileList(library.ActiveId);
        LoadEditors(library.ActiveProfile);
        UseSimulator = forceSimulator || library.Settings.UseSimulator;
        CloseToTray = MinimizeToTray = library.Settings.MinimizeToTray;
        AppliedTheme = library.Settings.Theme;
        ThemeIndex = (int)AppliedTheme;
        warningTemperatureCelsius = library.Settings.WarningTemperature;
        AppliedTemperatureUnit = library.Settings.TemperatureUnit;
        TemperatureUnitIndex = (int)AppliedTemperatureUnit;
        OnPropertyChanged(nameof(WarningTemperature));
        ThermalNotifications = library.Settings.ThermalNotifications;
        AutoBoost = library.Settings.AutoBoost;

        controller.StateChanged += OnStateChanged;
        controller.ThermalLimitCrossed += OnThermalLimitCrossed;
        ready = IsReady = true;
        SendTarget();
    }

    private void SendTarget() =>
        controller.Update(library.ActiveProfile, library.Settings with { UseSimulator = forceSimulator || library.Settings.UseSimulator }, ManualBoost);

    partial void OnManualBoostChanged(bool value)
    {
        if (ready)
        {
            BoostText = value ? "Enabling K-Boost…" : "Restoring cooling policy…";
            SendTarget();
        }
    }

    partial void OnUseSimulatorChanged(bool value)
    {
        if (ready)
            simulatorSettingEdited = true;
    }

    partial void OnSelectedProfileChanged(CoolerProfile? value)
    {
        if (value is not null)
            ProfileName = value.Name;
    }

    partial void OnAppliedTemperatureUnitChanged(TemperatureUnit value)
    {
        Cooling.SetTemperatureUnit(value);
        Lighting.SetTemperatureUnit(value);
        refreshingTemperature = true;
        try
        {
            OnPropertyChanged(nameof(WarningTemperatureHeader));
            OnPropertyChanged(nameof(MinimumWarningTemperature));
            OnPropertyChanged(nameof(MaximumWarningTemperature));
            OnPropertyChanged(nameof(TemperatureStep));
            OnPropertyChanged(nameof(HysteresisText));
            OnPropertyChanged(nameof(WarningTemperature));
        }
        finally { refreshingTemperature = false; }
        if (Connected && History.Count > 0)
        {
            ShowTemperature(History[^1].Temperature, lastSimulated == true);
            OnPropertyChanged(nameof(TrayTooltip));
        }
    }

    public void Resume() => controller.Reconnect();

    [RelayCommand]
    private void Reconnect()
    {
        ConnectionDetail = "Reconnecting…";
        controller.Reconnect();
    }

    [RelayCommand]
    private void ToggleBoost()
    {
        if (ready)
            ManualBoost = !ManualBoost;
    }

    [RelayCommand]
    private void DismissNotice() => ShowNotice = false;

    public void Report(string message, bool error = false)
    {
        Notice = message;
        NoticeIsError = error;
        ShowNotice = true;
    }

    private bool? lastSimulated;

    private void OnStateChanged(ControllerState state) =>
        dispatcher?.TryEnqueue(() => ApplyControllerState(state));

    private void ApplyControllerState(ControllerState state)
    {
        if (!ready || state.Simulated != (forceSimulator || library.Settings.UseSimulator))
            return;

        if (lastSimulated != state.Simulated)
        {
            History.Clear();
            lastSimulated = state.Simulated;
        }

        Connected = state.Connected;
        ConnectionText = state.Connected
            ? state.Simulated ? "Connected: Simulator" : "Connected: EVGA CLC 240"
            : "Disconnected";
        ConnectionDetail = state.Detail;
        ThermalWarning = state.ThermalWarning;
        BoostText = (state.BoostApplied, state.BoostRequested, state.Connected) switch
        {
            (true, false, _) => "Thermal override active",
            (true, true, _) => "K-Boost active",
            (false, true, false) => "K-Boost pending connection",
            _ => "Ready"
        };

        if (state.Telemetry is { } telemetry)
        {
            ShowTemperature(telemetry.Temperature, state.Simulated);
            FanRpm = $"{telemetry.FanRpm:N0}";
            PumpRpm = $"{telemetry.PumpRpm:N0}";
            FanDuty = $"Estimated duty {state.FanDuty}%";
            PumpDuty = $"Commanded duty {state.PumpDuty}%";
            Firmware = telemetry.Firmware;
            if (History.Count == 0 || History[^1].Timestamp != telemetry.Timestamp)
            {
                var oldest = telemetry.Timestamp.AddSeconds(-120);
                while (History.Count > 0 && (History[0].Timestamp < oldest || History.Count >= 120))
                    History.RemoveAt(0);
                History.Add(telemetry);
            }
        }
        else
        {
            Temperature = FanRpm = PumpRpm = Firmware = "—";
            FanDuty = PumpDuty = "Duty —";
            TrayTooltip = $"EVGA CLC Control · {ConnectionText}";
        }
        OnPropertyChanged(nameof(TrayTooltip));
    }

    private void ShowTemperature(double celsius, bool simulated)
    {
        Temperature = AppliedTemperatureUnit.Format(celsius, "0.0");
        TrayTooltip = $"EVGA CLC Control · {Temperature}{(simulated ? " (Simulator)" : "")}";
    }

    private void OnThermalLimitCrossed(double temperature) =>
        dispatcher?.TryEnqueue(() => notifications.ShowThermalWarning(temperature, AppliedTemperatureUnit));

    private void LoadEditors(CoolerProfile profile)
    {
        Cooling.Load(profile.Cooling);
        Lighting.Load(profile.Lighting);
    }

    private void RefreshProfileList(Guid selectedId)
    {
        ActiveProfileName = library.ActiveProfile.Name;
        Profiles = library.Profiles.ToArray();
        SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == selectedId) ?? library.ActiveProfile;
        OnPropertyChanged(nameof(ActiveProfileId));
    }

    private async Task<bool> CommitAsync(Func<ProfileLibrary, ProfileLibrary> change, string success, Guid? selectedId = null)
    {
        if (!ready)
            return false;

        await persistence.WaitAsync();
        try
        {
            if (!ready)
                return false;
            var previous = library;
            var updated = change(previous);
            if (updated == previous)
                return true;
            await store.SaveAsync(updated);
            library = updated;
            if (updated.Profiles != previous.Profiles || updated.ActiveId != previous.ActiveId)
                RefreshProfileList(selectedId ?? updated.ActiveId);
            if (updated.ActiveId != previous.ActiveId)
                LoadEditors(updated.ActiveProfile);
            MinimizeToTray = updated.Settings.MinimizeToTray;
            AppliedTheme = updated.Settings.Theme;
            AppliedTemperatureUnit = updated.Settings.TemperatureUnit;
            SendTarget();
            Report(success);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Report(error.Message, true);
            return false;
        }
        finally { persistence.Release(); }
    }

    [RelayCommand]
    private Task ApplyCoolingAsync() => CommitAsync(current =>
    {
        int index = current.Profiles.IndexOf(current.ActiveProfile);
        return current with { Profiles = current.Profiles.SetItem(index, current.ActiveProfile with { Cooling = Cooling.Snapshot() }) };
    }, "Cooling settings saved.");

    [RelayCommand]
    private Task ApplyLightingAsync() => CommitAsync(current =>
    {
        int index = current.Profiles.IndexOf(current.ActiveProfile);
        return current with { Profiles = current.Profiles.SetItem(index, current.ActiveProfile with { Lighting = Lighting.Snapshot() }) };
    }, "Lighting settings saved.");

    private string ValidateProfileName(ProfileLibrary current, Guid? existingId = null)
    {
        string name = ProfileName.Trim();
        if (name.Length is < 1 or > 48)
            throw new ArgumentException("Enter a profile name with 1 to 48 characters.");
        if (current.Profiles.Any(profile => profile.Id != existingId
            && string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A profile with that name already exists.");
        return name;
    }

    [RelayCommand]
    private Task NewProfileAsync() => CommitAsync(current =>
    {
        var created = new CoolerProfile(Guid.NewGuid(), ValidateProfileName(current), Cooling.Snapshot(), Lighting.Snapshot());
        return current with { ActiveId = created.Id, Profiles = current.Profiles.Add(created) };
    }, "Profile saved and selected.");

    [RelayCommand]
    private Task RenameProfileAsync()
    {
        if (SelectedProfile is not { } selected)
            return Task.CompletedTask;
        return CommitAsync(current =>
        {
            var profile = current.Profiles.FirstOrDefault(profile => profile.Id == selected.Id)
                ?? throw new ArgumentException("The selected profile is unavailable.");
            return current with { Profiles = current.Profiles.Replace(profile, profile with { Name = ValidateProfileName(current, profile.Id) }) };
        }, "Profile renamed.", selected.Id);
    }

    [RelayCommand]
    private Task ActivateSelectedProfileAsync() =>
        SelectedProfile is { } selected ? ActivateProfileAsync(selected.Id) : Task.CompletedTask;

    public Task ActivateProfileAsync(Guid id) => CommitAsync(current =>
    {
        if (!current.Profiles.Any(profile => profile.Id == id))
            throw new ArgumentException("The selected profile is unavailable.");
        return current with { ActiveId = id };
    }, "Active profile updated.");

    public Task DeleteSelectedProfileAsync(Guid id) => CommitAsync(current =>
    {
        var remaining = current.Profiles.RemoveAll(profile => profile.Id == id);
        if (remaining.Length == current.Profiles.Length)
            return current;
        if (remaining.Length == 0)
            throw new ArgumentException("Keep at least one cooling profile.");
        return current with { Profiles = remaining, ActiveId = id == current.ActiveId ? remaining[0].Id : current.ActiveId };
    }, "Profile deleted.");

    [RelayCommand]
    private Task ApplyAlertsAsync() => CommitAsync(current =>
    {
        if (!double.IsFinite(WarningTemperature)
            || WarningTemperature < MinimumWarningTemperature || WarningTemperature > MaximumWarningTemperature)
            throw new ArgumentException($"Enter a warning temperature from {MinimumWarningTemperature:0.#} to {MaximumWarningTemperature:0.#} {AppliedTemperatureUnit.Symbol()}.");
        return current with { Settings = current.Settings with
        {
            WarningTemperature = AppliedTemperatureUnit.WholeCelsius(WarningTemperature),
            ThermalNotifications = ThermalNotifications,
            AutoBoost = AutoBoost
        }};
    }, "Thermal alert settings saved.");

    [RelayCommand]
    private async Task ApplySettingsAsync()
    {
        bool saved = await CommitAsync(current =>
        {
            if (!Enum.IsDefined((AppTheme)ThemeIndex))
                throw new ArgumentException("Choose a theme.");
            if (!Enum.IsDefined((TemperatureUnit)TemperatureUnitIndex))
                throw new ArgumentException("Choose a temperature unit.");
            return current with { Settings = current.Settings with
            {
                UseSimulator = forceSimulator && !simulatorSettingEdited ? current.Settings.UseSimulator : UseSimulator,
                MinimizeToTray = CloseToTray, Theme = (AppTheme)ThemeIndex,
                TemperatureUnit = (TemperatureUnit)TemperatureUnitIndex
            }};
        }, "App settings saved.");

        if (!saved)
            return;
        if (forceSimulator && simulatorSettingEdited)
        {
            forceSimulator = false;
            SendTarget();
        }
        simulatorSettingEdited = false;
    }

    [RelayCommand]
    private void ToggleStartup()
    {
        try
        {
            startup.SetEnabled(!StartupEnabled);
            StartupEnabled = startup.IsEnabled;
            Report(StartupEnabled ? "Windows startup enabled." : "Windows startup disabled.");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException
            or System.Security.SecurityException or InvalidOperationException)
        {
            Report($"Could not change Windows startup. {error.Message}", true);
        }
    }

    public async Task ShutdownAsync()
    {
        ready = IsReady = false;
        controller.StateChanged -= OnStateChanged;
        controller.ThermalLimitCrossed -= OnThermalLimitCrossed;
        await persistence.WaitAsync();
        persistence.Release();
    }
}
