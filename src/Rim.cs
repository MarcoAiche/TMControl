// Detects which rim is mounted on the T300 base by asking Thrustmaster's DirectInput driver (tmpid.dll)
// the same way its control panel does: IDirectInputDevice8::Escape with command 0x1003
// (ESCAPE_CMD_GET_DEFAULT_RIM_CODE, found in tmpid.dll). It needs an exclusive acquire, so the app only
// asks at startup, on reload, on reconnect and when its window is activated. No forces are sent.
// Confirmed codes: 0 = no rim attached, 6 = T300 RS GT (default) wheel, 9 = TM Open Wheel.
using System;
using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;
using System.Threading;
using System.Runtime.InteropServices;

namespace TMControl
{
    /// <summary>Detected rim (code from the driver). Polled on a background thread; <see cref="Poke"/> asks for a fresh query.</summary>
    static class Rim
    {
        static volatile int code = -1;
        public const int NoRim = -2;
        // No automatic query at startup: the main window pokes once it knows no game is running, because the
        // query briefly takes the wheel and that wipes the force-feedback effects of a running game.
        static volatile bool poke = false;
        static Thread worker;
        static DateTime pokedAt = DateTime.MinValue;
        static IntPtr ownerWindow;
        public static int LastRaw = -1; // last value the driver returned, for diagnostics

        /// <summary>
        /// True if the last query could not take the wheel because another program (a game) holds it exclusively.
        /// Cleared by the next successful query.
        /// </summary>
        public static volatile bool HeldByOtherApp;

        public static int Code { get { return code; } }

        public static string Name
        {
            get
            {
                switch (code)
                {
                    case -1: return null;
                    case NoRim: return "No rim attached";
                    default:
                        string n;
                        return Devices.RimNames.TryGetValue(code, out n) ? n : "Rim code " + code;
                }
            }
        }


        /// <summary>Ask the driver to identify the rim again (reload button, wheel reconnect).</summary>
        public static void Poke() { poke = true; }
        /// <summary>Window handle used for the exclusive acquire (DirectInput needs a top-level window of this process).</summary>
        public static void SetWindow(IntPtr hwnd) { ownerWindow = hwnd; }

        [DllImport("dinput8.dll")] static extern int DirectInput8Create(IntPtr h, int v, ref Guid riid, out IntPtr di, IntPtr o);
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateDeviceD(IntPtr s, ref Guid g, out IntPtr d, IntPtr o);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumDevicesD(IntPtr s, int t, EnumCb cb, IntPtr r, int f);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumCb(IntPtr item, IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int VoidD(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrD(IntPtr s, IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CoopD(IntPtr s, IntPtr h, int f);
        const int EscGetRimCode = 0x1003;
        static T Fn<T>(IntPtr o, int slot) where T : class
        { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size), typeof(T)); }

        // Shared (non-exclusive, background) acquire for a moment, like Thrustmaster's panel does on open.
        static int Query()
        {
            var iid = new Guid("BF798031-483A-4DA2-AA99-5D64ED369700");
            IntPtr di;
            if (DirectInput8Create(Marshal.GetHINSTANCE(typeof(Rim).Module), 0x800, ref iid, out di, IntPtr.Zero) != 0) return -1;
            try
            {
                Guid inst = Guid.Empty;
                EnumCb cb = (item, r) =>
                {
                    var prod = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 20), typeof(Guid));
                    if ((BitConverter.ToUInt32(prod.ToByteArray(), 0) & 0xFFFF) != 0x044F) return 1;
                    inst = (Guid)Marshal.PtrToStructure(new IntPtr(item.ToInt64() + 4), typeof(Guid));
                    return 0;
                };
                Fn<EnumDevicesD>(di, 4)(di, 4, cb, IntPtr.Zero, 0x1 | 0x100); // game controllers, attached, force feedback
                GC.KeepAlive(cb);
                if (inst == Guid.Empty) return -1;
                IntPtr dev;
                if (Fn<CreateDeviceD>(di, 3)(di, ref inst, out dev, IntPtr.Zero) != 0) return -1;
                IntPtr fmt = Marshal.AllocHGlobal(32), esc = Marshal.AllocHGlobal(40), outBuf = Marshal.AllocHGlobal(4);
                try
                {
                    // empty DIJOYSTATE-sized data format: enough to acquire
                    Marshal.WriteInt32(fmt, 0, 32); Marshal.WriteInt32(fmt, 4, 24); Marshal.WriteInt32(fmt, 8, 1);
                    Marshal.WriteInt32(fmt, 12, 80); Marshal.WriteInt32(fmt, 16, 0); Marshal.WriteIntPtr(fmt, 24, IntPtr.Zero);
                    Fn<PtrD>(dev, 11)(dev, fmt);
                    IntPtr wnd = ownerWindow != IntPtr.Zero ? ownerWindow : GetDesktopWindow();
                    if (Fn<CoopD>(dev, 13)(dev, wnd, 0x1 | 0x8) != 0) return -1;     // EXCLUSIVE | BACKGROUND
                    int acq = Fn<VoidD>(dev, 7)(dev);
                    HeldByOtherApp = acq == unchecked((int)0x80070005);           // DIERR_OTHERAPPHASPRIO: a game has it
                    if (acq != 0) return -1;
                    try
                    {
                        // DIEFFESCAPE { dwSize, dwCommand, lpvInBuffer, cbInBuffer, lpvOutBuffer, cbOutBuffer } (x64)
                        for (int i = 0; i < 40; i += 4) Marshal.WriteInt32(esc, i, 0);
                        Marshal.WriteInt32(esc, 0, 40); Marshal.WriteInt32(esc, 4, EscGetRimCode);
                        Marshal.WriteIntPtr(esc, 24, outBuf); Marshal.WriteInt32(esc, 32, 4);
                        if (Fn<PtrD>(dev, 24)(dev, esc) != 0) return -1;
                        return Marshal.ReadInt32(outBuf);
                    }
                    finally { Fn<VoidD>(dev, 8)(dev); }
                }
                finally { Fn<VoidD>(dev, 2)(dev); Marshal.FreeHGlobal(fmt); Marshal.FreeHGlobal(esc); Marshal.FreeHGlobal(outBuf); }
            }
            finally { Fn<VoidD>(di, 2)(di); }
        }

        /// <summary>Starts the background worker; it queries the driver whenever <see cref="Poke"/> was called.</summary>
        public static void Start()
        {
            if (worker != null) return;
            worker = new Thread(() =>
            {
                while (true)
                {
                    if (poke)
                    {
                        poke = false;
                        int c = -1;
                        try { c = Query(); } catch { }
                        LastRaw = c;
                        if (c > 0) code = c;
                        else if (c == 0) code = NoRim;   // confirmed: the driver reports 0 without a rim
                        else
                        {
                            // driver busy (e.g. a game has the wheel): fall back to its last log entry
                            try { DateTime at; int l = ReadLatest(out at); if (l != -1 && code == -1) code = l; } catch { }
                        }
                    }
                    for (int i = 0; i < 20 && !poke; i++) Thread.Sleep(100);
                }
            }) { IsBackground = true, Name = "rim" };
            worker.Start();
        }

        static readonly Regex Rx = new Regex(@"rcode:(\d+)", RegexOptions.Compiled);

        /// <summary>Fallback: newest "READY: rcode:N" entry of the driver in the System event log, and its time.</summary>
        static int ReadLatest(out DateTime at)
        {
            at = DateTime.MinValue;
            var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='tmhidusb']]]") { ReverseDirection = true };
            using (var r = new EventLogReader(q))
            {
                for (int i = 0; i < 200; i++)
                {
                    using (var e = r.ReadEvent())
                    {
                        if (e == null) return -1;
                        string msg;
                        try { msg = e.FormatDescription(); } catch { msg = null; }
                        if (msg == null) continue;
                        var m = Rx.Match(msg);
                        if (!m.Success || !msg.Contains("WID:")) continue;
                        if (msg.Contains(" WID:0,")) continue; // transient entry while the base starts up
                        at = e.TimeCreated ?? DateTime.MinValue;
                        return int.Parse(m.Groups[1].Value);
                    }
                }
            }
            return -1;
        }
    }
}
