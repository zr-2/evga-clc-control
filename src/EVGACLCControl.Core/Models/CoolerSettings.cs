using System.Collections.Immutable;

namespace EVGACLCControl.Core.Models;

public enum FanMode { Curve, Fixed }
public enum CurvePreset { Quiet, Balanced, Performance, Custom, Gaming }
public enum LightingMode { Static, Rainbow, Breathing, Temperature, Off }
public enum AppTheme { System, Light, Dark }

public readonly record struct CurvePoint(int Temperature, int Duty);

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public Rgb Scale(double scale) => Lerp(default, this, scale);

    public static Rgb Lerp(Rgb from, Rgb to, double progress)
    {
        double blend = Math.Clamp(progress, 0, 1);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * blend);
        return new(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }
}

public sealed record LightingSettings
{
    public LightingMode Mode { get; init; }
    public Rgb Primary { get; init; } = new(80, 170, 255);
    public Rgb Secondary { get; init; } = new(145, 86, 255);
    public Rgb Cool { get; init; } = new(31, 131, 255);
    public Rgb Warm { get; init; } = new(255, 171, 50);
    public Rgb Critical { get; init; } = new(255, 36, 39);
    public int Brightness { get; init; } = 100;
    public int RainbowSpeed { get; init; } = 3;
    public int SecondsPerColor { get; init; } = 2;
    public bool DualColor { get; init; }
    public int CoolTemperature { get; init; } = 28;
    public int WarmTemperature { get; init; } = 38;
    public int CriticalTemperature { get; init; } = 48;

    public Rgb AtTemperature(double temperature)
    {
        if (temperature <= WarmTemperature)
            return Rgb.Lerp(Cool, Warm,
                (temperature - CoolTemperature) / (WarmTemperature - CoolTemperature));
        return Rgb.Lerp(Warm, Critical,
            (temperature - WarmTemperature) / (CriticalTemperature - WarmTemperature));
    }

    internal Rgb ReactiveColorAt(double temperature) => AtTemperature(temperature).Scale(Brightness / 100.0);

    public bool IsValid() => Enum.IsDefined(Mode) && Brightness is >= 0 and <= 100
        && RainbowSpeed is >= 1 and <= 6 && SecondsPerColor is >= 1 and <= 255
        && CoolTemperature >= 20 && CoolTemperature < WarmTemperature
        && WarmTemperature < CriticalTemperature && CriticalTemperature <= 60;
}

public sealed record CoolingSettings
{
    public const int MinCurveTemperature = 20;
    public const int MaxCurveTemperature = 60;
    public const int MinPumpDuty = 50;
    public const int PointCount = 6;

    public FanMode FanMode { get; init; }
    public CurvePreset Preset { get; init; } = CurvePreset.Balanced;
    public ImmutableArray<CurvePoint> Curve { get; init; } = PresetCurve(CurvePreset.Balanced);
    public int FanDuty { get; init; } = 55;
    public int PumpDuty { get; init; } = 75;

    public static ImmutableArray<CurvePoint> PresetCurve(CurvePreset preset)
    {
        int[] duties = preset switch
        {
            CurvePreset.Quiet => [20, 25, 32, 48, 72, 100],
            CurvePreset.Gaming => [34, 43, 58, 75, 92, 100],
            CurvePreset.Performance => [42, 52, 66, 82, 96, 100],
            _ => [30, 37, 49, 66, 86, 100]
        };
        return [.. duties.Select((duty, index) => new CurvePoint(20 + index * 8, duty))];
    }

    public bool IsValid() => Enum.IsDefined(FanMode) && Enum.IsDefined(Preset)
        && FanDuty is >= 0 and <= 100 && PumpDuty is >= MinPumpDuty and <= 100
        && IsValidCurve(Curve);

    public static bool IsValidCurve(ImmutableArray<CurvePoint> curve)
    {
        if (curve.IsDefaultOrEmpty || curve.Length != PointCount || curve[^1] != new CurvePoint(60, 100))
            return false;
        int previousTemperature = MinCurveTemperature - 1;
        foreach (var point in curve)
        {
            if (point.Temperature <= previousTemperature || point.Duty is < 0 or > 100)
                return false;
            previousTemperature = point.Temperature;
        }
        return true;
    }

    public int FanDutyAt(double temperature)
    {
        if (FanMode == FanMode.Fixed)
            return (int)Math.Round(FanDuty + (100 - FanDuty) * Math.Clamp(temperature - 59, 0, 1));
        if (temperature <= Curve[0].Temperature)
            return Curve[0].Duty;
        for (int index = 1; index < Curve.Length; index++)
        {
            var before = Curve[index - 1];
            var after = Curve[index];
            if (temperature <= after.Temperature)
            {
                double progress = (temperature - before.Temperature) / (after.Temperature - before.Temperature);
                return (int)Math.Round(before.Duty + (after.Duty - before.Duty) * progress);
            }
        }
        return 100;
    }
}

public sealed record CoolerProfile(Guid Id, string Name, CoolingSettings Cooling, LightingSettings Lighting)
{
    internal static ImmutableArray<CoolerProfile> Defaults { get; } =
    [
        CreatePreset("e1b89370-93bd-4b55-a055-eb00a909853f", CurvePreset.Balanced, 75),
        CreatePreset("c37b02c5-2079-41a4-a7c7-639462129650", CurvePreset.Quiet, 60),
        CreatePreset("54b52156-2f72-4ee4-82e3-974e8c307185", CurvePreset.Gaming, 85),
        CreatePreset("2f353a76-b2a8-47a0-b755-4796f2cc0397", CurvePreset.Performance, 100)
    ];

    public static CoolerProfile CreateDefault() => Defaults[0];

    private static CoolerProfile CreatePreset(string id, CurvePreset preset, int pumpDuty) =>
        new(Guid.Parse(id), preset.ToString(),
            new CoolingSettings { Preset = preset, Curve = CoolingSettings.PresetCurve(preset), PumpDuty = pumpDuty },
            new LightingSettings());
}

public sealed record AppSettings
{
    public bool UseSimulator { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public bool ThermalNotifications { get; init; } = true;
    public bool AutoBoost { get; init; } = true;
    public int WarningTemperature { get; init; } = 45;
    public AppTheme Theme { get; init; }
    public TemperatureUnit TemperatureUnit { get; init; }
}

public sealed record ProfileLibrary(Guid ActiveId, ImmutableArray<CoolerProfile> Profiles, AppSettings Settings)
{
    private const int CurrentDefaultsVersion = 1;

    public int DefaultsVersion { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public CoolerProfile ActiveProfile => Profiles.First(profile => profile.Id == ActiveId);

    public static ProfileLibrary CreateDefault()
    {
        var profiles = CoolerProfile.Defaults;
        return new(profiles[0].Id, profiles, new()) { DefaultsVersion = CurrentDefaultsVersion };
    }

    internal ProfileLibrary AddMissingDefaults()
    {
        if (DefaultsVersion >= CurrentDefaultsVersion)
            return this;

        var existingIds = Profiles.Select(profile => profile.Id).ToHashSet();
        var existingNames = Profiles.Select(profile => profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = CoolerProfile.Defaults.Where(profile =>
            !existingIds.Contains(profile.Id) && !existingNames.Contains(profile.Name));
        return this with
        {
            Profiles = Profiles.AddRange(missing),
            DefaultsVersion = CurrentDefaultsVersion
        };
    }

    public bool IsValid()
    {
        if (Settings is null || !Enum.IsDefined(Settings.Theme) || !Enum.IsDefined(Settings.TemperatureUnit)
            || Settings.WarningTemperature is < 30 or > 60
            || Profiles.IsDefaultOrEmpty || !Profiles.Any(profile => profile?.Id == ActiveId))
            return false;

        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return Profiles.All(profile => profile is not null && profile.Id != Guid.Empty && ids.Add(profile.Id)
            && !string.IsNullOrWhiteSpace(profile.Name) && profile.Name.Length <= 48 && names.Add(profile.Name)
            && profile.Cooling?.IsValid() == true && profile.Lighting?.IsValid() == true);
    }
}

public sealed record CoolerTelemetry(DateTimeOffset Timestamp, double Temperature, int FanRpm, int PumpRpm, string Firmware);

public sealed record ControllerState(bool Connected, bool Simulated, CoolerTelemetry? Telemetry, int? FanDuty,
    int? PumpDuty, bool BoostRequested, bool BoostApplied, bool ThermalWarning, string Detail)
{
    public static ControllerState Offline(bool simulated, bool boost, string detail) =>
        new(false, simulated, null, null, null, boost, false, false, detail);
}
