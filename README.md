# EVGA CLC Control

EVGA CLC Control is an independent Windows 11 desktop application for the EVGA CLC 240 liquid cooler. It uses WinUI 3 for the interface and WinUSB to communicate with the cooler.

## Features

- Live coolant temperature, fan speed, and pump speed with a 60- or 120-second history.
- Six-point fan curves, fixed fan duty, pump duty control, and K-Boost.
- Static, spectrum, breathing, and temperature-reactive RGB lighting, plus an off mode.
- Built-in Balanced, Quiet, Gaming, and Performance profiles, with support for custom profiles.
- Thermal notifications, optional automatic K-Boost, and Celsius or Fahrenheit display.
- Notification area controls, optional launch at sign-in, and a simulator for use without hardware.

## Build and run

Use Windows 11 x64 and the .NET 8 SDK. The solution can also be opened in Visual Studio with the WinUI application development workload. [Microsoft WinUI development setup](https://learn.microsoft.com/windows/apps/windows-app-sdk/set-up-your-development-environment)

Publish and launch the portable application from the repository root in PowerShell.

```powershell
dotnet publish .\src\EVGACLCControl\EVGACLCControl.csproj -c Release -p:Platform=x64 --self-contained true -o .\artifacts\win-x64
.\artifacts\win-x64\EVGACLCControl.exe
```

Keep the published folder together. It contains the .NET and Windows App SDK runtimes. To try the dashboard without a cooler, launch the executable with `--simulate`.

For a physical cooler, install WinUSB for the EVGA 690LC interface if needed. The controller runs as a standard Windows user once the driver is in place. [Hardware setup and troubleshooting](docs/user-guide.md)

## Development

Run the portable checks from the repository root on Windows or Linux with the .NET 8 SDK.

```shell
dotnet run --project tests/EVGACLCControl.Core.Checks
```

See the [development guide](docs/development.md) for the project layout, build commands, hardware verification, and protocol references.
