using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.ViewModels;

public sealed partial class CurvePointEditor : ObservableObject
{
    private readonly CoolingEditor owner;
    private int temperature;
    private int duty;

    public CurvePointEditor(CoolingEditor owner, int index)
    {
        this.owner = owner;
        Index = index;
    }

    public int Index { get; }
    public string Label => $"Point {Index + 1}";
    public bool Editable => Index < CoolingSettings.PointCount - 1;
    public double MinimumTemperature => owner.TemperatureUnit.ToDisplay(CoolingSettings.MinCurveTemperature);
    public double MaximumTemperature => owner.TemperatureUnit.ToDisplay(CoolingSettings.MaxCurveTemperature);
    public double TemperatureStep => owner.TemperatureUnit.DisplayStep();
    public string TemperatureHelp => $"Temperature ({owner.TemperatureUnit.Symbol()})";

    public double Temperature
    {
        get => owner.TemperatureUnit.ToDisplay(temperature);
        set
        {
            if (!Editable || owner.RefreshingTemperatures || value == Temperature)
                return;
            int previous = temperature;
            if (double.IsFinite(value))
                owner.MovePoint(Index, owner.TemperatureUnit.WholeCelsius(Math.Clamp(value, MinimumTemperature, MaximumTemperature)), duty);
            if (temperature == previous)
                OnPropertyChanged();
        }
    }

    public double Duty
    {
        get => duty;
        set
        {
            if (!Editable || value == duty)
                return;
            int previous = duty;
            if (double.IsFinite(value))
                owner.MovePoint(Index, temperature, (int)Math.Round(Math.Clamp(value, 0, 100)));
            if (duty == previous)
                OnPropertyChanged();
        }
    }

    internal CurvePoint ToPoint() => new(temperature, duty);

    internal void RefreshTemperatureUnit()
    {
        OnPropertyChanged(nameof(MinimumTemperature));
        OnPropertyChanged(nameof(MaximumTemperature));
        OnPropertyChanged(nameof(TemperatureStep));
        OnPropertyChanged(nameof(TemperatureHelp));
        OnPropertyChanged(nameof(Temperature));
    }

    internal bool Set(CurvePoint point)
    {
        bool temperatureChanged = SetProperty(ref temperature, point.Temperature, nameof(Temperature));
        bool dutyChanged = SetProperty(ref duty, point.Duty, nameof(Duty));
        return temperatureChanged || dutyChanged;
    }
}

public sealed partial class CoolingEditor : ObservableObject
{
    // Matches the display order in the fan editor. The persisted enum values are kept stable.
    private static readonly CurvePreset[] Presets =
        [CurvePreset.Quiet, CurvePreset.Balanced, CurvePreset.Gaming, CurvePreset.Performance, CurvePreset.Custom];

    [ObservableProperty]
    private int fanModeIndex;

    [ObservableProperty]
    private int presetIndex;

    [ObservableProperty]
    private double fanDuty = 55;

    [ObservableProperty]
    private double pumpDuty = 75;

    private bool loading;
    public ReadOnlyObservableCollection<CurvePointEditor> Points { get; }
    public TemperatureUnit TemperatureUnit { get; private set; }
    internal bool RefreshingTemperatures { get; private set; }
    public string CurveInstructions =>
        $"Drag a point or enter values below. At {TemperatureUnit.Format(CoolingSettings.MaxCurveTemperature)} the fan runs at full speed.";

    public CoolingEditor()
    {
        Points = new(new ObservableCollection<CurvePointEditor>(
            Enumerable.Range(0, CoolingSettings.PointCount).Select(index => new CurvePointEditor(this, index))));
        Load(new());
    }

    public bool IsCurve => FanModeIndex == (int)FanMode.Curve;
    public bool IsFixed => FanModeIndex == (int)FanMode.Fixed;
    public event Action? CurveChanged;

    public void SetTemperatureUnit(TemperatureUnit unit)
    {
        if (TemperatureUnit == unit)
            return;

        TemperatureUnit = unit;
        RefreshingTemperatures = true;
        try
        {
            foreach (var point in Points)
                point.RefreshTemperatureUnit();
            OnPropertyChanged(nameof(CurveInstructions));
        }
        finally { RefreshingTemperatures = false; }
        CurveChanged?.Invoke();
    }

    partial void OnFanModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsCurve));
        OnPropertyChanged(nameof(IsFixed));
    }

    partial void OnPresetIndexChanged(int value)
    {
        if (!loading && value >= 0 && value < Presets.Length && Presets[value] != CurvePreset.Custom)
            SetCurve(CoolingSettings.PresetCurve(Presets[value]));
    }

    private void SetCurve(IReadOnlyList<CurvePoint> curve)
    {
        for (int index = 0; index < Points.Count; index++)
            Points[index].Set(curve[index]);
        CurveChanged?.Invoke();
    }

    public void MovePoint(int index, int temperature, int duty)
    {
        if (index < 0 || index >= Points.Count - 1)
            return;
        int minimum = index == 0 ? CoolingSettings.MinCurveTemperature : Points[index - 1].ToPoint().Temperature + 1;
        int maximum = Points[index + 1].ToPoint().Temperature - 1;
        if (Points[index].Set(new(Math.Clamp(temperature, minimum, maximum), Math.Clamp(duty, 0, 100))))
        {
            PresetIndex = Array.IndexOf(Presets, CurvePreset.Custom);
            CurveChanged?.Invoke();
        }
    }

    public void Load(CoolingSettings settings)
    {
        loading = true;
        FanModeIndex = (int)settings.FanMode;
        var preset = settings.Preset == CurvePreset.Custom && settings.Curve.SequenceEqual(CoolingSettings.PresetCurve(CurvePreset.Gaming))
            ? CurvePreset.Gaming : settings.Preset;
        PresetIndex = Array.IndexOf(Presets, preset);
        FanDuty = settings.FanDuty;
        PumpDuty = settings.PumpDuty;
        SetCurve(settings.Curve);
        loading = false;
    }

    public CoolingSettings Snapshot()
    {
        if (PresetIndex < 0 || PresetIndex >= Presets.Length)
            throw new ArgumentException("Choose a fan curve preset.");
        if (!double.IsFinite(FanDuty) || !double.IsFinite(PumpDuty))
            throw new ArgumentException("Enter a valid fan and pump duty.");
        var settings = new CoolingSettings
        {
            FanMode = (FanMode)FanModeIndex,
            Preset = Presets[PresetIndex],
            FanDuty = (int)Math.Round(FanDuty),
            PumpDuty = (int)Math.Round(PumpDuty),
            Curve = [.. Points.Select(point => point.ToPoint())]
        };
        return settings.IsValid() ? settings : throw new ArgumentException("Check the fan curve and pump duty.");
    }
}
