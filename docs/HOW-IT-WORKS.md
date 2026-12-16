# How TM Control works

Technical notes on how TM Control talks to the Thrustmaster T300 RS. For adding hardware, see
[ADDING-DEVICES.md](ADDING-DEVICES.md).

## Project layout

```
TMControl\
  build.cmd                 builds TMControl.exe
  src\
    TMControl.cs            window, pages, input loop, drawing, rim table (images + button positions)
    TelemetryPage.cs        Telemetry page (recording, graphs) and Settings page
    Telemetry.cs            recordings (samples, CSV files) and keybinds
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
    check-ffb-users.ps1     shows which programs use the wheel's force feedback (for game detection)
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

1. Sends the rotation straight to the base so the new lock angle can be felt at once
   (`Hid.cs`, HID output report `0x60`).
2. Relaunches `TMControl.exe --apply …` elevated, which writes the registry values and restarts the
   wheel with `pnputil /restart-device` so the driver loads them.

The driver also owns the force-feedback state. While no program uses force feedback, it applies its
default spring (the resistance you feel after plugging the wheel in). It switches the spring off while a
game or Thrustmaster's panel uses force feedback, and back on when they release it. TM Control leaves this
to the driver: its force tests and rim check go through DirectInput like Thrustmaster's panel, and it sends
no force-feedback commands of its own.

Writing only the registry while Thrustmaster's panel is open does not work: the panel writes its own
(old) values back when you click OK.

## Direct commands (HID output report 0x60, 63 data bytes)

Formats from the open-source Linux driver [hid-tmff2](https://github.com/Kimplul/hid-tmff2), confirmed on a T300 RS GT.
TM Control only uses the rotation command:

| Command | Bytes | Used |
|---|---|---|
| Rotation | `08 11` + degrees × 60 (little endian) | yes |
| Open force feedback | `01 05` | no |
| Close force feedback | `01 00` | no |
| Overall gain | `02` + gain (0–255) | no |
| Auto-center | `08 04 01 00`, then `08 03` + strength (little endian, 0–65535) | no |

The unused commands do work on the base, but they bypass Thrustmaster's driver. Earlier versions sent
open, gain and auto-center directly; afterwards the driver's default spring never came back and games
had no force feedback until the wheel was reconnected.
## Rim detection

Thrustmaster's DirectInput driver (`tmpid.dll`) answers private `Escape` calls. Command `0x1003`
(`ESCAPE_CMD_GET_DEFAULT_RIM_CODE`) returns the mounted rim: `0` none, `6` T300 RS GT rim, `9` TM Open Wheel.
It needs an exclusive acquire, so the app only asks when it starts (also after reload) and when the wheel
reconnects, and never while a game runs (see below). If the rim is still unknown and no game is detected,
it asks again at most every 8 seconds, so the rim appears once a game is closed.
`tools\query-wheel.exe` prints this and the other read-only IDs:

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

## Running games

Taking the wheel through DirectInput, even for a moment (rim check, force tests), wipes the force-feedback
effects of a game that is running at that time, and games don't load them again. Apply reconnects the wheel,
which has the same effect. So TM Control stays away from the wheel while a game runs.

A game is detected in two ways, checked about every 2 seconds:

1. **By program name** (`Devices.KnownGames` in `src/Devices.cs`, e.g. `Le Mans Ultimate`). Games can't be
   inspected directly: Le Mans Ultimate's process is protected by its anti-cheat, and the driver's
   `NumFFBInstances` value stays 0 while games run, so neither can be used.
2. **By the wheel being held:** if the rim check finds the wheel held exclusively by another program
   (`DIERR_OTHERAPPHASPRIO`), that program counts as a game.

While a game is detected, TM Control:

- greys out the Wheel, Force strength, Pedal mode and force test cards ("In use by Le Mans Ultimate"),
- hides **Apply to wheel**,
- doesn't start the force tests and skips the rim check.

Reading steering, pedals and buttons (winmm joystick API) never affects force feedback and keeps working.

`tools\check-ffb-users.ps1` shows which programs have Thrustmaster's force-feedback driver (`tmpid.dll`)
loaded and which can't be inspected; it was used to find out how Le Mans Ultimate behaves.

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

## Telemetry recording

While a recording runs, the input loop stores one sample per tick (about every 15 ms): time since the
start, clutch, brake and throttle in percent and the steering angle in degrees. It only reads the wheel
through winmm, like the Dashboard, so it never takes the wheel from a game.

- **Start and stop:** the Record button or the keybinds from the Settings page. A keybind is a keyboard
  key (read with `GetAsyncKeyState`), a wheel button or a D-pad direction, so it also works while a game
  has the focus. If both keybinds are the same, that one toggles. Stored as `key:120`, `btn:3` or `pov:9000`.
- **Graphs:** pedals are always 0-100 %, steering always ±half the rotation set when recording. Mouse
  wheel zooms around the cursor, dragging and Shift + wheel (or a horizontal wheel) scroll in time. Dense
  data is drawn as a min/max pair per pixel column, so short peaks stay visible.
- **Files:** recordings are saved as CSV in `%APPDATA%\TMControl\recordings` (`yyyy-MM-dd_HH-mm-ss.csv`):
  a few `# key=value` header lines (start time, rotation, pedal mode, duration), then
  `time_s,clutch_pct,brake_pct,throttle_pct,steering_deg`. Delete moves the file to the Recycle Bin.
- **Sound:** the start and stop tones are short WAVs played through normal audio output. The legacy
  `Console.Beep` device is avoided: it can look like a device change to games.

## Versions (About page)

- Package: uninstall entry "FFB Racing Wheel drivers", `DisplayVersion`
- Driver: the wheel's device driver key, `DriverVersion`
- Firmware: HID attributes version number (`0x2200` = 34.00)

The serial number shown by Thrustmaster's panel is not available through any documented path.

## Settings files

App settings (theme, accent color, recording keybinds and options, graph time window) are stored in
`%APPDATA%\TMControl\settings.ini`. Wheel settings live in the driver (see above).

`TMControl.exe --page N` opens a page directly (0 Dashboard, 1 Steering, 2 Pedals, 3 Buttons, 4 Forces,
5 About, 6 Telemetry, 7 Settings), e.g. for screenshots.
