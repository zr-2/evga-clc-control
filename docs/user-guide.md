# User guide

## Connect a cooler

1. Confirm the hardware is an EVGA CLC 240. In Windows Device Manager, open the **690LC** device's **Properties → Details → Hardware Ids** and look for `USB\VID_2433&PID_B200`. Other 690LC coolers can share this USB ID.
2. Exit EVGA Flow Control and any other application that controls the cooler.
3. If the device needs WinUSB, open Zadig, enable **Options → List All Devices** if the cooler is hidden, and select the device with USB ID **2433:B200**. Choose **WinUSB**, then **Install Driver** or **Replace Driver**. Windows may require administrator approval for the driver change. [Zadig](https://zadig.akeo.ie/)
4. Open EVGA CLC Control or select **Reconnect** in **Settings**. The title bar should show **Connected: EVGA CLC 240**.

To return to EVGA Flow Control, restore its driver in Device Manager or reinstall the official EVGA driver.

## Control cooling and lighting

| Control | Behavior |
| --- | --- |
| Fan curve | Adjust six coolant-temperature points. The final point sets the fan to 100% at 60 °C or 140 °F. |
| Fixed fan duty | Hold a selected duty through 59 °C, then ramp to 100% by 60 °C. |
| Pump duty | Request 50–100%. The cooler rounds to its nearest supported level. |
| K-Boost | Request 100% fan and pump duty. Turning off manual K-Boost restores the profile when the thermal override is clear. |
| RGB lighting | Select a mode. For a custom color, select the swatch, choose **Use color**, then **Apply lighting**. Temperature-reactive lighting blends between three configured colors while the app runs. |

**Apply cooling** and **Apply lighting** update the active profile. **Save as new** in **Profiles & Alerts** captures the current cooling and lighting editor values.

| Default profile | Requested pump duty | Fan curve |
| --- | ---: | --- |
| Balanced | 75% | General-purpose cooling |
| Quiet | 60% | Lower fan speeds at moderate coolant temperatures |
| Gaming | 85% | Earlier fan ramp as coolant warms |
| Performance | 100% | Highest preset fan speeds |

Thermal alerts trigger above the configured threshold. They rearm once coolant temperature drops at least 2 °C (3.6 °F) below it.

## Settings and storage

- **Temperature units** changes the display, fan curve editor, thermal and RGB setpoints, and tray and notification temperatures. The app stores thresholds as whole degrees Celsius.
- **Use simulator** enables a simulated cooler after you select **Apply settings**. The title bar identifies the simulation, which periodically crosses the default thermal alert threshold.
- **Minimize to tray on close** keeps the controller running in the notification area. The tray menu opens the window, toggles K-Boost, switches profiles, or exits the application.
- **Start with Windows** registers the executable's current path for your Windows account. Use the setting again after moving the publish folder. The app starts in the tray at sign-in and reapplies the active profile after reconnect or resume.

Profiles and app settings are stored in `%LocalAppData%\EVGACLCControl\profiles.json`.

## Troubleshoot startup and connection

- If the app shows a disconnected cooler, check the USB cable and WinUSB binding, close other cooler utilities, and select **Reconnect**.
- If Windows blocks the app, check **Event Viewer → Applications and Services Logs → Microsoft → Windows → CodeIntegrity → Operational**. An event 3077 under `VerifiedAndReputableDesktop` identifies a Smart App Control block and names the affected executable or DLL. See Microsoft's guidance for signing an app with a trusted publisher certificate. [Smart App Control code signing](https://learn.microsoft.com/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control)
- For a crash after launch, check `%LocalAppData%\EVGACLCControl\last-error.log`. Include the app version, Windows version, and reproduction steps in a bug report. Redact user paths and device instance IDs from logs before sharing them.
