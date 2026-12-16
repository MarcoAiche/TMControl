# Read-only diagnostic: which programs are using the wheel's force feedback right now?
# Run while a game is open:
#   powershell -ExecutionPolicy Bypass -File check-ffb-users.ps1
# Shows (1) the driver's force-feedback user counter and (2) every process that has Thrustmaster's
# DirectInput force-feedback driver (tmpid.dll) loaded, plus processes whose modules couldn't be read.

"=== 1. Driver counter (tmhidusb\Parameters)"
$k = 'HKLM:\SYSTEM\CurrentControlSet\Services\tmhidusb\Parameters'
$p = Get-ItemProperty $k -ErrorAction SilentlyContinue
if ($p) { foreach ($n in 'NumFFBInstances', 'NumFFBCreateReferences', 'MaxNumFFBUsers') { "  {0,-24} {1}" -f $n, $(if ($p.PSObject.Properties[$n]) { $p.$n } else { '(not present)' }) } }
else { "  driver settings key not found" }

"", "=== 2. Processes with tmpid.dll (Thrustmaster force-feedback driver) loaded"
$found = 0; $blocked = @()
foreach ($proc in Get-Process) {
  try {
    $mods = $proc.Modules
    if ($mods | Where-Object { $_.ModuleName -ieq 'tmpid.dll' }) { "  {0,-28} pid {1}  '{2}'" -f $proc.ProcessName, $proc.Id, $proc.MainWindowTitle; $found++ }
  } catch { if ($proc.MainWindowTitle) { $blocked += ("{0} (pid {1}, '{2}')" -f $proc.ProcessName, $proc.Id, $proc.MainWindowTitle) } }
}
if ($found -eq 0) { "  none found" }

"", "=== 3. Windowed processes whose modules could not be read (e.g. anti-cheat protected games)"
if ($blocked.Count) { $blocked | ForEach-Object { "  $_" } } else { "  none" }

"", "=== 4. Programs with a window and the game-controller libraries they have loaded"
foreach ($proc in Get-Process | Where-Object { $_.MainWindowTitle }) {
  $libs = '?'
  try {
    $names = $proc.Modules | ForEach-Object { $_.ModuleName.ToLowerInvariant() }
    $libs = (@('dinput8.dll','dinput.dll','tmpid.dll','xinput1_4.dll','xinput9_1_0.dll','hid.dll','sdl2.dll','sdl3.dll','gameinput.dll','windows.gaming.input.dll') | Where-Object { $names -contains $_ }) -join ', '
    if (-not $libs) { $libs = '-' }
  } catch { $libs = '(not readable)' }
  "  {0,-26} pid {1,-7} '{2}'  {3}" -f $proc.ProcessName, $proc.Id, ($proc.MainWindowTitle.Substring(0, [Math]::Min(30, $proc.MainWindowTitle.Length))), $libs
}

"", "=== 5. Wheel"
Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match 'USB\\VID_044F' } | ForEach-Object { "  " + $_.FriendlyName + "  " + $_.InstanceId }
