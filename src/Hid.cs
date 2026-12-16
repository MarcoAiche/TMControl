// Sends T300 RS commands straight to the wheel base as HID output report 0x60 (63 data bytes).
// Packet formats match the open-source Linux driver hid-tmff2 (tmt300rs) and were confirmed on a
// T300 RS GT with firmware 34: the rotation change takes effect immediately.
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TMControl
{
    /// <summary>Raw HID access to the T300 base (VID 044F / PID B66E): output report 0x60 commands and HID attributes.</summary>
    static class Hid
    {
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("setupapi.dll")] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [StructLayout(LayoutKind.Sequential)] struct SP_DID { public int cbSize; public Guid g; public int flags; public IntPtr r; }
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DID did);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DID did, IntPtr buf, int size, out int req, IntPtr dev);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int w, IntPtr o);
        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);

        /// <summary>Base firmware from the HID version number (0x2200 = 34.00, matches Thrustmaster's panel).</summary>
        public static string Firmware()
        {
            string path = FindPath();
            if (path == null) return null;
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var a = new HIDD_ATTRIBUTES(); a.Size = Marshal.SizeOf(a);
                if (!HidD_GetAttributes(h, ref a)) return null;
                return string.Format("{0}.{1:00}", a.VersionNumber >> 8, a.VersionNumber & 0xFF);
            }
        }

        /// <summary>Device path of the wheel's HID interface, or null if it is not connected.</summary>
        /// <summary>Returned by <see cref="Send"/> when the connected base is not known to understand the T300 commands.</summary>
        public const string NotSupported = "live commands not supported for this base";

        static string FindPath() { WheelBase b; return FindPath(out b); }

        static string FindPath(out WheelBase found)
        {
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
            try
            {
                for (int i = 0; ; i++)
                {
                    var did = new SP_DID(); did.cbSize = Marshal.SizeOf(did);
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) { found = null; return null; }
                    int req; SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out req, IntPtr.Zero);
                    string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    Marshal.FreeHGlobal(buf);
                    found = null;
                    foreach (var b in Devices.Bases)
                        if (path.IndexOf("vid_044f&pid_" + b.PidHex, StringComparison.OrdinalIgnoreCase) >= 0) { found = b; return path; }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        // Sends each payload (without the report id) as one 64-byte report. Returns null on success.
        public static string Send(params byte[][] payloads)
        {
            WheelBase wb;
            string path = FindPath(out wb);
            if (path == null) return "wheel not found";
            if (!wb.T300Protocol) return NotSupported;
            using (var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return "could not open wheel (" + Marshal.GetLastWin32Error() + ")";
                foreach (var p in payloads)
                {
                    var b = new byte[64];
                    b[0] = 0x60;
                    Array.Copy(p, 0, b, 1, Math.Min(63, p.Length));
                    int w;
                    if (!WriteFile(h, b, 64, out w, IntPtr.Zero)) return "write failed (" + Marshal.GetLastWin32Error() + ")";
                }
            }
            return null;
        }

        // The base ignores strength and spring commands until force feedback is opened (confirmed on firmware 34).
        public static readonly byte[] Open = { 0x01, 0x05 };

        /// <summary>Rotation (lock) angle: 08 11 + degrees*60 (little endian). Confirmed on firmware 34.</summary>
        public static byte[] Range(int degrees)
        {
            int v = Math.Max(40, Math.Min(1080, degrees)) * 60;
            return new byte[] { 0x08, 0x11, (byte)(v & 0xFF), (byte)(v >> 8) };
        }

        /// <summary>Overall force gain 0..10000 as one byte: 02 + gain.</summary>
        public static byte[] Gain(int gain10000)
        {
            return new byte[] { 0x02, (byte)Math.Round(Math.Max(0, Math.Min(10000, gain10000)) / 10000.0 * 255) };
        }

        /// <summary>Auto-center spring: enable (08 04 01 00) then strength (08 03 + value LE); strength 0 = by the game.</summary>
        public static byte[][] AutoCenter(bool byWheel, int strength10000)
        {
            int v = byWheel ? (int)Math.Round(Math.Max(0, Math.Min(10000, strength10000)) / 10000.0 * 0xFFFF) : 0;
            return new[] { new byte[] { 0x08, 0x04, 0x01, 0x00 }, new byte[] { 0x08, 0x03, (byte)(v & 0xFF), (byte)(v >> 8) } };
        }
    }
}
