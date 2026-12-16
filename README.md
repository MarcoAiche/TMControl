# TM Control

A modern replacement for Thrustmaster's control panel for the **T300 RS / T300 RS GT** wheel base.
It does everything the old panel does, without opening Windows' "Game Controllers" dialog, in a
custom-drawn dark/light UI.

| Page | What it does |
|---|---|
| **Dashboard** | Live steering gauge with a drawing of the mounted rim, pedal telemetry, connected devices |
| **Steering** | Rotation range, auto-center, overall strength, detailed gains (constant, periodic, spring, damper), boost |
| **Pedals** | Live pedal bars with peak hold, 5 s telemetry, Separate / Combined pedal mode |
| **Buttons** | Drawing of the mounted rim with every pressed button and D-pad direction lit up |
| **Forces** | Thrustmaster's 12 force-feedback test effects plus a live steering view |
| **About** | Driver package, driver and firmware versions, mounted rim |

The sidebar also has a button that opens Thrustmaster's own panel, a reload button and the dark mode switch.

> **Unofficial project.** TM Control is not affiliated with, endorsed by or supported by Thrustmaster or
> Guillemot Corporation. Thrustmaster and the product names mentioned here are trademarks of their owners
> and are used only to describe the hardware this app works with. Use at your own risk.

## Requirements

- Windows 10 or 11, 64-bit (uses the .NET Framework 4 that ships with Windows)
- Thrustmaster's force-feedback driver package for the T300 (tested with package 2.TTRS.2026, driver 2.11.57, firmware 34)
- Admin rights for **Apply to wheel** (one Windows prompt)

## Build

No SDK needed. Run:

```
build.cmd
```

It uses the C# compiler that comes with Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`),
draws the icon and the rim images, embeds them and writes `TMControl.exe`.

### Rim images

The rims are drawn by `src\draw-rims.ps1` (original artwork, no product photos or logos). Their button
positions match the `Rims` table in `src\TMControl.cs`, so the Buttons page highlights line up.
## Project layout

```
TMControl\
  build.cmd                 builds TMControl.exe
  TMControl.exe
  README.md                 this file
  docs\ADDING-DEVICES.md    how to add rims and other wheel bases (e.g. T150)
  src\
    TMControl.cs            window, pages, input loop, drawing, rim table (images + button positions)
    Devices.cs              supported wheel bases and rim names
    DriverCfg.cs            settings stored by Thrustmaster's driver (registry) + elevated "--apply" helper
    Hid.cs                  direct HID commands to the base (rotation, gain, auto-center) + firmware version
    Ffb.cs                  force-feedback test effects through DirectInput
    Rim.cs                  rim detection through Thrustmaster's DirectInput driver
    make-icon.ps1           builds tmcontrol.ico and logo.png from tmcontrol.png
    draw-rims.ps1           draws rim_gt.png / rim_open.png (the rim artwork)
    tmcontrol.png           app icon artwork
  tools\
    list-devices.ps1        lists connected Thrustmaster devices: PID, firmware, reports, driver settings
    record-buttons.ps1      records which button number each physical button sends
    query-wheel.cs          asks the driver for rim code / wheel IDs (build with build-tools.cmd)
```

## How it works

### Live input
`Joy` (TMControl.cs) reads the wheel through Windows' classic winmm joystick API every ~15 ms.
On the T300: X = steering, Y = brake, Z = clutch (Slider 0), R = throttle (Rz), 13 buttons, one POV hat.

### Wheel settings
Thrustmaster's kernel driver (`tmhidusb.sys`) keeps the wheel settings in
`HKLM\SYSTEM\CurrentControlSet\Services\tmhidusb\Parameters\<base serial>`:

| Setting | Registry values |
|---|---|
| Rotation | `DefaultWheelAngleInDegrees`, `DefaultWheelAngle` (= degrees / 1080 × 65535) |
| Overall strength | `OverallGain` (0–10000) |
| Detailed gains | `ConstantForceGain`, `PeriodicGain`, `SpringGain`, `DamperGain` (0–10000) |
| Auto-center | `DefaultSpringIsPersistent` (1 = by the wheel), `DefaultSpringStiffness` (0–10000) |
| Boost | `ConstantGainNominator/Denominator` and `SpringSatNominator/Denominator`: off = 1/2 and 5/6, on = 1/1 and 1/1 |
| Pedal mode | `InputAxisRemap` (1 = combined) |

The driver only loads these when the device starts, and it is what games and Thrustmaster's panel use.
So **Apply to wheel** does two things:

1. Sends rotation, overall strength and auto-center straight to the base so they take effect at once
   (`Hid.cs`, HID output report `0x60`).
2. Relaunches `TMControl.exe --apply …` elevated, which writes the registry values and restarts the
   wheel with `pnputil /restart-device` so the driver loads them. When the wheel reconnects, the app
   sends its settings again.

### Direct commands (HID output report 0x60, 63 data bytes)
Formats from the open-source Linux driver [hid-tmff2](https://github.com/Kimplul/hid-tmff2), confirmed on a T300 RS GT:

| Command | Bytes |
|---|---|
| Open force feedback (needed before gain / spring work) | `01 05` |
| Rotation | `08 11` + degrees × 60 (little endian) |
| Overall gain | `02` + gain (0–255) |
| Auto-center | `08 04 01 00`, then `08 03` + strength (little endian, 0–65535) |

### Rim detection
Thrustmaster's DirectInput driver (`tmpid.dll`) answers private `Escape` calls. Command `0x1003`
(`ESCAPE_CMD_GET_DEFAULT_RIM_CODE`) returns the mounted rim: `0` none, `6` T300 RS GT rim, `9` TM Open Wheel.
It needs an exclusive acquire, so the app only asks at startup, on reload, on reconnect and when its
window is activated. `tools\query-wheel.exe` prints this and the other read-only IDs.

### Force tests
`Ffb.cs` plays Thrustmaster's own `.ffe` effect files through DirectInput, one at a time (the base has
only a few effect slots). Effects play while the Forces page is open and the window is active.

### Versions (About page)
- Package: uninstall entry "FFB Racing Wheel drivers", `DisplayVersion`
- Driver: the wheel's device driver key, `DriverVersion`
- Firmware: HID attributes version number (`0x2200` = 34.00)

The serial number shown by Thrustmaster's panel is not available through any documented path.

## Credits

- Wheel command formats from [hid-tmff2](https://github.com/Kimplul/hid-tmff2) (GPL-2.0); only the protocol
  facts are used, no code.

## License

MIT, see [LICENSE](LICENSE).

## Settings files

App settings (theme etc.) are stored in `%APPDATA%\TMControl\settings.ini`. Wheel settings live in the
driver (see above).
