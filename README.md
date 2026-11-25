# EVGA CLC Control

A native Windows 11 controller for the EVGA CLC 240. It uses C# on .NET 8, WinUI 3, Windows App SDK 2.7, and WinUSB. The desktop app runs as a standard Windows user.

## Run on Windows 11 x64

1. Download `EVGACLCControl-win-x64.zip` from the GitHub release, extract it to a permanent folder on your Windows drive, and launch `EVGACLCControl.exe`. Keep the executable, DLLs, and `Assets` folder together. The release includes the .NET and Windows App SDK runtimes.
2. If the cooler is disconnected in the dashboard, use Device Manager to find **690LC** and check **Properties → Details → Hardware Ids** for `USB\VID_2433&PID_B200`.
3. Exit EVGA Flow Control and other cooler utilities. If the 690LC needs a driver, run the official Zadig tool, select the device with USB ID **2433:B200**, choose **WinUSB**, and select **Install Driver** or **Replace Driver**. Use **Options → List All Devices** if needed. Windows may prompt for administrator approval. [Zadig](https://zadig.akeo.ie/)
4. Open the controller or choose **Reconnect**. The title bar should show **Connected: EVGA CLC 240**, and the dashboard should receive a reading each second. If you want to return to EVGA Flow Control, restore its driver using Device Manager or reinstall the official EVGA driver.

If Windows Code Integrity logs an event 3077 for this app under the VerifiedAndReputableDesktop policy, Smart App Control has blocked the build before launch. A trusted code signature is the reliable way to distribute a build under that policy. App errors that occur after launch are recorded in `%LocalAppData%\EVGACLCControl\last-error.log`. [Microsoft signing guidance](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control)

To try the app without the cooler, launch with `--simulate` for the session, or enable **Use simulator** under **Settings** and select **Apply settings**. The simulator identifies itself in the title bar and periodically exceeds the default alert threshold.

Set **Temperature units** under **Settings** to Celsius or Fahrenheit and select **Apply settings**. The dashboard, tray, notifications, fan curve editor, and thermal and RGB setpoints use the selected unit. The cooler protocol and saved thresholds stay in Celsius. Temperature setpoints are rounded to the nearest whole degree Celsius when applied.

## Build from source

Open [EVGACLCControl.sln](EVGACLCControl.sln) in Visual Studio with the Windows application development workload, or run the following in PowerShell on Windows with the .NET 8 SDK.

```powershell
dotnet build .\EVGACLCControl.sln -c Release -p:Platform=x64
dotnet publish .\src\EVGACLCControl\EVGACLCControl.csproj -c Release -p:Platform=x64 --self-contained true -o .\artifacts\win-x64
.\artifacts\win-x64\EVGACLCControl.exe
```

Run the portable protocol, profile storage, and controller checks on Windows or Linux.

```powershell
dotnet run --project .\tests\EVGACLCControl.Core.Checks
```

For a direct Windows hardware check, exit the desktop controller from its tray menu first. This probe sends the 690LC initialization packet and reads five samples at one-second intervals. Initialization resets the LED configuration to the firmware settings requested by the probe.

```powershell
dotnet run --project .\tests\EVGACLCControl.Core.Checks -- --hardware-telemetry
```

## Controls and persistence

- **Dashboard** shows 60 or 120 seconds of coolant temperature, fan RPM, and pump RPM. Duty values come from the applied policy and the pump duty code. K-Boost requests 100% for both channels. Turning it off restores the active policy when the thermal override is clear.
- **Fan & Pump Curves** supports fixed fan duty and hardware interpolation between six temperature points. The 60 °C point commands 100% fan duty. Pump duty is limited to 50–100% and quantized to the hardware's supported levels.
- **RGB Lighting** supports static color, six spectrum speeds, one- or two-color breathing, temperature-reactive color, and off. Select a color swatch to open the picker, then choose **Use color** and **Apply lighting**. Temperature-reactive lighting blends between three configurable colors while the controller runs, including in the tray.
- **Profiles & Alerts** saves the active policy and editing options to `%LocalAppData%\EVGACLCControl\profiles.json`. Use **Apply cooling** and **Apply lighting** to update the active profile, or **Save as new** to capture both sets of editor values in a new profile. Thermal alerts trigger above the threshold and rearm after the coolant has fallen at least 2 °C below it.
- **Settings** controls the device source, appearance, and tray behavior. **Start with Windows** creates a per-user Windows startup entry. The app launches hidden at sign-in and reapplies the active profile. It also reapplies the active policy after resume or reconnect. Startup launches from the path registered by the app, so re-enable it after moving the release folder.
- Closing the window can hide it in the notification area. The tray tooltip shows liquid temperature. The tray menu opens the window, toggles K-Boost, switches profiles, and exits the app.

The default profiles are Balanced, Quiet, Gaming, and Performance. Balanced starts at 75% requested pump duty, Quiet uses 60% and a gentler fan curve, Gaming uses 85% and ramps the fan sooner, and Performance uses 100% pump duty with the steepest curve. Existing installations get missing defaults once and keep their saved profiles and active selection.

## Protocol references

The USB transport checks the device descriptor and the two bulk endpoints before sending any commands. It uses the modern Asetek 690LC flow-control and initialization sequence followed by independent status, cooling, and lighting transactions. The modern firmware uses `0x10` for configuration and `0x11` for curves. The legacy direct-fan override `0x12` can conflict with curves, so fixed fan speed uses a flat curve up to 59 °C. The app reapplies settings without writing the cooler's flash. The same USB ID is shared by several 690LC products, so confirm the physical device is an EVGA CLC before binding its driver. [liquidctl driver](https://github.com/liquidctl/liquidctl/blob/main/liquidctl/driver/asetek.py) · [690LC guide](https://github.com/liquidctl/liquidctl/blob/main/docs/asetek-690lc-guide.md) · [WinUSB documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/using-winusb-api-to-communicate-with-a-usb-device)
