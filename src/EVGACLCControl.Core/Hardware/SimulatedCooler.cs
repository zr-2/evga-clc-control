using System.Diagnostics;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Hardware;

public sealed class SimulatedCooler : ICoolerDeviceService
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private CoolingSettings cooling = new();
    private bool boost;

    public void Initialize() { }

    public CoolerTelemetry ReadTelemetry()
    {
        double seconds = clock.Elapsed.TotalSeconds;
        // A repeating load cycle crosses the default warning threshold so alerts can be exercised.
        double temperature = 37 + 10.5 * Math.Sin(seconds / 19 - 0.65)
            + 0.25 * Math.Sin(seconds / 2.1) - (boost ? 0.7 : 0);
        int fan = boost ? 100 : cooling.FanDutyAt(temperature);
        int pump = boost ? 100 : Asetek690LcProtocol.EffectivePumpDuty(cooling.PumpDuty);
        return new(DateTimeOffset.Now, Math.Round(temperature, 1),
            fan == 0 ? 0 : 350 + 2100 * fan / 100, 1200 + 1600 * pump / 100, "Simulation");
    }

    public void ApplyCooling(CoolingSettings settings, bool boost)
    {
        cooling = settings;
        this.boost = boost;
    }

    public void ApplyLighting(LightingSettings settings, int warningTemperature, double? temperature)
    {
        _ = Asetek690LcProtocol.SetLighting(settings, warningTemperature, temperature);
    }

    public void Dispose() { }
}
