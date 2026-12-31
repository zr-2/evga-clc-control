using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using EVGACLCControl.Core.Hardware;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Services;

public sealed class CoolerController : IAsyncDisposable
{
    private static readonly TimeSpan TelemetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(3);
    private const int ThermalHysteresisCelsius = 2;

    private sealed record Target(CoolerProfile Profile, AppSettings Settings, bool ManualBoost);
    private sealed record AppliedLighting(LightingSettings Settings, int Threshold, Rgb? ReactiveColor);

    private readonly ICoolerDeviceFactory factory;
    private readonly CancellationTokenSource stopping = new();
    // A pending signal is enough. The worker reads the latest target and poll counter each time it wakes.
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private readonly Task worker;
    private Target? target;
    private long pollCounter;
    private int reconnectVersion;

    public event Action<ControllerState>? StateChanged;
    public event Action<double>? ThermalLimitCrossed;

    public CoolerController(ICoolerDeviceFactory factory)
    {
        this.factory = factory;
        worker = Task.Run(RunAsync);
    }

    public void Update(CoolerProfile profile, AppSettings settings, bool manualBoost)
    {
        Volatile.Write(ref target, new(profile, settings, manualBoost));
        Signal();
    }

    public void Reconnect()
    {
        Interlocked.Increment(ref reconnectVersion);
        Signal();
    }

    private void Signal() => changes.Writer.TryWrite(true);

    private async Task SchedulePollsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TelemetryInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            Interlocked.Increment(ref pollCounter);
            Signal();
        }
    }

    private async Task RunAsync()
    {
        var cancellationToken = stopping.Token;
        Task polling = SchedulePollsAsync(cancellationToken);
        ICoolerDeviceService? device = null;
        bool? simulated = null;
        bool thermalWarning = false;
        bool pendingThermalNotification = false;
        int currentReconnect = -1;
        long lastPoll = -1;
        long? lastFailureTimestamp = null;
        CoolerTelemetry? telemetry = null;
        (CoolingSettings Settings, bool Boost)? appliedCooling = null;
        AppliedLighting? appliedLighting = null;
        ControllerState? published = null;

        void Publish(ControllerState state)
        {
            if (state == published)
                return;
            published = state;
            StateChanged?.Invoke(state);
        }

        void Disconnect()
        {
            device?.Dispose();
            device = null;
            telemetry = null;
            appliedCooling = null;
            appliedLighting = null;
        }

        try
        {
            await foreach (bool _ in changes.Reader.ReadAllAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Volatile.Read(ref target) is not { } current)
                    continue;

                long requestedPoll = Volatile.Read(ref pollCounter);
                int requestedReconnect = Volatile.Read(ref reconnectVersion);
                if (simulated != current.Settings.UseSimulator || requestedReconnect != currentReconnect)
                {
                    if (simulated != current.Settings.UseSimulator)
                    {
                        thermalWarning = false;
                        pendingThermalNotification = false;
                    }
                    simulated = current.Settings.UseSimulator;
                    currentReconnect = requestedReconnect;
                    Disconnect();
                    lastFailureTimestamp = null;
                    Publish(ControllerState.Offline(simulated.Value, current.ManualBoost, "Connecting…"));
                }

                if (device is null && lastFailureTimestamp is { } previousFailure
                    && Stopwatch.GetElapsedTime(previousFailure) < ReconnectDelay)
                {
                    if (published is not null)
                        Publish(published with { BoostRequested = current.ManualBoost });
                    continue;
                }

                try
                {
                    if (device is null)
                    {
                        device = factory.Open(current.Settings.UseSimulator);
                        device.Initialize();
                    }

                    // Apply the configured cooling policy before reading the first sample after a connection.
                    bool ApplyCooling()
                    {
                        bool boost = current.ManualBoost || (current.Settings.AutoBoost && thermalWarning);
                        var coolingTarget = (Settings: current.Profile.Cooling, Boost: boost);
                        if (appliedCooling != coolingTarget)
                        {
                            device.ApplyCooling(coolingTarget.Settings, boost);
                            appliedCooling = coolingTarget;
                        }
                        return boost;
                    }

                    ApplyCooling();
                    if (telemetry is null || requestedPoll != lastPoll)
                    {
                        telemetry = device.ReadTelemetry();
                        lastPoll = requestedPoll;
                    }

                    bool wasWarning = thermalWarning;
                    int threshold = current.Settings.WarningTemperature;
                    thermalWarning = thermalWarning
                        ? telemetry.Temperature > threshold - ThermalHysteresisCelsius
                        : telemetry.Temperature > threshold;

                    if (!thermalWarning)
                        pendingThermalNotification = false;
                    else if (!wasWarning && current.Settings.ThermalNotifications)
                        pendingThermalNotification = true;

                    bool effectiveBoost = ApplyCooling();
                    var lighting = current.Profile.Lighting;
                    Rgb? reactiveColor = lighting.Mode == LightingMode.Temperature
                        ? lighting.ReactiveColorAt(telemetry.Temperature)
                        : null;
                    var lightingTarget = new AppliedLighting(lighting, threshold, reactiveColor);
                    if (appliedLighting != lightingTarget)
                    {
                        device.ApplyLighting(lighting, threshold, telemetry.Temperature);
                        appliedLighting = lightingTarget;
                    }

                    lastFailureTimestamp = null;
                    if (pendingThermalNotification)
                    {
                        pendingThermalNotification = false;
                        ThermalLimitCrossed?.Invoke(telemetry.Temperature);
                    }
                    Publish(new(true, current.Settings.UseSimulator, telemetry,
                        effectiveBoost ? 100 : current.Profile.Cooling.FanDutyAt(telemetry.Temperature),
                        effectiveBoost ? 100 : Asetek690LcProtocol.EffectivePumpDuty(current.Profile.Cooling.PumpDuty),
                        current.ManualBoost, effectiveBoost, thermalWarning, ""));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception or UnauthorizedAccessException)
                {
                    if (pendingThermalNotification && telemetry is not null)
                    {
                        pendingThermalNotification = false;
                        ThermalLimitCrossed?.Invoke(telemetry.Temperature);
                    }
                    Disconnect();
                    lastFailureTimestamp = Stopwatch.GetTimestamp();
                    Publish(ControllerState.Offline(current.Settings.UseSimulator, current.ManualBoost, error.Message));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            Disconnect();
            try { await polling; }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        await worker;
        stopping.Dispose();
    }
}
