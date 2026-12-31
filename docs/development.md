# Development

## Project layout

| Path | Responsibility |
| --- | --- |
| [src/EVGACLCControl](../src/EVGACLCControl) | WinUI 3 views, view models, and Windows tray, startup, and notification integration |
| [src/EVGACLCControl.Core](../src/EVGACLCControl.Core) | USB protocol and transport, simulator, controller loop, settings, and profile storage |
| [tests/EVGACLCControl.Core.Checks](../tests/EVGACLCControl.Core.Checks) | Portable checks for protocol packets, temperature conversion, profile storage, reconnect, K-Boost, and thermal alerts |

The controller owns one USB session on a background worker. It polls telemetry once a second and applies cooling and lighting updates when the requested values change. Profile storage uses Celsius for temperature values and replaces the profile file after a successful write.

## Build and check

Build the full solution on Windows 11 x64 with the .NET 8 SDK. The desktop project targets Windows SDK 10.0.26100.0. Follow the [README](../README.md#build-and-run) to create and run a self-contained publish folder.

```powershell
dotnet build .\EVGACLCControl.sln -c Release -p:Platform=x64
```

To create a single downloadable executable, use the `Standalone` publish profile. It bundles the .NET runtime, Windows App SDK runtime, and compiled WinUI resources. The runtime extracts these files during launch.

```powershell
dotnet publish .\src\EVGACLCControl\EVGACLCControl.csproj -c Release -p:Platform=x64 -p:PublishProfile=Standalone -o .\artifacts\standalone
```

Release builds omit debug symbols and the associated local build paths. A trusted Windows code-signing certificate lets Smart App Control verify the publisher. [Microsoft Smart App Control signing guidance](https://learn.microsoft.com/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control)

The automated checks run on either Windows or Linux.

```shell
dotnet run --project tests/EVGACLCControl.Core.Checks
```

To check live telemetry directly on Windows, exit the desktop controller from its tray menu first, then run the following command. The probe initializes the cooler, which changes its LED configuration, and then reads five samples at one-second intervals. Reopen the desktop controller to reapply your active profile.

```powershell
dotnet run --project .\tests\EVGACLCControl.Core.Checks -- --hardware-telemetry
```

## USB protocol

The WinUSB transport checks the device descriptor and the expected bulk endpoints before sending commands. Firmware initialization, status, cooling, and lighting are handled as separate transactions. The controller sends configuration with command `0x10` and fan curves with `0x11`. Fixed fan duty uses a flat fan curve up to 59 °C because the legacy direct-fan command `0x12` can conflict with curve control. Profile changes are reapplied over USB when the device connects.

Protocol references are the [liquidctl Asetek driver](https://github.com/liquidctl/liquidctl/blob/main/liquidctl/driver/asetek.py), the [liquidctl 690LC guide](https://github.com/liquidctl/liquidctl/blob/main/docs/asetek-690lc-guide.md), and the [WinUSB API documentation](https://learn.microsoft.com/windows-hardware/drivers/usbcon/using-winusb-api-to-communicate-with-a-usb-device).
