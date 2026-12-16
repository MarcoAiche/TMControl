// Supported hardware in one place. To add a wheel base or a rim, see docs\ADDING-DEVICES.md.
using System;
using System.Collections.Generic;

namespace TMControl
{
    /// <summary>A Thrustmaster wheel base TM Control can talk to.</summary>
    class WheelBase
    {
        /// <summary>USB product ID in PC mode, e.g. 0xB66E for the T300 RS (see tools\list-devices.ps1).</summary>
        public int Pid;
        /// <summary>Text the Windows device name contains, used to pick the base among other controllers.</summary>
        public string NameMatch;
        /// <summary>Rotation range limits in degrees.</summary>
        public int MinAngle, MaxAngle;
        /// <summary>
        /// True if the base understands the T300 RS command set used by <see cref="Hid"/>
        /// (open 01 05, rotation 08 11, gain 02, auto-center 08 04 / 08 03). Only confirmed for the T300 RS.
        /// </summary>
        public bool T300Protocol;

        public string PidHex { get { return Pid.ToString("X4"); } }
    }

    static class Devices
    {
        public const int Vendor = 0x044F;   // Thrustmaster

        /// <summary>Wheel bases, in order of preference.</summary>
        public static readonly WheelBase[] Bases =
        {
            new WheelBase { Pid = 0xB66E, NameMatch = "T300", MinAngle = 40, MaxAngle = 1080, T300Protocol = true },  // T300 RS / T300 RS GT (confirmed)
        };

        /// <summary>
        /// Rim names by the code Thrustmaster's driver reports (Escape 0x1003, see tools\query-wheel.exe).
        /// The rim's photo and button positions are in MainForm.Rims (TMControl.cs).
        /// </summary>
        public static readonly Dictionary<int, string> RimNames = new Dictionary<int, string>
        {
            { 6, "T300 RS GT Wheel" },   // default rim of the T300 RS GT (confirmed)
            { 9, "TM Open Wheel" },      // TM Open Wheel Add-On (confirmed)
        };

        public static WheelBase FindBase(int vid, int pid)
        {
            if (vid != Vendor) return null;
            foreach (var b in Bases) if (b.Pid == pid) return b;
            return null;
        }

        /// <summary>True if a HID/USB device path belongs to a supported base.</summary>
        public static bool MatchesPath(string path)
        {
            foreach (var b in Bases)
                if (path.IndexOf("vid_044f&pid_" + b.PidHex, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Registry keys of the USB device instances of all supported bases (for driver version and restart).</summary>
        public static IEnumerable<string> UsbEnumKeys()
        {
            foreach (var b in Bases) yield return @"SYSTEM\CurrentControlSet\Enum\USB\VID_044F&PID_" + b.PidHex;
        }
    }
}
