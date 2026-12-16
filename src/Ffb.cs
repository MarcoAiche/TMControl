// Force feedback through DirectInput 8 (plain COM vtable calls, no SDK needed).
// Plays Thrustmaster's own .ffe effect files and can open the driver's property sheet.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TMControl
{
    /// <summary>One Thrustmaster .ffe test effect (file) and the DirectInput effect objects created from it.</summary>
    class FfbEffect
    {
        public string Name, File;
        public List<IntPtr> Objects = new List<IntPtr>();
        public string Error;
    }

    /// <summary>Plays Thrustmaster's test effects through DirectInput 8 (exclusive, foreground) and opens the vendor property sheet.</summary>
    class Ffb : IDisposable
    {
        [DllImport("dinput8.dll")]
        static extern int DirectInput8Create(IntPtr hinst, int version, ref Guid riid, out IntPtr di, IntPtr outer);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReleaseD(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateDeviceD(IntPtr self, ref Guid g, out IntPtr dev, IntPtr outer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumDevicesD(IntPtr self, int type, EnumCb cb, IntPtr r, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumCb(IntPtr item, IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrD(IntPtr self, IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CoopD(IntPtr self, IntPtr hwnd, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int VoidD(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IntD(IntPtr self, int v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateEffectD(IntPtr self, ref Guid g, IntPtr eff, out IntPtr effect, IntPtr outer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumFileD(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string file, EnumCb cb, IntPtr r, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int StartD(IntPtr self, int iterations, int flags);

        static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vt = Marshal.ReadIntPtr(obj);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T));
        }

        // IDirectInputDevice8 slots
        const int D_Release = 2, D_Acquire = 7, D_Unacquire = 8, D_SetDataFormat = 11, D_SetCoop = 13,
                  D_RunControlPanel = 16, D_CreateEffect = 18, D_SendFFCommand = 22, D_EnumEffectsInFile = 27;
        // IDirectInputEffect slots
        const int E_Release = 2, E_Start = 7, E_Stop = 8;

        static readonly Guid IID_IDirectInput8W = new Guid("BF798031-483A-4DA2-AA99-5D64ED369700");
        static readonly Guid GUID_XAxis = new Guid("A36D02E0-C9F3-11CF-BFC7-444553540000");
        static readonly Guid GUID_YAxis = new Guid("A36D02E1-C9F3-11CF-BFC7-444553540000");

        IntPtr di, dev, fmt, guids;
        bool acquired;
        public readonly List<FfbEffect> Effects = new List<FfbEffect>();
        public string Status = "Not started";
        public bool Ready { get { return acquired; } }
        /// <summary>True while this app has a DirectInput device object for the wheel (counts as a force-feedback user).</summary>
        public bool Holding { get { return dev != IntPtr.Zero; } }

        /// <summary>Folder with Thrustmaster's .ffe files (from the driver's registry entry, else the default install path).</summary>
        public static string EffectFolder()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Thrustmaster\T500 RS Racing Wheel"))
                {
                    var p = k == null ? null : k.GetValue("FFBFxPath") as string;
                    if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
                }
            }
            catch { }
            const string def = @"C:\Program Files (x86)\Thrustmaster\FFB Racing wheel\ffe";
            return Directory.Exists(def) ? def : null;
        }

        /// <summary>All .ffe files, named from the file name ("06_TurboBoost" becomes "Turbo Boost").</summary>
        public static List<FfbEffect> ListEffects()
        {
            var list = new List<FfbEffect>();
            string dir = EffectFolder();
            if (dir == null) return list;
            var files = Directory.GetFiles(dir, "*.ffe");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                string n = Path.GetFileNameWithoutExtension(f);
                int us = n.IndexOf('_');
                if (us >= 0) n = n.Substring(us + 1);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < n.Length; i++)
                {
                    if (i > 0 && char.IsUpper(n[i]) && !char.IsUpper(n[i - 1])) sb.Append(' ');
                    sb.Append(n[i]);
                }
                list.Add(new FfbEffect { Name = sb.ToString(), File = f });
            }
            return list;
        }

        // Finds the first attached force-feedback device whose product GUID has the Thrustmaster vendor id.
        IntPtr FindDevice(out Guid instance)
        {
            Guid found = Guid.Empty;
            EnumCb cb = (item, r) =>
            {
                var inst = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 4), typeof(Guid));
                var prod = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 20), typeof(Guid));
                uint data1 = BitConverter.ToUInt32(prod.ToByteArray(), 0);
                if (found == Guid.Empty || (data1 & 0xFFFF) == 0x044F) found = inst;
                return (data1 & 0xFFFF) == 0x044F ? 0 : 1;
            };
            // DI8DEVCLASS_GAMECTRL = 4, DIEDFL_ATTACHEDONLY | DIEDFL_FORCEFEEDBACK
            Fn<EnumDevicesD>(di, 4)(di, 4, cb, IntPtr.Zero, 0x1 | 0x100);
            GC.KeepAlive(cb);
            instance = found;
            return found == Guid.Empty ? IntPtr.Zero : new IntPtr(1);
        }

        /// <summary>Creates DirectInput and the device object for the first force-feedback Thrustmaster wheel.</summary>
        bool Open(IntPtr hwnd)
        {
            if (dev != IntPtr.Zero) return true;
            var iid = IID_IDirectInput8W;
            int hr = DirectInput8Create(Marshal.GetHINSTANCE(typeof(Ffb).Module), 0x0800, ref iid, out di, IntPtr.Zero);
            if (hr != 0) { Status = "DirectInput unavailable (0x" + hr.ToString("X8") + ")"; return false; }
            Guid inst;
            if (FindDevice(out inst) == IntPtr.Zero) { Status = "No force-feedback wheel found"; Fn<ReleaseD>(di, 2)(di); di = IntPtr.Zero; return false; }
            hr = Fn<CreateDeviceD>(di, 3)(di, ref inst, out dev, IntPtr.Zero);
            if (hr != 0) { Status = "CreateDevice failed (0x" + hr.ToString("X8") + ")"; dev = IntPtr.Zero; Fn<ReleaseD>(di, 2)(di); di = IntPtr.Zero; return false; }
            return true;
        }

        // Builds a DIJOYSTATE-compatible data format with X/Y axes (x64 layout), so file effects that
        // reference axes by DIJOFS_X / DIJOFS_Y offsets resolve.
        IntPtr BuildFormat()
        {
            guids = Marshal.AllocHGlobal(32);
            Marshal.Copy(GUID_XAxis.ToByteArray(), 0, guids, 16);
            Marshal.Copy(GUID_YAxis.ToByteArray(), 0, new IntPtr(guids.ToInt64() + 16), 16);
            int objSize = IntPtr.Size == 8 ? 24 : 16, fmtSize = IntPtr.Size == 8 ? 32 : 24;
            IntPtr objs = Marshal.AllocHGlobal(objSize * 2);
            for (int i = 0; i < 2; i++)
            {
                IntPtr o = new IntPtr(objs.ToInt64() + i * objSize);
                int b = IntPtr.Size;
                Marshal.WriteIntPtr(o, new IntPtr(guids.ToInt64() + i * 16));
                Marshal.WriteInt32(o, b, i * 4);                                   // dwOfs
                Marshal.WriteInt32(o, b + 4, unchecked((int)0x80FFFF03));          // OPTIONAL | ANYINSTANCE | AXIS
                Marshal.WriteInt32(o, b + 8, 0);                                   // dwFlags
            }
            IntPtr f = Marshal.AllocHGlobal(fmtSize);
            Marshal.WriteInt32(f, 0, fmtSize);
            Marshal.WriteInt32(f, 4, objSize);
            Marshal.WriteInt32(f, 8, 1);       // DIDF_ABSAXIS
            Marshal.WriteInt32(f, 12, 80);     // sizeof(DIJOYSTATE)
            Marshal.WriteInt32(f, 16, 2);
            Marshal.WriteIntPtr(f, IntPtr.Size == 8 ? 24 : 20, objs);
            return f;
        }

        /// <summary>Acquires the wheel exclusively for force feedback. Effects are loaded later, one at a time.</summary>
        public bool Start(IntPtr hwnd)
        {
            if (acquired) return true;
            if (!Open(hwnd)) return false;
            if (fmt == IntPtr.Zero) fmt = BuildFormat();
            int hr = Fn<PtrD>(dev, D_SetDataFormat)(dev, fmt);
            if (hr != 0) { Status = "SetDataFormat failed (0x" + hr.ToString("X8") + ")"; return false; }
            hr = Fn<CoopD>(dev, D_SetCoop)(dev, hwnd, 0x1 | 0x4); // EXCLUSIVE | FOREGROUND
            if (hr != 0) { Status = "SetCooperativeLevel failed (0x" + hr.ToString("X8") + ")"; return false; }
            hr = Fn<VoidD>(dev, D_Acquire)(dev);
            if (hr != 0 && hr != 1) { Status = "Wheel is busy (another app has force feedback). 0x" + hr.ToString("X8"); return false; }
            acquired = true;

            Effects.Clear();
            Effects.AddRange(ListEffects());
            Status = Effects.Count == 0 ? "Thrustmaster effect files not found" : string.Format("Ready · {0} effects", Effects.Count);
            return true;
        }

        // The wheel has a limited number of effect slots, so only the effect being played is loaded.
        bool Load(FfbEffect fx)
        {
            ReleaseEffects();
            fx.Error = null;
            EnumCb cb = (item, r) =>
            {
                // DIFILEEFFECT: dwSize, GUID GuidEffect, LPCDIEFFECT lpDiEffect, ...
                var g = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 4), typeof(Guid));
                IntPtr src = Marshal.ReadIntPtr(item, IntPtr.Size == 8 ? 24 : 20);
                int size = Marshal.ReadInt32(src);
                IntPtr copy = Marshal.AllocHGlobal(size);
                var bytes = new byte[size];
                Marshal.Copy(src, bytes, 0, size);
                Marshal.Copy(bytes, 0, copy, size);
                Marshal.WriteInt32(copy, 20, -1); // dwTriggerButton = DIEB_NOTRIGGER (we trigger ourselves)
                IntPtr eff;
                int h = Fn<CreateEffectD>(dev, D_CreateEffect)(dev, ref g, copy, out eff, IntPtr.Zero);
                Marshal.FreeHGlobal(copy);
                if (h == 0 && eff != IntPtr.Zero) fx.Objects.Add(eff);
                else fx.Error = "0x" + h.ToString("X8");
                return 1;
            };
            int fh = Fn<EnumFileD>(dev, D_EnumEffectsInFile)(dev, fx.File, cb, IntPtr.Zero, 0x10); // DIFEF_MODIFYIFNEEDED
            GC.KeepAlive(cb);
            if (fh != 0 && fx.Error == null) fx.Error = "0x" + fh.ToString("X8");
            return fx.Objects.Count > 0;
        }

        /// <summary>Stops and frees all created effect objects (the base has only a few effect slots).</summary>
        void ReleaseEffects()
        {
            foreach (var fx in Effects) { foreach (var e in fx.Objects) { Fn<VoidD>(e, E_Stop)(e); Fn<ReleaseD>(e, E_Release)(e); } fx.Objects.Clear(); }
        }

        /// <summary>Loads effect <paramref name="i"/> into the base and starts it once.</summary>
        public bool Play(int i)
        {
            if (!acquired || i < 0 || i >= Effects.Count) return false;
            if (!Load(Effects[i])) { Status = Effects[i].Name + " could not be loaded (" + Effects[i].Error + ")"; return false; }
            int ok = 0;
            foreach (var e in Effects[i].Objects) if (Fn<StartD>(e, E_Start)(e, 1, 0) == 0) ok++;
            Status = ok > 0 ? "Playing " + Effects[i].Name : "Start failed";
            return ok > 0;
        }
        /// <summary>Stops every playing effect.</summary>
        public void StopAll()
        {
            if (!acquired) return;
            foreach (var fx in Effects) foreach (var e in fx.Objects) Fn<VoidD>(e, E_Stop)(e);
        }

        /// <summary>Frees all effects and releases the wheel so games and other apps can use force feedback.</summary>
        public void Stop()
        {
            if (dev == IntPtr.Zero) return;
            StopAll();
            ReleaseEffects();
            if (acquired) Fn<VoidD>(dev, D_Unacquire)(dev);
            acquired = false;
            Status = "Released";
        }

        // Opens Thrustmaster's own property sheet (the classic control panel) for the wheel.
        public bool OpenVendorPanel(IntPtr hwnd)
        {
            if (!Open(hwnd)) return false;
            return Fn<CoopD>(dev, D_RunControlPanel)(dev, hwnd, 0) == 0;
        }

        /// <summary>
        /// Releases the device and DirectInput completely. Only then does Thrustmaster's driver switch its idle spring
        /// back on (just unacquiring is not enough). <see cref="Start"/> opens everything again when needed.
        /// </summary>
        public void Dispose()
        {
            Stop();
            if (dev != IntPtr.Zero) { Fn<ReleaseD>(dev, D_Release)(dev); dev = IntPtr.Zero; }
            if (di != IntPtr.Zero) { Fn<ReleaseD>(di, 2)(di); di = IntPtr.Zero; }
        }
    }
}
