using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Hardware;

// The controller owns a single session and calls it only from its background worker.
public interface ICoolerDeviceService : IDisposable
{
    void Initialize();
    CoolerTelemetry ReadTelemetry();
    void ApplyCooling(CoolingSettings settings, bool boost);
    void ApplyLighting(LightingSettings settings, int warningTemperature, double? temperature);
}

public interface ICoolerDeviceFactory
{
    ICoolerDeviceService Open(bool simulate);
}

public sealed class CoolerDeviceUnavailableException(string message) : IOException(message);
