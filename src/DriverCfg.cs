// Reads and writes the settings the Thrustmaster driver (tmhidusb.sys) keeps in
// HKLM\SYSTEM\CurrentControlSet\Services\tmhidusb\Parameters\<device>. These are the same
// values Thrustmaster's control panel shows; the driver re-applies them when the wheel starts.
// Writing needs admin rights, so saving relaunches TMControl.exe elevated with "--apply ...".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;

namespace TMControl
{
    /// <summary>Wheel settings as stored by Thrustmaster's driver (one registry subkey per base, named after its serial).</summary>
    class DriverCfg
    {
        public const string ParamsKey = @"SYSTEM\CurrentControlSet\Services\tmhidusb\Parameters";

        public int Angle = 900;            // degrees, 40..1080
        public int Gain = 7500;            // 0..10000  (Overall strength of all forces)
        public int Constant = 10000, Periodic = 10000, Spring = 10000, Damper = 10000;
        public bool AcByWheel;             // DefaultSpringIsPersistent: auto-center by the wheel instead of by the game
        public int AcStrength = 5000;      // DefaultSpringStiffness 0..10000
        public bool Combined;              // InputAxisRemap: brake and throttle on one axis (confirmed: 1 = combined)
        // BOOST (Constant + Spring), as Thrustmaster's panel stores it (confirmed by toggling it there):
        // OFF = ConstantGain 1/2 and SpringSat 5/6, ON = both 1/1 (full constant force and spring).
        public bool Boost;
        public bool Available;

        /// <summary>Thrustmaster driver package version, e.g. "2.TTRS.2026" (uninstall entry "FFB Racing Wheel drivers").</summary>
        public static string PackageVersion()
        {
            foreach (var root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                try
                {
                    using (var u = Registry.LocalMachine.OpenSubKey(root))
                    {
                        if (u == null) continue;
                        foreach (var n in u.GetSubKeyNames())
                            using (var k = u.OpenSubKey(n))
                            {
                                var name = k == null ? null : k.GetValue("DisplayName") as string;
                                if (name != null && name.IndexOf("FFB Racing Wheel", StringComparison.OrdinalIgnoreCase) >= 0)
                                    return k.GetValue("DisplayVersion") as string;
                            }
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>Version of the driver Windows has loaded for the wheel (its device driver key).</summary>
        public static string DriverVersion()
        {
            try
            {
                foreach (var key in Devices.UsbEnumKeys())
                using (var e = Registry.LocalMachine.OpenSubKey(key))
                {
                    if (e == null) continue;
                    foreach (var inst in e.GetSubKeyNames())
                        using (var k = e.OpenSubKey(inst))
                        {
                            var drv = k == null ? null : k.GetValue("Driver") as string;
                            if (drv == null) continue;
                            using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + drv))
                            {
                                var v = c == null ? null : c.GetValue("DriverVersion") as string;
                                if (v != null) return v;
                            }
                        }
                }
            }
            catch { }
            return null;
        }

        /// <summary>Thrustmaster's defaults (900 degrees, 75 % overall, 100 % gains, auto-center by the game, boost off).</summary>
        public static DriverCfg Defaults()
        {
            return new DriverCfg { Angle = 900, Gain = 7500, Constant = 10000, Periodic = 10000, Spring = 10000, Damper = 10000, AcByWheel = false, AcStrength = 5000, Combined = false, Boost = false, Available = true };
        }

        /// <summary>Copy, used for the applied / pending / live sets.</summary>
        public DriverCfg Clone() { return (DriverCfg)MemberwiseClone(); }

        /// <summary>True if all wheel settings are equal (the Apply button shows while pending and applied differ).</summary>
        public bool Same(DriverCfg o)
        {
            return o != null && Angle == o.Angle && Gain == o.Gain && Constant == o.Constant && Periodic == o.Periodic &&
                   Spring == o.Spring && Damper == o.Damper && AcByWheel == o.AcByWheel && AcStrength == o.AcStrength && Combined == o.Combined && Boost == o.Boost;
        }

        /// <summary>Reads a DWORD value or returns the default.</summary>
        static int I(RegistryKey k, string n, int def)
        {
            object v = k.GetValue(n);
            return v is int ? (int)v : def;
        }

        /// <summary>Reads the settings of the first base found under tmhidusb\Parameters. Available = false without the driver.</summary>
        public static DriverCfg Load()
        {
            var c = new DriverCfg();
            try
            {
                using (var p = Registry.LocalMachine.OpenSubKey(ParamsKey))
                {
                    if (p == null) return c;
                    foreach (var name in p.GetSubKeyNames())
                        using (var k = p.OpenSubKey(name))
                        {
                            if (k == null || k.GetValue("DefaultWheelAngleInDegrees") == null) continue;
                            c.Angle = I(k, "DefaultWheelAngleInDegrees", 900);
                            c.Gain = I(k, "OverallGain", 7500);
                            c.Constant = I(k, "ConstantForceGain", 10000);
                            c.Periodic = I(k, "PeriodicGain", 10000);
                            c.Spring = I(k, "SpringGain", 10000);
                            c.Damper = I(k, "DamperGain", 10000);
                            c.AcByWheel = I(k, "DefaultSpringIsPersistent", 0) != 0;
                            c.AcStrength = I(k, "DefaultSpringStiffness", 5000);
                            c.Combined = I(k, "InputAxisRemap", 0) != 0;
                            // missing values = driver default = OFF
                            c.Boost = I(k, "ConstantGainNominator", 1) == I(k, "ConstantGainDenominator", 2) && I(k, "ConstantGainNominator", 1) > 0;
                            c.Available = true;
                            break;
                        }
                }
            }
            catch { }
            return c;
        }

        /// <summary>Command line for the elevated "--apply" helper.</summary>
        public string ToArgs()
        {
            return string.Format(CultureInfo.InvariantCulture, "--apply angle={0} gain={1} constant={2} periodic={3} spring={4} damper={5} acwheel={6} acstrength={7} combined={8} boost={9}",
                Angle, Gain, Constant, Periodic, Spring, Damper, AcByWheel ? 1 : 0, AcStrength, Combined ? 1 : 0, Boost ? 1 : 0);
        }

        // Runs inside the elevated helper process.
        public static int ApplyElevated(string[] args)
        {
            var d = new Dictionary<string, int>();
            foreach (var a in args)
            {
                int eq = a.IndexOf('=');
                if (eq > 0) d[a.Substring(0, eq)] = int.Parse(a.Substring(eq + 1), CultureInfo.InvariantCulture);
            }
            int written = 0;
            using (var p = Registry.LocalMachine.OpenSubKey(ParamsKey, true))
            {
                if (p == null) return 2;
                foreach (var name in p.GetSubKeyNames())
                    using (var k = p.OpenSubKey(name, true))
                    {
                        if (k == null || k.GetValue("DefaultWheelAngleInDegrees") == null) continue;
                        int ang = Math.Max(40, Math.Min(1080, d["angle"]));
                        k.SetValue("DefaultWheelAngleInDegrees", ang, RegistryValueKind.DWord);
                        k.SetValue("DefaultWheelAngle", (int)Math.Round(ang / 1080.0 * 65535), RegistryValueKind.DWord);
                        k.SetValue("OverallGain", d["gain"], RegistryValueKind.DWord);
                        k.SetValue("ConstantForceGain", d["constant"], RegistryValueKind.DWord);
                        k.SetValue("PeriodicGain", d["periodic"], RegistryValueKind.DWord);
                        k.SetValue("SpringGain", d["spring"], RegistryValueKind.DWord);
                        k.SetValue("DamperGain", d["damper"], RegistryValueKind.DWord);
                        k.SetValue("DefaultSpringIsPersistent", d["acwheel"], RegistryValueKind.DWord);
                        k.SetValue("DefaultSpringStiffness", d["acstrength"], RegistryValueKind.DWord);
                        if (d.ContainsKey("combined")) k.SetValue("InputAxisRemap", d["combined"], RegistryValueKind.DWord);
                        if (d.ContainsKey("boost"))
                        {
                            bool on = d["boost"] != 0;
                            k.SetValue("ConstantGainNominator", 1, RegistryValueKind.DWord);
                            k.SetValue("ConstantGainDenominator", on ? 1 : 2, RegistryValueKind.DWord);
                            k.SetValue("SpringSatNominator", on ? 1 : 5, RegistryValueKind.DWord);
                            k.SetValue("SpringSatDenominator", on ? 1 : 6, RegistryValueKind.DWord);
                        }
                        written++;
                    }
            }
            if (written == 0) return 3;

            // Restart the wheel: the driver keeps these values in memory and only reloads them when the
            // device starts (it hands them to games and to Thrustmaster's panel). The app re-sends "open"
            // plus auto-center when the wheel reconnects.
            foreach (var key in Devices.UsbEnumKeys())
            using (var e = Registry.LocalMachine.OpenSubKey(key))
            {
                if (e != null)
                    foreach (var inst in e.GetSubKeyNames())
                    {
                        try
                        {
                            string id = key.Substring(key.IndexOf(@"USB\", StringComparison.Ordinal)) + "\\" + inst;
                            var psi = new ProcessStartInfo("pnputil.exe", "/restart-device \"" + id + "\"")
                            { UseShellExecute = false, CreateNoWindow = true };
                            using (var pr = Process.Start(psi)) pr.WaitForExit(20000);
                        }
                        catch { }
                    }
            }

            return 0;
        }
    }
}
