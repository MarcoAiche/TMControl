<div align="center">
  <img src="src/tmcontrol.png" alt="TM Control logo" width="200">
  <h1>TM Control</h1>
  <p><strong>A modern control panel for the Thrustmaster T300 RS wheel base.</strong></p>

  <img src="https://img.shields.io/badge/C%23-239120?style=for-the-badge&logo=csharp&logoColor=white" alt="C#">
  <img src="https://img.shields.io/badge/.NET_Framework_4-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET Framework 4">
  <img src="https://img.shields.io/badge/Windows-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows">
</div>

---

## Features

| Wheel settings | Testing |
| --- | --- |
| Rotation range from 40° to 1080° | Live steering angle with a drawing of the mounted rim |
| Overall force strength and detailed gains | Pedal bars with peak hold and a 5-second trace |
| Auto-center by the game or by the wheel | Button test that lights up the pressed button on the rim |
| Boost (constant + spring) | Thrustmaster's 12 force-feedback test effects |
| Separate or combined pedals | Detects which rim is mounted |
| Locked while a game runs, so nothing disturbs its force feedback | Works next to running games |

| Telemetry | Settings |
| --- | --- |
| Records pedals and steering, started and stopped by a keybind | Keybinds: keyboard key, wheel button or D-pad |
| Pedals 0-100 % and steering ±half the rotation, with timestamps | Accent color and dark mode |
| Zoom with the mouse wheel, drag to scroll | Start/stop sound, automatic saving |
| Saved as CSV, also usable in Excel | Default graph time window |

TM Control replaces Thrustmaster's old control panel, so you no longer need Windows' "Game Controllers"
dialog. Settings are saved in Thrustmaster's driver, so games use them too. While a recognised game runs,
TM Control locks its settings and doesn't touch the wheel. The app has a dark and a light mode.

<p align="center">
  <img src="docs/images/steering.png" alt="Steering page" width="32%">
  <img src="docs/images/buttons.png" alt="Buttons page" width="32%">
  <img src="docs/images/forces.png" alt="Forces page" width="32%">
</p>

## How it talks to the wheel

```mermaid
graph LR
    A[TM Control] -->|Windows joystick API| B[Steering, pedals, buttons]
    A -->|HID command| C[Wheel base: rotation]
    A -->|Registry + reconnect| D[Thrustmaster driver: all settings]
    A -->|DirectInput| E[Force tests, rim detection]
```

Rotation changes take effect on the wheel right away. **Apply to wheel** saves all settings in the
driver, which takes one Windows admin prompt and reconnects the wheel for a moment; the driver then applies
them, also in games.

## Getting started

You need Windows 10 or 11 (64-bit) and [Thrustmaster's driver package](https://support.thrustmaster.com)
for the T300 RS. Nothing else: the build uses the C# compiler that comes with Windows.

The quickest way is to download `TMControl.exe` from the [latest release](https://github.com/MarcoAiche/TMControl/releases/latest) and run it. To build it yourself:

**1. Clone the repository**

```sh
git clone https://github.com/MarcoAiche/TMControl.git
cd TMControl
```

**2. Build**

```sh
build.cmd
```

**3. Start**

```sh
TMControl.exe
```

> [!NOTE]
> Close Thrustmaster's own panel before you click **Apply to wheel**: it writes its old values back when
> you click OK in it. Apply is hidden while a recognised game runs, because it reconnects the wheel.

## What got tested

Tested on one setup:

| | |
| --- | --- |
| Base | T300 RS GT, firmware 34.00 |
| Rims | T300 RS GT default wheel, TM Open Wheel |
| Pedals | T3PA (three pedals) |
| Driver | package 2.TTRS.2026, driver 2.11.57.0 |
| System | Windows 11 Pro, 64-bit |

| Feature | Status |
| --- | --- |
| Steering angle and rotation range | ✅ Checked at the wheel's end stops |
| Pedals (separate mode) | ✅ |
| Switching between separate and combined pedals | ✅ Thrustmaster's panel shows the same mode |
| Overall strength | ✅ Thrustmaster's panel shows the applied value |
| Auto-center by the wheel | ✅ |
| Boost | ✅ Thrustmaster's panel shows the applied value |
| Force test effects | ✅ |
| Force feedback in games with TM Control open | ✅ See tested games below |
| Telemetry recording, graphs, zoom and scrolling | ✅ Also while Le Mans Ultimate runs |
| Keybinds with wheel buttons | ✅ |
| Buttons and D-pad on both rims | ✅ |
| Rim detection (default rim, Open Wheel, no rim) | ✅ |
| Versions on the About page | ✅ Match Thrustmaster's panel |
| Pedal bars in combined mode | ⚠️ Match Thrustmaster's panel at rest; not checked while pressing |
| Detailed gains (constant, periodic, spring, damper) | ⚠️ Saved in the driver; effect in games not checked |
| Greyed-out view when the wheel is unplugged | ❓ Not tested |
| Other bases (T150, TMX, T500 RS …) and other rims | ❓ Not supported yet, see below |

### Tested games

| Game | Status |
| --- | --- |
| Le Mans Ultimate (v1.5) | ✅ Force feedback works with TM Control open<br>✅ Starting TM Control while the game runs keeps the game's force feedback<br>✅ Settings are greyed out with "In use by Le Mans Ultimate"<br>✅ Telemetry recording with wheel-button keybinds keeps force feedback<br>⚠️ Rim shown again a few seconds after closing the game: not confirmed yet |

These games are also recognised by their program name, but haven't been tested: rFactor 2, Assetto Corsa,
Assetto Corsa Competizione, Assetto Corsa EVO, iRacing, Automobilista 2, RaceRoom, Project CARS 2,
BeamNG.drive, DiRT Rally 2.0, EA SPORTS WRC, F1 24, F1 25, Forza Horizon 5, Euro Truck Simulator 2,
American Truck Simulator and Richard Burns Rally. Their program names come from memory and may be wrong.

For a game that isn't recognised, don't start TM Control, open the Forces page or click Apply while it
runs: those briefly take the wheel and can cut the game's force feedback. Reading the wheel (steering,
pedals, buttons) is always safe. To add a game, put its program name from Task Manager → Details into
`KnownGames` in [`src/Devices.cs`](src/Devices.cs).

## Adding wheels

TM Control only knows the T300 RS so far. Other rims and bases can be added: the hardware is defined
in two places (`src\Devices.cs` and the rim table in `src\TMControl.cs`), and the `tools` folder has
scripts that find the product ID, the rim code and the button numbers.

The step-by-step guide is in **[docs/ADDING-DEVICES.md](docs/ADDING-DEVICES.md)**:

- **New rim on a T300** (e.g. a Ferrari F1 or Sparco rim): find its code, name it, draw it, record and place its buttons
- **Another base** (e.g. a T150): what probably works already, and what to check one step at a time

## Documentation

- [Adding rims and wheel bases](docs/ADDING-DEVICES.md)
- [How it works](docs/HOW-IT-WORKS.md): driver settings, wheel commands, rim detection, button numbers

<details>
<summary><strong>Credits and disclaimer</strong></summary>

- The wheel command formats come from the open-source Linux driver
  [hid-tmff2](https://github.com/Kimplul/hid-tmff2). Only the protocol facts are used, no code.
- The rim images are original drawings. No Thrustmaster photos or logos are included.
- TM Control is an unofficial project. It is not affiliated with, endorsed by or supported by
  Thrustmaster or Guillemot Corporation. Thrustmaster and the product names mentioned here are
  trademarks of their owners and are used only to describe the hardware this app works with.
  Use at your own risk.

</details>

---

<div align="center">
  Unofficial · Not affiliated with Thrustmaster · <a href="LICENSE">MIT License</a>
</div>
