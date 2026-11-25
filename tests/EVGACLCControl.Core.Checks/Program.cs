using System.Threading.Channels;
using EVGACLCControl.Core.Hardware;
using EVGACLCControl.Core.Models;
using EVGACLCControl.Core.Services;

if (args is ["--hardware-telemetry"])
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("The WinUSB telemetry check requires Windows.");
    using var cooler = WinUsbCooler.Open();
    cooler.Initialize();
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (int sample = 0; sample < 5; sample++)
    {
        if (sample > 0)
            await timer.WaitForNextTickAsync();
        var status = cooler.ReadTelemetry();
        Console.WriteLine($"{status.Timestamp:HH:mm:ss}  {status.Temperature:F1} °C  fan {status.FanRpm} RPM  pump {status.PumpRpm} RPM  firmware {status.Firmware}");
    }
    return;
}

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException(description);
}

static void Packet(byte[] actual, params byte[] expected) =>
    Check(actual.SequenceEqual(expected), $"Expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}");

var fahrenheit = TemperatureUnit.Fahrenheit;
Check(fahrenheit.ToDisplay(20) == 68 && fahrenheit.ToDisplay(60) == 140 && fahrenheit.ToDisplay(45) == 113,
    "Fahrenheit temperature setpoints");
Check(fahrenheit.WholeCelsius(104) == 40 && fahrenheit.WholeCelsius(113) == 45 && fahrenheit.DisplayStep(2) == 3.6,
    "Fahrenheit input and hysteresis preserve Celsius policy");

Packet(Asetek690LcProtocol.Initialize(), 0x10, 0, 0, 0, 0, 0, 0, 255, 0, 0, 45, 0, 0, 1, 0, 0, 1, 0, 1);
Packet(Asetek690LcProtocol.StatusRequest(), 0x14, 0, 0, 0);
Packet(Asetek690LcProtocol.SetFanCurve(new CoolingSettings().Curve),
    0x11, 0, 20, 28, 36, 44, 52, 60, 30, 37, 49, 66, 86, 100);
Packet(Asetek690LcProtocol.SetFixedFan(25), 0x11, 0, 0, 59, 60, 60, 60, 60, 25, 25, 100, 100, 100, 100);
Packet(Asetek690LcProtocol.SetPump(0), 0x13, 0x32);
Packet(Asetek690LcProtocol.SetPump(100), 0x13, 0x43);
Check(Asetek690LcProtocol.EffectivePumpDuty(75) == 74, "Pump duty quantization");
var telemetryBytes = new byte[32];
telemetryBytes[0] = 3; telemetryBytes[1] = 232;
telemetryBytes[8] = 9; telemetryBytes[9] = 196;
telemetryBytes[10] = 34; telemetryBytes[14] = 7;
telemetryBytes[23] = 2; telemetryBytes[24] = 9;
var telemetry = Asetek690LcProtocol.ParseStatus(telemetryBytes, DateTimeOffset.Now);
Check(telemetry is { Temperature: 34.7, FanRpm: 1000, PumpRpm: 2500, Firmware: "2.9.0.0" }, "Telemetry layout");
try
{
    Asetek690LcProtocol.ParseStatus(telemetryBytes.AsSpan(0, 10), DateTimeOffset.Now);
    throw new InvalidOperationException("Short telemetry packet accepted");
}
catch (InvalidDataException) { }

var rgb = new LightingSettings { Primary = new(100, 60, 20), Brightness = 50 };
var packets = Asetek690LcProtocol.SetLighting(rgb, 42, null);
Packet(packets[0], 0x10, 50, 30, 10, 0, 0, 0, 255, 0, 0, 42, 0, 0, 1, 0, 0, 1, 0, 1);
Packet(packets[1], 0x23, 0);
packets = Asetek690LcProtocol.SetLighting(rgb with { Mode = LightingMode.Rainbow, RainbowSpeed = 6 }, 45, null);
Packet(packets[0], 0x23, 6);
packets = Asetek690LcProtocol.SetLighting(rgb with { Mode = LightingMode.Breathing, SecondsPerColor = 3 }, 45, null);
Check(packets[0][11] == 3 && packets[0][14] == 1 && packets[0].AsSpan(4, 3).SequenceEqual(new byte[3]),
    "One-color breathing fades to black");
packets = Asetek690LcProtocol.SetLighting(rgb with { Mode = LightingMode.Breathing, DualColor = true }, 45, null);
Check(packets[0][4] != 0, "Dual-color breathing includes the second color");
packets = Asetek690LcProtocol.SetLighting(rgb with { Mode = LightingMode.Temperature }, 45, 38);
Check(packets[0][1] == 128 && packets[0][2] == 86 && packets[0][16] == 0, "Host-generated reactive color");
packets = Asetek690LcProtocol.SetLighting(rgb with { Mode = LightingMode.Off }, 45, null);
Check(packets[0][13] == 0 && packets[0][16] == 0, "LED blackout");

string directory = Path.Combine(Path.GetTempPath(), $"evga-check-{Guid.NewGuid():N}");
try
{
    var store = new ProfileStore(directory);
    var (defaults, initialWarning) = await store.LoadAsync();
    Check(defaults.IsValid() && initialWarning is null && defaults.ActiveProfile.Name == "Balanced"
        && defaults.Profiles.Select(profile => profile.Name).SequenceEqual(["Balanced", "Quiet", "Gaming", "Performance"]),
        "Fresh profile library");
    Check(defaults.Profiles.Select(profile => profile.Cooling.PumpDuty).SequenceEqual([75, 60, 85, 100])
        && defaults.Profiles.Select(profile => profile.Cooling.FanDutyAt(42)).Distinct().Count() == 4,
        "Default profiles have distinct fan and pump policies");
    var saved = defaults with { Settings = defaults.Settings with { UseSimulator = true, TemperatureUnit = fahrenheit } };
    await store.SaveAsync(saved);
    var (reloaded, warning) = await store.LoadAsync();
    Check(warning is null && reloaded.ActiveId == saved.ActiveId && reloaded.Settings == saved.Settings
        && reloaded.ActiveProfile.Cooling.Curve.SequenceEqual(saved.ActiveProfile.Cooling.Curve), "Profile persistence");
    var savedGaming = reloaded.Profiles.Single(profile => profile.Name == "Gaming").Cooling;
    Check(savedGaming.Preset == CurvePreset.Custom && savedGaming.Curve.SequenceEqual(CoolingSettings.PresetCurve(CurvePreset.Gaming)),
        "Gaming curve stays readable by previous versions");

    var legacyBalanced = CoolerProfile.CreateDefault() with { Id = Guid.NewGuid(), Lighting = rgb };
    var legacyQuiet = legacyBalanced with { Id = Guid.NewGuid(), Name = "quiet" };
    var legacy = new ProfileLibrary(legacyQuiet.Id, [legacyBalanced, legacyQuiet], saved.Settings);
    string path = Path.Combine(directory, "profiles.json");
    await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(
        new { legacy.ActiveId, legacy.Profiles, legacy.Settings }));
    var (upgraded, upgradeWarning) = await store.LoadAsync();
    Check(upgradeWarning is null && upgraded.ActiveId == legacy.ActiveId && upgraded.Settings == legacy.Settings
        && upgraded.Profiles.Select(profile => profile.Name).SequenceEqual(["Balanced", "quiet", "Gaming", "Performance"])
        && upgraded.Profiles[0].Id == legacyBalanced.Id && upgraded.Profiles[0].Lighting == rgb
        && upgraded.Profiles[1].Id == legacyQuiet.Id, "Legacy upgrade preserves user profiles and active selection");
    var (persistedUpgrade, _) = await store.LoadAsync();
    Check(persistedUpgrade.DefaultsVersion > 0, "Default profile upgrade is persisted");
    await store.SaveAsync(persistedUpgrade with { Profiles = persistedUpgrade.Profiles.RemoveAt(2) });
    var (afterDeletion, _) = await store.LoadAsync();
    Check(afterDeletion.Profiles.All(profile => profile.Name != "Gaming"), "Deleted defaults stay deleted");

    await File.WriteAllTextAsync(path, "broken");
    var (recovered, recoveryWarning) = await store.LoadAsync();
    Check(recovered.IsValid() && recoveryWarning is not null && Directory.GetFiles(directory, "profiles.invalid-*.json").Length == 1,
        "Corrupt profile recovery");
}
finally { Directory.Delete(directory, recursive: true); }

var factory = new TestDeviceFactory();
await using var controller = new CoolerController(factory);
var states = Channel.CreateUnbounded<ControllerState>();
controller.StateChanged += state => states.Writer.TryWrite(state);
int warnings = 0;
controller.ThermalLimitCrossed += _ => Interlocked.Increment(ref warnings);
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));

async Task<ControllerState> WaitForAsync(Func<ControllerState, bool> predicate)
{
    while (true)
    {
        var state = await states.Reader.ReadAsync(timeout.Token);
        if (predicate(state))
            return state;
    }
}

var profile = CoolerProfile.CreateDefault();
var settings = new AppSettings { UseSimulator = true };
factory.Temperature = 38;
controller.Update(profile, settings, false);
await WaitForAsync(state => state.Connected);
Check(factory.Applies == 1 && !factory.Boost, "Profile applied on connect");
controller.Update(profile, settings, true);
await WaitForAsync(state => state.BoostApplied);
Check(factory.Boost, "Manual boost applied");
controller.Update(profile, settings, false);
await WaitForAsync(state => state.Connected && !state.BoostApplied);
Check(!factory.Boost, "Disabling boost restores profile");
factory.Temperature = 46;
await WaitForAsync(state => state.ThermalWarning);
Check(factory.Boost && warnings == 1, "Thermal boost and alert");
controller.Reconnect();
await WaitForAsync(state => !state.Connected);
await WaitForAsync(state => state.Connected && state.BoostApplied);
Check(factory.Opens == 2 && warnings == 1, "Reconnection reapplies boost without duplicating alerts");
factory.Temperature = 42;
await WaitForAsync(state => state.Connected && !state.ThermalWarning);
Check(!factory.Boost, "Thermal boost clears below hysteresis");
Interlocked.Exchange(ref factory.InvalidReports, 1);
await WaitForAsync(state => !state.Connected && state.Detail == "Malformed USB report.");
await WaitForAsync(state => state.Connected);
Check(factory.Opens == 3, "Malformed replies trigger recovery instead of stopping telemetry");
Console.WriteLine("Protocol, profile storage, reconnect, boost, and thermal alert checks passed.");

sealed class TestDeviceFactory : ICoolerDeviceFactory
{
    public volatile int Temperature;
    public int Opens;
    public int Applies;
    public int InvalidReports;
    public bool Boost;

    public ICoolerDeviceService Open(bool simulate)
    {
        Opens++;
        return new TestDevice(this);
    }

    private sealed class TestDevice(TestDeviceFactory owner) : ICoolerDeviceService
    {
        public void Initialize() { }
        public CoolerTelemetry ReadTelemetry() => Interlocked.Exchange(ref owner.InvalidReports, 0) == 0
            ? new(DateTimeOffset.Now, owner.Temperature, 1000, 2500, "test")
            : throw new InvalidDataException("Malformed USB report.");
        public void ApplyCooling(CoolingSettings settings, bool boost) { owner.Applies++; owner.Boost = boost; }
        public void ApplyLighting(LightingSettings settings, int warningTemperature, double? temperature) { }
        public void Dispose() { }
    }
}
