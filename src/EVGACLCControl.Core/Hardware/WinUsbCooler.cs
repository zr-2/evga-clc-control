using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EVGACLCControl.Core.Models;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace EVGACLCControl.Core.Hardware;

[SupportedOSPlatform("windows")]
public sealed class WindowsCoolerFactory : ICoolerDeviceFactory
{
    public ICoolerDeviceService Open(bool simulate) => simulate ? new SimulatedCooler() : WinUsbCooler.Open();
}

[SupportedOSPlatform("windows")]
public sealed class WinUsbCooler : ICoolerDeviceService
{
    private const string HardwareId = "VID_2433&PID_B200";
    private const string RegistryPath = @"SYSTEM\CurrentControlSet\Enum\USB\" + HardwareId;
    private const int MaximumTelemetryAttempts = 3;
    private static readonly Guid UsbDeviceInterface = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    private readonly SafeFileHandle file;
    private readonly SafeWinUsbHandle usb;

    private WinUsbCooler(SafeFileHandle file, SafeWinUsbHandle usb)
    {
        this.file = file;
        this.usb = usb;
    }

    public static WinUsbCooler Open()
    {
        using var devices = Registry.LocalMachine.OpenSubKey(RegistryPath);
        if (devices is null)
            throw new CoolerDeviceUnavailableException("No EVGA 690LC USB device was found (2433:B200).");

        WinUsbCooler? result = null;
        Win32Exception? lastError = null;
        try
        {
            foreach (string instance in devices.GetSubKeyNames())
            {
                string instanceId = $@"USB\{HardwareId}\{instance}";
                var interfaceClasses = new HashSet<Guid> { UsbDeviceInterface };
                using var parameters = devices.OpenSubKey($@"{instance}\Device Parameters");
                foreach (string key in new[] { "DeviceInterfaceGUIDs", "DeviceInterfaceGUID" })
                {
                    string[] entries = parameters?.GetValue(key) switch
                    {
                        string[] list => list,
                        string single => [single],
                        _ => []
                    };
                    foreach (string entry in entries)
                    {
                        if (Guid.TryParse(entry, out Guid guid))
                            interfaceClasses.Add(guid);
                    }
                }

                WinUsbCooler? candidate = null;
                foreach (Guid interfaceClass in interfaceClasses)
                {
                    foreach (string path in GetInterfacePaths(interfaceClass, instanceId))
                    {
                        try { candidate = OpenPath(path); }
                        catch (Win32Exception error) { lastError = error; }
                        if (candidate is not null)
                            break;
                    }
                    if (candidate is not null)
                        break;
                }

                if (candidate is null)
                    continue;
                if (result is not null)
                {
                    candidate.Dispose();
                    throw new CoolerDeviceUnavailableException("Multiple 690LC devices are connected. Leave one attached to control it.");
                }
                result = candidate;
            }

            if (result is null)
                throw new CoolerDeviceUnavailableException(lastError is null
                    ? "No accessible cooler. Verify the USB connection and WinUSB driver (2433:B200)."
                    : $"The cooler could not be opened with WinUSB. Close other cooler software and verify the driver. {lastError.Message}");

            return result;
        }
        catch
        {
            result?.Dispose();
            throw;
        }
    }

    private static IEnumerable<string> GetInterfacePaths(Guid interfaceClass, string instanceId)
    {
        const uint presentOnly = 0;
        const uint bufferSmall = 0x1A;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (Native.CM_Get_Device_Interface_List_Size(out uint length, ref interfaceClass, instanceId, presentOnly) != 0
                || length <= 1)
                return [];

            var buffer = Marshal.AllocHGlobal(checked((int)length * sizeof(char)));
            try
            {
                uint status = Native.CM_Get_Device_Interface_List(ref interfaceClass, instanceId, buffer, length, presentOnly);
                if (status == bufferSmall)
                    continue;
                if (status != 0)
                    return [];
                var characters = new char[length];
                Marshal.Copy(buffer, characters, 0, characters.Length);
                return new string(characters).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return [];
    }

    private static WinUsbCooler OpenPath(string path)
    {
        const uint readWrite = 0xC0000000;
        const uint openExisting = 3;
        const uint overlapped = 0x40000000;
        var file = Native.CreateFile(path, readWrite, FileShare.ReadWrite, IntPtr.Zero, openExisting, overlapped, IntPtr.Zero);
        if (file.IsInvalid)
        {
            var error = LastError("Opening the USB interface");
            file.Dispose();
            throw error;
        }

        SafeWinUsbHandle? usb = null;
        try
        {
            Require(Native.WinUsb_Initialize(file, out usb), "Initializing the WinUSB interface");
            ValidateDescriptor(usb);
            foreach (byte pipe in new[] { Asetek690LcProtocol.ReadEndpoint, Asetek690LcProtocol.WriteEndpoint })
            {
                uint timeout = 1250;
                const uint transferTimeout = 3;
                Require(Native.WinUsb_SetPipePolicy(usb, pipe, transferTimeout, sizeof(uint), ref timeout),
                    "Setting the USB transfer timeout");
            }
            return new(file, usb);
        }
        catch
        {
            usb?.Dispose();
            file.Dispose();
            throw;
        }
    }

    private static void ValidateDescriptor(SafeWinUsbHandle usb)
    {
        var descriptor = new byte[18];
        Require(Native.WinUsb_GetDescriptor(usb, 1, 0, 0, descriptor, (uint)descriptor.Length, out uint length),
            "Reading the USB device descriptor");
        if (length != descriptor.Length || descriptor[0] != descriptor.Length || descriptor[1] != 1
            || BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(8)) != Asetek690LcProtocol.VendorId
            || BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(10)) != Asetek690LcProtocol.ProductId)
            throw new Win32Exception(13, "The USB descriptor does not match VID 2433 and PID B200.");

        Require(Native.WinUsb_QueryInterfaceSettings(usb, 0, out var settings), "Reading the USB interface descriptor");
        const int bulkPipe = 2;
        bool hasRead = false;
        bool hasWrite = false;
        for (byte index = 0; index < settings.EndpointCount; index++)
        {
            Require(Native.WinUsb_QueryPipe(usb, 0, index, out var pipe), "Reading a USB endpoint descriptor");
            if (pipe.Type != bulkPipe)
                continue;
            hasRead |= pipe.Id == Asetek690LcProtocol.ReadEndpoint;
            hasWrite |= pipe.Id == Asetek690LcProtocol.WriteEndpoint;
        }
        if (!hasRead || !hasWrite)
            throw new Win32Exception(13, "The USB interface does not expose the expected 690LC bulk endpoints.");
    }

    public void Initialize()
    {
        FlowControl(Asetek690LcProtocol.ClearToSend);
        Exchange(Asetek690LcProtocol.Initialize());
    }

    public CoolerTelemetry ReadTelemetry()
    {
        // Some firmware leaves the second lighting reply queued after a two-command transaction.
        // Start a fresh status transaction if a reply has the wrong shape.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var reply = Exchange(Asetek690LcProtocol.StatusRequest());
                return Asetek690LcProtocol.ParseStatus(reply, DateTimeOffset.Now);
            }
            catch (InvalidDataException) when (attempt + 1 < MaximumTelemetryAttempts) { }
        }
    }

    public void ApplyCooling(CoolingSettings settings, bool boost)
    {
        int pump = boost ? 100 : settings.PumpDuty;
        Exchange(Asetek690LcProtocol.SetPump(pump));
        Exchange(boost || settings.FanMode == FanMode.Fixed
            ? Asetek690LcProtocol.SetFixedFan(boost ? 100 : settings.FanDuty)
            : Asetek690LcProtocol.SetFanCurve(settings.Curve));
    }

    public void ApplyLighting(LightingSettings settings, int warningTemperature, double? temperature) =>
        Exchange(Asetek690LcProtocol.SetLighting(settings, warningTemperature, temperature));

    private void FlowControl(ushort value)
    {
        var setup = new Native.SetupPacket
        {
            RequestType = Asetek690LcProtocol.FlowRequestType,
            Request = Asetek690LcProtocol.FlowRequest,
            Value = value
        };
        Require(Native.WinUsb_ControlTransfer(usb, setup, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero),
            "Sending the cooler’s USB flow-control request");
    }

    private ReadOnlySpan<byte> Exchange(params byte[][] commands)
    {
        FlowControl(Asetek690LcProtocol.FlushBuffers);
        Require(Native.WinUsb_FlushPipe(usb, Asetek690LcProtocol.ReadEndpoint), "Flushing buffered USB replies");
        foreach (byte[] command in commands)
        {
            Require(Native.WinUsb_WritePipe(usb, Asetek690LcProtocol.WriteEndpoint, command,
                (uint)command.Length, out uint sent, IntPtr.Zero), $"Writing cooler command 0x{command[0]:X2}");
            if (sent != command.Length)
                throw new IOException("The cooler received a partial command.");
        }

        var response = new byte[Asetek690LcProtocol.ReadLength];
        Require(Native.WinUsb_ReadPipe(usb, Asetek690LcProtocol.ReadEndpoint, response, (uint)response.Length,
            out uint received, IntPtr.Zero), $"Reading the reply to cooler command 0x{commands[^1][0]:X2}");
        if (received == 0)
            throw new IOException("The cooler returned an empty response.");
        return response.AsSpan(0, checked((int)received));
    }

    private static void Require(bool success, string operation)
    {
        if (!success)
            throw LastError(operation);
    }

    private static Win32Exception LastError(string operation)
    {
        int code = Marshal.GetLastPInvokeError();
        return new(code, $"{operation}: {new Win32Exception(code).Message}");
    }

    public void Dispose()
    {
        usb.Dispose();
        file.Dispose();
    }

    private sealed class SafeWinUsbHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeWinUsbHandle() : base(ownsHandle: true) { }
        protected override bool ReleaseHandle() => Native.WinUsb_Free(handle);
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct SetupPacket
        {
            public byte RequestType;
            public byte Request;
            public ushort Value;
            public ushort Index;
            public ushort Length;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct InterfaceDescriptor
        {
            public byte Length;
            public byte DescriptorType;
            public byte InterfaceNumber;
            public byte AlternateSetting;
            public byte EndpointCount;
            public byte InterfaceClass;
            public byte InterfaceSubClass;
            public byte InterfaceProtocol;
            public byte InterfaceIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PipeInformation
        {
            public int Type;
            public byte Id;
            public ushort MaximumPacketSize;
            public byte Interval;
        }

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern uint CM_Get_Device_Interface_List_Size(out uint length, ref Guid interfaceClass, string instanceId, uint flags);

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern uint CM_Get_Device_Interface_List(ref Guid interfaceClass, string instanceId, IntPtr buffer, uint length, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        public static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_Initialize(SafeFileHandle file, out SafeWinUsbHandle usb);

        [DllImport("winusb.dll")]
        public static extern bool WinUsb_Free(IntPtr usb);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_GetDescriptor(SafeWinUsbHandle usb, byte type, byte index, ushort language,
            [Out] byte[] buffer, uint length, out uint transferred);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryInterfaceSettings(SafeWinUsbHandle usb, byte alternate, out InterfaceDescriptor settings);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryPipe(SafeWinUsbHandle usb, byte alternate, byte index, out PipeInformation information);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_SetPipePolicy(SafeWinUsbHandle usb, byte pipe, uint policy, uint length, ref uint value);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ControlTransfer(SafeWinUsbHandle usb, SetupPacket packet, IntPtr buffer,
            uint length, IntPtr transferred, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_FlushPipe(SafeWinUsbHandle usb, byte pipe);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_WritePipe(SafeWinUsbHandle usb, byte pipe, byte[] buffer, uint length,
            out uint written, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ReadPipe(SafeWinUsbHandle usb, byte pipe, [Out] byte[] buffer, uint length,
            out uint read, IntPtr overlapped);
    }
}
