# Adding rims and wheel bases

TM Control was built and tested with one **T300 RS GT** base (firmware 34, driver package 2.TTRS.2026)
and two rims: the **T300 RS GT default wheel** and the **TM Open Wheel**. This guide shows how to add
another rim (for example a Ferrari F1 or Sparco rim on the same base) and how to approach another base
(for example a **T150**).

Everything hardware-specific lives in two places:

| What | Where |
|---|---|
| Wheel bases (USB product ID, name, rotation limits, command set) | `src\Devices.cs` → `Devices.Bases` |
| Rim names (by the code the driver reports) | `src\Devices.cs` → `Devices.RimNames` |
| Rim images, image size, button positions, D-pad position | `src\TMControl.cs` → `Rims` (class `RimLook`) |
| Rim image files | drawn in `src\draw-rims.ps1`, embedded by one line each in `build.cmd` |

The tools in `tools\` collect the values you need. All of them only read from the wheel.

| Tool | What it tells you |
|---|---|
| `tools\list-devices.ps1` | Product ID, firmware, HID report sizes, driver settings key, USB instance IDs |
| `tools\query-wheel.exe` (build with `tools\build-tools.cmd`) | Rim code, wheel ID, base and product codes from Thrustmaster's driver |
| `tools\record-buttons.ps1` | Which button number each physical button sends |
| `tools\check-ffb-users.ps1` | Which programs (games) use the wheel's force feedback, to add a game to `Devices.KnownGames` |

Run the PowerShell tools with `powershell -ExecutionPolicy Bypass -File tools\<name>.ps1`.

---

## Part 1: Add a rim to a T300 base

Without an entry, a new rim already shows up by its code ("Rim code 12") with a generic drawn wheel,
and the Buttons page says "no image yet". These steps give it a name, an image and lit buttons.

### 1. Find the rim code

Mount the rim, close Thrustmaster's panel and any game, then run:

```
tools\build-tools.cmd
tools\query-wheel.exe
```

Read `DEFAULT_RIM_CODE`. Known codes: `0` no rim, `6` T300 RS GT wheel, `9` TM Open Wheel.

### 2. Name it

In `src\Devices.cs`, add the code to `RimNames`:

```csharp
{ 12, "Ferrari F1 Wheel" },   // example
```

### 3. Add the rim image

The app's rims are **drawn**, not photos: product photos are copyrighted and can't go into the public
repository. The image must be 512 × 512 px with a transparent background, showing the rim from the front.

**Option A: draw it (recommended for the repository).** `src\draw-rims.ps1` draws the two existing rims
with System.Drawing, using helpers like `Shape` (smooth or straight polygon), `Circle`, `Txt` and `Mirror`
(mirror left/right). Copy one of the two blocks (`# T300 RS GT default rim` or `# TM Open Wheel style rim`),
change the shapes and end it with `Save $bmp 'rim_f1.png'`. All coordinates are in the 512 × 512 image.
To match proportions, open a reference photo locally next to the output, but don't commit the photo.
Leave brand logos out; draw plain shapes instead.

**Option B: an image you have the rights to.** Save it as `src\rim_f1.png` (512 × 512, transparent) and
remove it from `.gitignore` if you want to commit it. Never commit Thrustmaster's product photos.

Then embed it in `build.cmd`, next to the other rims:

```
/resource:src\rim_f1.png,rim_f1.png
```
### 4. Record the button numbers

Run `tools\record-buttons.ps1 -Seconds 300` and press every button once, slowly, in an order you
write down (for example: left paddle, right paddle, then left to right, top to bottom). The output gives
the number for each press:

```
12:01:03.4  button 1
12:01:04.1  button 2
12:01:05.0  button 10
...
```

The D-pad shows up as `hat 0` (up) to `hat 7`, clockwise; it needs no mapping.

Expect surprises. On the Open Wheel, the rotary segment printed "13" sends button 8, and the one
printed "8" sends button 13.

### 5. Measure where the buttons are

Button positions are pixel coordinates on the 512 × 512 image (`src\rim_f1.png`). This draws a grid
over it, with a label every 64 px and a line every 16 px:

```powershell
Add-Type -AssemblyName System.Drawing
$img = [Drawing.Image]::FromFile("$PWD\src\rim_f1.png")
$b = New-Object Drawing.Bitmap 1024,1024; $g = [Drawing.Graphics]::FromImage($b)
$g.Clear([Drawing.Color]::FromArgb(40,44,52)); $g.DrawImage($img,0,0,1024,1024)
$pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(150,0,255,255)),1
$f = New-Object Drawing.Font 'Segoe UI',13
for ($i = 0; $i -le 512; $i += 16) { $p = $i*2; $g.DrawLine($pen,$p,0,$p,1024); $g.DrawLine($pen,0,$p,1024,$p)
  if ($i % 64 -eq 0) { $g.DrawString("$i",$f,[Drawing.Brushes]::Cyan,$p+2,2); $g.DrawString("$i",$f,[Drawing.Brushes]::Cyan,2,$p+2) } }
$b.Save("$PWD\rim_f1_grid.png")
```

Open `rim_f1_grid.png` and note, for every button, its center (x, y) and roughly its radius, plus the
center of the D-pad cross.

### 6. Add the rim to the table

In `src\TMControl.cs`, add an entry to `Rims`:

```csharp
new RimLook
{
    Code = 12, Resource = "rim_f1.png", Scale = 2.4f, Dpad = new PointF(180, 260),
    Spots = new[]
    {
        P(0, 90, 210, "left paddle"), P(1, 425, 210, "right paddle"),   // paddles: P(button index, x, y, name)
        S(9, 134, 192, 16, "red"),                                       // buttons: S(button index, x, y, radius, name)
        // ...
    },
},
```

- **Button index = recorded number − 1** (`button 10` → `S(9, ...)`).
- `Scale` is the image's size on the steering gauge relative to the gauge's wheel radius. Use about `2.2`
  for a round rim that fills its image, and `2.5` for wide rims with grips (Open Wheel). Adjust by eye on
  the Dashboard.
- Buttons that aren't visible from the front (rear buttons, buttons on the base) are simply left out.
  They still show in the number grid.

### 7. Build and check

Run `build.cmd`, open the Buttons page with the rim mounted, and press every button. Each should light
up on the image, and the D-pad should light in the pressed direction. The Dashboard, Steering and
Forces pages show the rotating image.

---

## Part 2: Add another wheel base (for example a T150)

> Only the T300 RS has been tested. The steps below show what to check; each one can turn out
> differently on another base, so verify them one at a time.

### What probably carries over

- **Live input** (steering, pedals, buttons) goes through Windows' standard joystick API and should work
  for any Thrustmaster wheel.
- **Force tests** use Thrustmaster's `.ffe` files through standard DirectInput and should work if the
  base's driver package installs them.
- **Versions on the About page** come from Windows and the HID attributes.

### What has to be checked

#### 1. Identify the base

Install Thrustmaster's driver for the base, connect it, and run `tools\list-devices.ps1`. Note:

- the **PID** (product ID in PC mode). The T300 RS is `B66E`. Thrustmaster's driver registers several
  other IDs, and the T150 is likely `B677`, but take the value the tool reports;
- whether a key appears under **driver settings keys** (`tmhidusb\Parameters`), and which values it holds;
- the **input/output report sizes**.

#### 2. Add it to `Devices.Bases`

```csharp
new WheelBase { Pid = 0xB677, NameMatch = "T150", MinAngle = 270, MaxAngle = 1080, T300Protocol = false },
```

Leave `T300Protocol = false` until step 5 confirms otherwise. With `false`, Apply skips the direct
commands and uses only the driver settings path (step 4).

After building, the base is picked automatically when connected, and the pages show its live input.

#### 3. Check the axes and the button report

- On the Steering and Pedals pages, check that steering and each pedal move the right gauge. The pedal
  axes are fixed in the `MainForm` constructor (`set.PedalAxis = { 2, 1, 3 }` = clutch Z, brake Y,
  throttle R). Change them there if the base reports them elsewhere.
- `tools\record-buttons.ps1` assumes the T300 report layout (report `0x07`, buttons in bytes 11–13,
  hat in byte 14). Run it with `-ProductId <PID> -Raw` and press a button. If the bytes that change are
  elsewhere, adjust the byte offsets in the tool. The app itself reads buttons through Windows and isn't
  affected.

#### 4. Check the driver settings

TM Control writes the settings listed in [HOW-IT-WORKS.md](HOW-IT-WORKS.md#wheel-settings) to `tmhidusb\Parameters\<serial>` and
restarts the base so the driver loads them. If `list-devices.ps1` shows the same value names for the new
base, this should work as is. To confirm each setting:

1. Note the values (run `list-devices.ps1`).
2. Change **one** setting in Thrustmaster's own panel, click OK, and run the tool again. The value that
   changed is that setting. This is how Boost was found (it uses the `…Nominator`/`…Denominator` values).
3. Change the same setting in TM Control, apply, and check that Thrustmaster's panel shows it.

If the base stores a setting under a different name, extend `DriverCfg.Load` and `DriverCfg.ApplyElevated`.

#### 5. Check the direct commands (optional)

The T300 accepts the commands in `src\Hid.cs` (from the Linux driver
[hid-tmff2](https://github.com/Kimplul/hid-tmff2)): open `01 05`, rotation `08 11`, gain `02`,
auto-center `08 04`/`08 03`. hid-tmff2 doesn't cover the T150; the separate Linux driver
[t150_driver](https://github.com/scarburato/t150_driver) documents the T150/TMX protocol, which differs.

To try a command on a new base, send only the **rotation** command first, since it's harmless and easy to
verify by turning the wheel to its stops. If it works, set `T300Protocol = true`. If the base needs
different packets, add a second command set in `Hid.cs` and choose between them by base.

#### 6. Rim and image

- Run `tools\query-wheel.exe` with the base connected. Bases with a fixed rim (like the T150) may report a
  fixed rim code, or `0`.
- If they report a code, add the wheel as a "rim" (Part 1) with that code, so it gets its image and button
  positions.
- If they report `0`, TM Control shows "No rim attached". Then make the base's image the fallback for that
  base, e.g. a `RimLook` with a code you choose and a mapping from base to that code in `Rim.cs`.

#### 7. Test checklist

- [ ] Wheel is picked and shown as connected; pages unlock
- [ ] Steering angle matches the physical wheel at both stops for each rotation preset
- [ ] All pedals move the right bar; Combined mode works if the base supports it
- [ ] Every button lights on the Buttons page (and in the number grid)
- [ ] Force tests play
- [ ] Each Steering-page setting, after Apply, shows the same value in Thrustmaster's panel
- [ ] About page shows package, driver and firmware
