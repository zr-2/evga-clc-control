using CommunityToolkit.Mvvm.ComponentModel;
using System.Runtime.CompilerServices;
using EVGACLCControl.Core.Models;
using Microsoft.UI;
using Windows.UI;

namespace EVGACLCControl.ViewModels;

public sealed partial class LightingEditor : ObservableObject
{
    [ObservableProperty] private int modeIndex;
    [ObservableProperty] private Color primary;
    [ObservableProperty] private Color secondary;
    [ObservableProperty] private Color cool;
    [ObservableProperty] private Color warm;
    [ObservableProperty] private Color critical;
    [ObservableProperty] private double brightness;
    [ObservableProperty] private double rainbowSpeed;
    [ObservableProperty] private double secondsPerColor;
    [ObservableProperty] private bool dualColor;
    private double coolTemperatureCelsius;
    private double warmTemperatureCelsius;
    private double criticalTemperatureCelsius;
    private TemperatureUnit temperatureUnit;
    private bool refreshingTemperatures;

    public double MinimumTemperature => temperatureUnit.ToDisplay(20);
    public double MaximumTemperature => temperatureUnit.ToDisplay(60);
    public double TemperatureStep => temperatureUnit.DisplayStep();
    public string CoolTemperatureHeader => $"Cool ({temperatureUnit.Symbol()})";
    public string WarmTemperatureHeader => $"Warm ({temperatureUnit.Symbol()})";
    public string CriticalTemperatureHeader => $"Critical ({temperatureUnit.Symbol()})";

    public double CoolTemperature
    {
        get => temperatureUnit.ToDisplay(coolTemperatureCelsius);
        set => SetTemperature(ref coolTemperatureCelsius, value);
    }

    public double WarmTemperature
    {
        get => temperatureUnit.ToDisplay(warmTemperatureCelsius);
        set => SetTemperature(ref warmTemperatureCelsius, value);
    }

    public double CriticalTemperature
    {
        get => temperatureUnit.ToDisplay(criticalTemperatureCelsius);
        set => SetTemperature(ref criticalTemperatureCelsius, value);
    }

    private void SetTemperature(ref double celsius, double value, [CallerMemberName] string? propertyName = null)
    {
        if (!refreshingTemperatures)
            SetProperty(ref celsius, temperatureUnit.ToCelsius(value), propertyName);
    }

    public void SetTemperatureUnit(TemperatureUnit unit)
    {
        if (temperatureUnit == unit)
            return;

        temperatureUnit = unit;
        refreshingTemperatures = true;
        try
        {
            OnPropertyChanged(nameof(MinimumTemperature));
            OnPropertyChanged(nameof(MaximumTemperature));
            OnPropertyChanged(nameof(TemperatureStep));
            OnPropertyChanged(nameof(CoolTemperatureHeader));
            OnPropertyChanged(nameof(WarmTemperatureHeader));
            OnPropertyChanged(nameof(CriticalTemperatureHeader));
            OnPropertyChanged(nameof(CoolTemperature));
            OnPropertyChanged(nameof(WarmTemperature));
            OnPropertyChanged(nameof(CriticalTemperature));
        }
        finally { refreshingTemperatures = false; }
    }

    public bool IsStaticOrBreathing => ModeIndex is (int)LightingMode.Static or (int)LightingMode.Breathing;
    public bool IsBreathing => ModeIndex == (int)LightingMode.Breathing;
    public bool ShowSecondary => IsBreathing && DualColor;
    public bool IsRainbow => ModeIndex == (int)LightingMode.Rainbow;
    public bool IsTemperature => ModeIndex == (int)LightingMode.Temperature;
    public bool ShowBrightness => IsStaticOrBreathing || IsTemperature;

    partial void OnModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsStaticOrBreathing));
        OnPropertyChanged(nameof(IsBreathing));
        OnPropertyChanged(nameof(ShowSecondary));
        OnPropertyChanged(nameof(IsRainbow));
        OnPropertyChanged(nameof(IsTemperature));
        OnPropertyChanged(nameof(ShowBrightness));
    }

    partial void OnDualColorChanged(bool value) => OnPropertyChanged(nameof(ShowSecondary));

    public void Load(LightingSettings settings)
    {
        ModeIndex = (int)settings.Mode;
        Primary = ToColor(settings.Primary);
        Secondary = ToColor(settings.Secondary);
        Cool = ToColor(settings.Cool);
        Warm = ToColor(settings.Warm);
        Critical = ToColor(settings.Critical);
        Brightness = settings.Brightness;
        RainbowSpeed = settings.RainbowSpeed;
        SecondsPerColor = settings.SecondsPerColor;
        DualColor = settings.DualColor;
        SetProperty(ref coolTemperatureCelsius, settings.CoolTemperature, nameof(CoolTemperature));
        SetProperty(ref warmTemperatureCelsius, settings.WarmTemperature, nameof(WarmTemperature));
        SetProperty(ref criticalTemperatureCelsius, settings.CriticalTemperature, nameof(CriticalTemperature));
    }

    public LightingSettings Snapshot()
    {
        int Whole(double value) => double.IsFinite(value) ? (int)Math.Round(value) : -1;
        var settings = new LightingSettings
        {
            Mode = (LightingMode)ModeIndex,
            Primary = ToRgb(Primary),
            Secondary = ToRgb(Secondary),
            Cool = ToRgb(Cool),
            Warm = ToRgb(Warm),
            Critical = ToRgb(Critical),
            Brightness = Whole(Brightness),
            RainbowSpeed = Whole(RainbowSpeed),
            SecondsPerColor = Whole(SecondsPerColor),
            DualColor = DualColor,
            CoolTemperature = Whole(coolTemperatureCelsius),
            WarmTemperature = Whole(warmTemperatureCelsius),
            CriticalTemperature = Whole(criticalTemperatureCelsius)
        };
        return settings.IsValid() ? settings : throw new ArgumentException(
            "Enter valid lighting values. Cool, warm, and critical temperatures must be in increasing order.");
    }

    private static Color ToColor(Rgb color) => ColorHelper.FromArgb(255, color.R, color.G, color.B);
    private static Rgb ToRgb(Color color) => new(color.R, color.G, color.B);
}
