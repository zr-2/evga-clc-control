using System.Buffers.Binary;
using System.Collections.Immutable;
using EVGACLCControl.Core.Models;

namespace EVGACLCControl.Core.Hardware;

// USB wire format documented by liquidctl's modern Asetek 690LC driver.
public static class Asetek690LcProtocol
{
    public const ushort VendorId = 0x2433;
    public const ushort ProductId = 0xB200;
    public const byte ReadEndpoint = 0x82;
    public const byte WriteEndpoint = 0x02;
    public const int ReadLength = 32;
    public const byte FlowRequestType = 0x40;
    public const byte FlowRequest = 0x02;
    public const ushort ClearToSend = 0x02;
    public const ushort FlushBuffers = 0x01;

    private const byte Configuration = 0x10;
    private const byte FanProfile = 0x11;
    private const byte PumpPwm = 0x13;
    private const byte Status = 0x14;
    private const byte Spectrum = 0x23;
    private const int PumpMinimumCode = 0x32;
    // liquidctl maps 50–100% to levels 0–17. The full-speed wire code is 0x43.
    private const int PumpLevels = 17;

    public static byte[] Initialize() => Configure(default, default, new(255, 0, 0), 45, 0, true, false, true);
    public static byte[] StatusRequest() => [Status, 0, 0, 0];

    public static byte[] SetFanCurve(ImmutableArray<CurvePoint> curve)
    {
        if (!CoolingSettings.IsValidCurve(curve))
            throw new ArgumentException("A valid six-point curve is required.", nameof(curve));
        return EncodeFanCurve(curve.AsSpan());
    }

    public static byte[] SetFixedFan(int duty)
    {
        int clamped = Math.Clamp(duty, 0, 100);
        return EncodeFanCurve([new(0, clamped), new(59, clamped),
            new(60, 100), new(60, 100), new(60, 100), new(60, 100)]);
    }

    private static byte[] EncodeFanCurve(ReadOnlySpan<CurvePoint> curve)
    {
        var packet = new byte[14];
        packet[0] = FanProfile;
        for (int index = 0; index < CoolingSettings.PointCount; index++)
        {
            packet[2 + index] = (byte)curve[index].Temperature;
            packet[8 + index] = (byte)curve[index].Duty;
        }
        return packet;
    }

    private static int PumpLevel(int duty) =>
        (int)Math.Round((Math.Clamp(duty, CoolingSettings.MinPumpDuty, 100) - 50) * PumpLevels / 50.0);

    public static byte[] SetPump(int duty) => [PumpPwm, (byte)(PumpMinimumCode + PumpLevel(duty))];
    public static int EffectivePumpDuty(int duty) => (int)Math.Round(50 + PumpLevel(duty) * 50.0 / PumpLevels);

    public static byte[][] SetLighting(LightingSettings lighting, int warningTemperature, double? temperature)
    {
        if (!lighting.IsValid())
            throw new ArgumentException("Invalid lighting settings.", nameof(lighting));

        var alert = new Rgb(255, 0, 0);
        double brightness = lighting.Brightness / 100.0;
        int threshold = Math.Clamp(warningTemperature, 0, 100);
        byte[] disableSpectrum = [Spectrum, 0];

        return lighting.Mode switch
        {
            LightingMode.Off =>
                [Configure(default, default, alert, threshold, 0, false, false, false)],
            LightingMode.Rainbow =>
                [[Spectrum, (byte)lighting.RainbowSpeed],
                    Configure(default, default, alert, threshold, 0, true, false, true)],
            LightingMode.Breathing =>
                [Configure(lighting.Primary.Scale(brightness),
                    lighting.DualColor ? lighting.Secondary.Scale(brightness) : default,
                    alert, threshold, lighting.SecondsPerColor, true, true, true), disableSpectrum],
            LightingMode.Temperature =>
                [Configure(lighting.AtTemperature(temperature ?? lighting.CoolTemperature).Scale(brightness),
                    default, alert, threshold, 0, true, false, false), disableSpectrum],
            _ =>
                [Configure(lighting.Primary.Scale(brightness), default, alert, threshold, 0, true, false, true),
                    disableSpectrum]
        };
    }

    private static byte[] Configure(Rgb first, Rgb second, Rgb alert, int threshold,
        int fadeSeconds, bool enabled, bool fading, bool alertEnabled) =>
        [Configuration, first.R, first.G, first.B, second.R, second.G, second.B, alert.R, alert.G, alert.B,
            (byte)threshold, (byte)fadeSeconds, 0, (byte)(enabled ? 1 : 0), (byte)(fading ? 1 : 0),
            0, (byte)(alertEnabled ? 1 : 0), 0, 1];

    public static CoolerTelemetry ParseStatus(ReadOnlySpan<byte> packet, DateTimeOffset timestamp)
    {
        if (packet.Length < 27 || packet[14] > 9 || packet[10] > 100)
            throw new InvalidDataException($"The cooler returned an invalid telemetry packet ({packet.Length} bytes).");

        return new(timestamp, packet[10] + packet[14] / 10.0,
            BinaryPrimitives.ReadUInt16BigEndian(packet),
            BinaryPrimitives.ReadUInt16BigEndian(packet[8..]),
            $"{packet[23]}.{packet[24]}.{packet[25]}.{packet[26]}");
    }
}
