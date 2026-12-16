# How TM Control works

Technical notes on how TM Control talks to the Thrustmaster T300 RS. For adding hardware, see
[ADDING-DEVICES.md](ADDING-DEVICES.md).

## Project layout

```
TMControl\
  build.cmd                 builds TMControl.exe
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
  docs\
    HOW-IT-WORKS.md         this file
    ADDING-DEVICES.md       adding rims and other wheel bases
```

The app is a single WinForms window drawn entirely by hand (no WinForms controls). A 15 ms timer polls
the wheel and repaints. `build.cmd` uses the C# compiler that ships with Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so no SDK is needed.

## Live input

`Joy` (TMControl.cs) reads the wheel through Windows' classic winmm joystick API.
On the T300: X = steering, Y = brake, Z = clutch (Slider 0), R = throttle (Rz), 13 buttons, one POV hat.

## Wheel settings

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

The driver only loads these when the device starts, and its in-memory values are what games and
Thrustmaster's panel use. So **Apply to wheel** does two things:

1. Sends rotation, overall strength and auto-center straight to the base so they take effect at once
   (`Hid.cs`, HID output report `0x60`).
2. Relaunches `TMControl.exe --apply …` elevated, which writes the registry values and restarts the
   wheel with `pnputil /restart-device` so the driver loads them. When the wheel reconnects, the app
   sends its settings again.

Writing only the registry while Thrustmaster's panel is open does not work: the panel writes its own
(old) values back when you click OK.

## Direct commands (HID output report 0x60, 63 data bytes)

Formats from the open-source Linux driver [hid-tmff2](https://github.com/Kimplul/hid-tmff2), confirmed on a T300 RS GT:

| Command | Bytes |
|---|---|
| Open force feedback (needed before gain / spring work) | `01 05` |
| Rotation | `08 11` + degrees × 60 (little endian) |
| Overall gain | `02` + gain (0–255) |
| Auto-center | `08 04 01 00`, then `08 03` + strength (little endian, 0–65535) |

## Rim detection

Thrustmaster's DirectInput driver (`tmpid.dll`) answers private `Escape` calls. Command `0x1003`
(`ESCAPE_CMD_GET_DEFAULT_RIM_CODE`) returns the mounted rim: `0` none, `6` T300 RS GT rim, `9` TM Open Wheel.
It needs an exclusive acquire, so the app only asks at startup, on reload, on reconnect and when its
window is activated. `tools\query-wheel.exe` prints this and the other read-only IDs:

| Escape command | Name in tmpid.dll |
|---|---|
| `0x1003` | `GET_DEFAULT_RIM_CODE` |
| `0x1016` | `GET_WHEEL_ID` |
| `0x1017` | `GET_EXTENDED_WHEEL_ID` |
| `0x1018` | `GET_WHEEL_MODE` |
| `0x101E` | `GET_WHEEL_ID_GROUP` |
| `0x100A` | `GET_BASE_CODE` |
| `0x100C` | `GET_PRODUCT_CODE` |
| `0x1010` | `GET_SERIAL_NUMBER` (internal ID, not the S/N printed in Thrustmaster's panel) |
| `0x1019` | `GET_RIM_FW_VERSION` |

## Button test

The Buttons page draws the mounted rim and lights the button that is pressed. The button numbers were
recorded on real rims with `tools\record-buttons.ps1`:

| Default T300 RS GT rim | Button | TM Open Wheel | Button |
|---|---|---|---|
| left / right paddle | 1 / 2 | left / right paddle | 1 / 2 |
| L2 / R2 | 10 / 9 | 10, 3, 5, 9, 4, 6 | as printed |
| square / triangle / circle / cross | 4 / 3 / 5 / 6 | rotary 7 / 13 / 8 (printed) | 7 / 8 / 13 |
| SE / ST / PS | 7 / 8 / 13 | other buttons (not on the front) | 11 / 12 |
| L3 / R3 (on the base) | 11 / 12 | | |

## Force tests

`Ffb.cs` plays Thrustmaster's own `.ffe` effect files (installed with the driver) through DirectInput,
one at a time: the base only has a few effect slots. Effects play while the Forces page is open and
the window is active, then the wheel is released for games.

## Versions (About page)

- Package: uninstall entry "FFB Racing Wheel drivers", `DisplayVersion`
- Driver: the wheel's device driver key, `DriverVersion`
- Firmware: HID attributes version number (`0x2200` = 34.00)

The serial number shown by Thrustmaster's panel is not available through any documented path.

## Settings files

App settings (theme etc.) are stored in `%APPDATA%\TMControl\settings.ini`. Wheel settings live in the
driver (see above).
