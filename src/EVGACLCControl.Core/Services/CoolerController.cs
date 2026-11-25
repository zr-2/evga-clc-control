using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using EVGACLCControl.Core.Hardware;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Services;

public sealed class CoolerController : IAsyncDisposable
{
    private sealed record Target(CoolerProfile Profile, AppSettings Settings, bool ManualBoost);
    private sealed record AppliedLighting(LightingSettings Settings, int Threshold, Rgb? ReactiveColor);

    private readonly ICoolerDeviceFactory factory;
    private readonly CancellationTokenSource stopping = new();
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private readonly Task worker;
    private Target? target;
    private long tick;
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

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            Interlocked.Increment(ref tick);
            Signal();
        }
    }

    private async Task RunAsync()
    {
        var cancellationToken = stopping.Token;
        Task timer = TickAsync(cancellationToken);
        ICoolerDeviceService? device = null;
        bool? simulated = null;
        bool thermalWarning = false;
        bool pendingThermalNotification = false;
        int currentReconnect = -1;
        long lastTick = -1;
        long? failedAt = null;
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

                long currentTick = Volatile.Read(ref tick);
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
                    failedAt = null;
                    Publish(ControllerState.Offline(simulated.Value, current.ManualBoost, "Connecting…"));
                }

                if (device is null && failedAt is { } previousFailure
                    && Stopwatch.GetElapsedTime(previousFailure) < TimeSpan.FromSeconds(3))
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
                    void ApplyCooling()
                    {
                        bool boost = current.ManualBoost || (current.Settings.AutoBoost && thermalWarning);
                        var cooling = (current.Profile.Cooling, boost);
                        if (appliedCooling != cooling)
                        {
                            device.ApplyCooling(cooling.Cooling, boost);
                            appliedCooling = cooling;
                        }
                    }

                    ApplyCooling();
                    if (telemetry is null || currentTick != lastTick)
                    {
                        telemetry = device.ReadTelemetry();
                        lastTick = currentTick;
                    }

                    bool wasWarning = thermalWarning;
                    int threshold = current.Settings.WarningTemperature;
                    thermalWarning = thermalWarning
                        ? telemetry.Temperature > threshold - 2
                        : telemetry.Temperature > threshold;

                    if (!thermalWarning)
                        pendingThermalNotification = false;
                    else if (!wasWarning && current.Settings.ThermalNotifications)
                        pendingThermalNotification = true;

                    ApplyCooling();
                    var lighting = current.Profile.Lighting;
                    Rgb? reactiveColor = lighting.Mode == LightingMode.Temperature
                        ? lighting.AtTemperature(telemetry.Temperature).Scale(lighting.Brightness / 100.0)
                        : null;
                    var lightingTarget = new AppliedLighting(lighting, threshold, reactiveColor);
                    if (appliedLighting != lightingTarget)
                    {
                        device.ApplyLighting(lighting, threshold, telemetry.Temperature);
                        appliedLighting = lightingTarget;
                    }

                    failedAt = null;
                    bool effectiveBoost = appliedCooling!.Value.Boost;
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
                    failedAt = Stopwatch.GetTimestamp();
                    Publish(ControllerState.Offline(current.Settings.UseSimulator, current.ManualBoost, error.Message));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            Disconnect();
            try { await timer; }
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
