// TM Control — control center for the Thrustmaster T300 RS / T300 RS GT.
// Native WinForms, custom-drawn. Builds with the C# compiler that ships with Windows (see build.cmd).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("TM Control")]
[assembly: System.Reflection.AssemblyProduct("TM Control")]
[assembly: System.Reflection.AssemblyDescription("Unofficial control panel for the Thrustmaster T300 RS wheel base")]
[assembly: System.Reflection.AssemblyCopyright("MIT License")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace TMControl
{
    /// <summary>Win32 imports: the classic winmm joystick API (live input), DWM dark title bar and DPI awareness.</summary>
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct JOYINFOEX
        {
            public int dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos,
                       dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct JOYCAPS
        {
            public ushort wMid, wPid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public int wXmin, wXmax, wYmin, wYmax, wZmin, wZmax, wNumButtons, wPeriodMin, wPeriodMax,
                       wRmin, wRmax, wUmin, wUmax, wVmin, wVmax, wCaps, wMaxAxes, wNumAxes, wMaxButtons;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szRegKey;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szOEMVxD;
        }

        [DllImport("winmm.dll")] public static extern int joyGetPosEx(int id, ref JOYINFOEX ji);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "joyGetDevCapsW")]
        public static extern int joyGetDevCaps(IntPtr id, ref JOYCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int joyGetNumDevs();
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern int GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);
    }

    /// <summary>
    /// One game controller as Windows' winmm joystick API sees it: 6 axes (X Y Z R U V, normalized 0..1),
    /// up to 32 buttons and a POV hat. On the T300: X = steering, Y = brake, Z = clutch (Slider 0), R = throttle (Rz).
    /// </summary>
    class Joy
    {
        public int Id, Vid, Pid, NumButtons, NumAxes;
        public string Name = "";
        public int[] Min = new int[6], Max = new int[6];
        public float[] Axis = new float[6];
        public uint Buttons;
        public int Pov = -1;

        public static readonly string[] AxisNames = { "X", "Y", "Z", "R", "U", "V" };

        /// <summary>Reads the current state. Returns false if the device is gone.</summary>
        public bool Poll()
        {
            var ji = new Native.JOYINFOEX();
            ji.dwSize = Marshal.SizeOf(typeof(Native.JOYINFOEX));
            ji.dwFlags = 0xFF | 0x200; // JOY_RETURNALL | JOY_RETURNPOVCTS
            if (Native.joyGetPosEx(Id, ref ji) != 0) return false;
            int[] raw = { ji.dwXpos, ji.dwYpos, ji.dwZpos, ji.dwRpos, ji.dwUpos, ji.dwVpos };
            for (int i = 0; i < 6; i++)
            {
                float span = Max[i] - Min[i];
                Axis[i] = span > 0 ? Util.Clamp((raw[i] - Min[i]) / span, 0, 1) : 0.5f;
            }
            Buttons = (uint)ji.dwButtons;
            Pov = (ji.dwPOV & 0xFFFF) == 0xFFFF ? -1 : ji.dwPOV;
            return true;
        }

        public bool Btn(int i) { return i < 32 && (Buttons & (1u << i)) != 0; }

        public bool LooksLikeShifter
        {
            get
            {
                string n = Name.ToUpperInvariant();
                return n.Contains("SHIFT") || n.Contains("T500") || n.Contains("TH8") || n.Contains("GEAR") || n.Contains("SEQUENTIAL");
            }
        }

        /// <summary>Lists all connected controllers (joystick IDs 0-15) with their caps and OEM name.</summary>
        public static List<Joy> Scan()
        {
            var list = new List<Joy>();
            int n = Math.Min(Native.joyGetNumDevs(), 16);
            for (int i = 0; i < n; i++)
            {
                var ji = new Native.JOYINFOEX();
                ji.dwSize = Marshal.SizeOf(typeof(Native.JOYINFOEX));
                ji.dwFlags = 0xFF;
                if (Native.joyGetPosEx(i, ref ji) != 0) continue;
                var c = new Native.JOYCAPS();
                if (Native.joyGetDevCaps(new IntPtr(i), ref c, Marshal.SizeOf(typeof(Native.JOYCAPS))) != 0) continue;
                var j = new Joy { Id = i, Vid = c.wMid, Pid = c.wPid, NumButtons = c.wNumButtons, NumAxes = c.wNumAxes };
                j.Min = new[] { c.wXmin, c.wYmin, c.wZmin, c.wRmin, c.wUmin, c.wVmin };
                j.Max = new[] { c.wXmax, c.wYmax, c.wZmax, c.wRmax, c.wUmax, c.wVmax };
                for (int a = 0; a < 6; a++) if (j.Max[a] <= j.Min[a]) { j.Min[a] = 0; j.Max[a] = 65535; }
                j.Name = OemName(c.wMid, c.wPid) ?? c.szPname ?? ("Controller " + (i + 1));
                j.Poll();
                list.Add(j);
            }
            return list;
        }

        /// <summary>Friendly name the driver registered for this VID/PID (e.g. "Thrustmaster T300RS Racing Wheel").</summary>
        static string OemName(int vid, int pid)
        {
            string key = string.Format(@"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_{0:X4}&PID_{1:X4}", vid, pid);
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var k = root.OpenSubKey(key))
                    {
                        if (k == null) continue;
                        var v = k.GetValue("OEMName") as string;
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
                catch { }
            }
            return null;
        }
    }

    static class Util
    {
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }

    // ------------------------------------------------------------------ settings
    /// <summary>
    /// App-only settings in %APPDATA%\TMControl\settings.ini (theme, accent, recording keybinds, display range when no driver is present).
    /// Everything that affects the wheel itself lives in Thrustmaster's driver, see <see cref="DriverCfg"/>.
    /// </summary>
    class Settings
    {
        public int Range = 900;
        public float Center = 0;
        public int WheelAxis = 0;
        public bool Invert = false;
        public bool Dark = true;
        public int[] PedalAxis = { 2, 1, 3 };          // clutch, brake, throttle
        public float[] Rest = { 1, 1, 1 }, Full = { 0, 0, 0 };
        public string ShifterName = "";
        // app preferences (Settings page)
        public string StartBind = "key:120", StopBind = "key:121";   // F9 starts, F10 stops a recording
        public int Accent = 0xB61705;
        public bool AutoSave = true, Sound = true;
        public float ViewSeconds = 30;                                  // visible time window of the telemetry graphs

        static string PathFile
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string d = Path.Combine(appData, "TMControl");
                Directory.CreateDirectory(d);
                return Path.Combine(d, "settings.ini");
            }
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public void Save()
        {
            try
            {
                var lines = new List<string>
                {
                    "range=" + Range, "center=" + Center.ToString(Inv), "wheelAxis=" + WheelAxis,
                    "invert=" + Invert, "dark=" + Dark, "shifter=" + ShifterName,
                    "startBind=" + StartBind, "stopBind=" + StopBind, "accent=" + Accent.ToString("X6"),
                    "autoSave=" + AutoSave, "sound=" + Sound, "viewSeconds=" + ViewSeconds.ToString(Inv)
                };
                for (int i = 0; i < 3; i++)
                    lines.Add(string.Format(Inv, "pedal{0}={1},{2},{3}", i, PedalAxis[i], Rest[i], Full[i]));
                File.WriteAllLines(PathFile, lines.ToArray());
            }
            catch { }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(PathFile)) return s;
                foreach (var line in File.ReadAllLines(PathFile))
                {
                    int eq = line.IndexOf('='); if (eq < 0) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                    switch (k)
                    {
                        case "range": s.Range = int.Parse(v); break;
                        case "center": s.Center = float.Parse(v, Inv); break;
                        case "wheelAxis": s.WheelAxis = int.Parse(v); break;
                        case "invert": s.Invert = bool.Parse(v); break;
                        case "dark": s.Dark = bool.Parse(v); break;
                        case "shifter": s.ShifterName = v; break;
                        case "startBind": s.StartBind = v; break;
                        case "stopBind": s.StopBind = v; break;
                        case "accent": s.Accent = int.Parse(v, NumberStyles.HexNumber); break;
                        case "autoSave": s.AutoSave = bool.Parse(v); break;
                        case "sound": s.Sound = bool.Parse(v); break;
                        case "viewSeconds": s.ViewSeconds = float.Parse(v, Inv); break;
                        default:
                            if (k.StartsWith("pedal"))
                            {
                                int i = int.Parse(k.Substring(5)); var p = v.Split(',');
                                s.PedalAxis[i] = int.Parse(p[0]); s.Rest[i] = float.Parse(p[1], Inv); s.Full[i] = float.Parse(p[2], Inv);
                            }
                            break;
                    }
                }
            }
            catch { }
            return s;
        }
    }

    // ------------------------------------------------------------------ theme (animated blend)
    /// <summary>Theme colors. <see cref="Dark"/> animates between 0 (light) and 1 (dark) so the switch fades.</summary>
    static class T
    {
        public static float Dark;
        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static Color M(int light, int dark)
        {
            Color a = C(light), b = C(dark); float t = Dark;
            return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        public static Color Bg { get { return M(0xF2F0EB, 0x0C0E12); } }
        public static Color Rail { get { return M(0xFBFAF7, 0x12151B); } }
        public static Color Panel { get { return M(0xFFFFFF, 0x171A21); } }
        public static Color Panel2 { get { return M(0xEDEAE3, 0x232731); } }
        public static Color Line { get { return M(0xE4E0D7, 0x262B35); } }
        public static Color Text { get { return M(0x15171C, 0xEDEFF3); } }
        public static Color Muted { get { return M(0x8F897C, 0x7B8392); } }
        public static Color WheelBody { get { return M(0x23262C, 0x3B414C); } }
        public static Color Hub { get { return M(0x30343B, 0x2A2F38); } }
        public static Color Accent = C(0xB61705);            // racing red by default, chosen on the Settings page
        public static Color AccentHover { get { return Color.FromArgb(255, Math.Min(255, Accent.R + 24), Math.Min(255, Accent.G + 20), Math.Min(255, Accent.B + 14)); } }
        public static void SetAccent(int rgb) { Accent = C(rgb); }
        public static readonly Color Accent2 = C(0xE0442C);  // lighter red for the logo's third bar and notes
        public static readonly Color[] Pedal = { C(0x8B7CFF), C(0xFF3D55), C(0x22C97A) };
        public static readonly Color Good = C(0x22C97A);
    }

    /// <summary>Clickable/draggable region. The UI is immediate-mode: regions are rebuilt on every paint.</summary>
    class Hit
    {
        public RectangleF R;
        public Action Click;
        public Action<float> Drag;
    }

    // ------------------------------------------------------------------ main window
    /// <summary>
    /// The main window. A 15 ms timer (<see cref="Tick"/>) polls the wheel and repaints; <see cref="OnPaint"/> draws
    /// the sidebar and the current page. Pages: 0 Dashboard, 1 Steering, 2 Pedals, 3 Buttons, 4 Forces, 5 About,
    /// 6 Telemetry, 7 Settings (the last two live in TelemetryPage.cs).
    /// Wheel settings follow the pattern applied (what the driver holds) / pending (edited in the UI) /
    /// live (last values sent to the base); "Apply to wheel" appears while pending differs from applied.
    /// </summary>
    partial class MainForm : Form
    {
        const float RAIL = 236;
        static readonly string[] PageNames = { "Dashboard", "Steering", "Pedals", "Buttons", "Forces", "About", "Telemetry", "Settings" };
        // sidebar order; -1 = divider between groups
        static readonly int[] RailOrder = { 0, -1, 1, 2, 3, 4, -1, 6, -1, 7, 5 };
        /// <summary>Pages that work without a wheel: Dashboard, About, Telemetry (saved recordings) and Settings.</summary>
        static bool FreePage(int p) { return p == 0 || p == 5 || p == 6 || p == 7; }

        static readonly string[] PedalNames = { "Clutch", "Brake", "Throttle" };
        static readonly int[] RangePresets = { 270, 540, 720, 900, 1080 };

        readonly Settings set = Settings.Load();
        DriverCfg applied, pending, live;
        readonly Ffb ffb = new Ffb();
        List<FfbEffect> effectList = Ffb.ListEffects();
        int playing = -1; DateTime playedAt;
        uint prevButtons;
        volatile int applyResult = -1; bool applying;
        readonly Timer timer = new Timer { Interval = 15 };
        List<Joy> joys = new List<Joy>();
        Joy wheel;
        DateTime lastScan = DateTime.MinValue;
        int page;
        public int StartPage { set { if (value >= 0 && value < PageNames.Length) page = value; } }
        float scale = 1, W, H;

        readonly List<Hit> hits = new List<Hit>();
        Hit dragging;
        PointF mouse;

        const int TRACE = 300;
        readonly float[,] trace = new float[3, TRACE];
        int traceHead;
        readonly float[] steerTrace = new float[TRACE];
        readonly float[] jitter = new float[60];
        int jitterN;

        string toast; DateTime toastAt;

        readonly Font fTitle = new Font("Bahnschrift SemiBold", 26f, GraphicsUnit.Pixel);
        readonly Font fLogo = new Font("Bahnschrift SemiBold", 24f, GraphicsUnit.Pixel);
        readonly Font fTileLogo = new Font("Bahnschrift Bold", 16f, GraphicsUnit.Pixel);
        readonly Font fLabel = new Font("Bahnschrift SemiBold", 11.5f, GraphicsUnit.Pixel);
        readonly Font fNav = new Font("Segoe UI Semibold", 14f, GraphicsUnit.Pixel);
        readonly Font fBody = new Font("Segoe UI", 13.5f, GraphicsUnit.Pixel);
        readonly Font fSmall = new Font("Segoe UI", 12f, GraphicsUnit.Pixel);
        readonly Font fNum = new Font("Bahnschrift", 14f, GraphicsUnit.Pixel);
        readonly Font fNumB = new Font("Bahnschrift SemiBold", 15f, GraphicsUnit.Pixel);
        readonly Font fBig = new Font("Bahnschrift Light", 58f, GraphicsUnit.Pixel);
        readonly Font fMid = new Font("Bahnschrift Light", 30f, GraphicsUnit.Pixel);

        public MainForm()
        {
            Text = "TM Control";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoScaleMode = AutoScaleMode.None;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            ClientSize = new Size((int)(1300 * scale), (int)(820 * scale));
            MinimumSize = new Size((int)(1120 * scale), (int)(740 * scale));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            set.WheelAxis = 0; // the T300 steering axis is always X
            set.Center = 0; set.Invert = false; // no center offset or inversion: show the wheel as the game sees it
            set.PedalAxis = new[] { 2, 1, 3 }; // clutch Z (Slider 0), brake Y, throttle R (Rz)
            set.Rest = new float[] { 1, 1, 1 }; set.Full = new float[] { 0, 0, 0 }; // no calibration: pedals use their full range
            applied = DriverCfg.Load(); pending = applied.Clone();
            if (applied.Available) set.Range = applied.Angle;
            T.Dark = set.Dark ? 1 : 0;
            T.SetAccent(set.Accent);
            recordings = Recording.ListSaved();
            view = recordings.Count > 0 ? recordings[0] : null;   // newest recording
            BackColor = T.Bg;
            Rim.SetWindow(Handle);
            Rim.Start();
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBar();
            try { int dpi = Native.GetDpiForWindow(Handle); if (dpi > 0) scale = dpi / 96f; } catch { }
        }

        // Per-monitor DPI: re-scale when the window moves to a display with different scaling.
        protected override void WndProc(ref Message m)
        {
            if (TelemetryWndProc(ref m)) return;
            const int WM_DPICHANGED = 0x02E0;
            if (m.Msg == WM_DPICHANGED)
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (dpi > 0) scale = dpi / 96f;
                var nr = (NativeRect)Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                Native.SetWindowPos(Handle, IntPtr.Zero, nr.L, nr.T, nr.R - nr.L, nr.B - nr.T, 0x14); // NOZORDER | NOACTIVATE
                MinimumSize = new Size((int)(1120 * scale), (int)(740 * scale));
                Invalidate();
                return;
            }
            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int L, T, R, B; }

        void ApplyTitleBar()
        {
            int v = set.Dark ? 1 : 0;
            try { Native.DwmSetWindowAttribute(Handle, 20, ref v, 4); } catch { }
        }

        void Toast(string s) { toast = s; toastAt = DateTime.Now; }

        // ------------------------------------------------------------ input loop
        /// <summary>
        /// Input loop (every ~15 ms): rescans controllers, polls the wheel, records traces, triggers force effects on
        /// wheel buttons while the Forces page is open, re-sends settings when the wheel (re)connects, and repaints.
        /// </summary>
        void Tick()
        {
            if ((DateTime.Now - lastScan).TotalSeconds > (wheel == null ? 1.5 : 4))
            {
                lastScan = DateTime.Now;
                joys = Joy.Scan();
                PickDevices();
            }
            foreach (var j in joys.ToArray())
                if (!j.Poll()) { joys.Remove(j); PickDevices(); }

            if (wheel != null)
            {
                for (int i = 0; i < 3; i++) trace[i, traceHead] = PedalPct(i);
                steerTrace[traceHead] = SteerDeg();
                traceHead = (traceHead + 1) % TRACE;
                jitter[jitterN++ % jitter.Length] = SteerDeg();


            }

            // force feedback: hold the wheel only while the Forces page is open and the window is active
            CheckGame();
            if (page == 4 && ContainsFocus && !gameActive)
            {
                if (!ffb.Ready && !ffbTried) { ffbTried = true; ffb.Start(Handle); }
                if (ffb.Ready && wheel != null)
                {
                    uint pressed = wheel.Buttons & ~prevButtons;
                    for (int i = 0; i < Math.Min(32, ffb.Effects.Count); i++)
                        if ((pressed & (1u << i)) != 0) PlayEffect(i);
                }
            }
            // leaving the page: close DirectInput completely, otherwise the driver keeps its idle spring off
            else if (ffb.Ready || ffbTried) { ffb.Dispose(); ffbTried = false; playing = -1; }

            // the base forgets strength/auto-center when it restarts, so send the saved settings once per connection
            if (wheel == null) { sentOnConnect = false; if (!applying && !FreePage(page)) page = 0; }
            // wheel (re)connected or app started: check for a running game first, and only then ask for the rim
            else if (!sentOnConnect) { sentOnConnect = true; CheckGame(true); if (!knownGame) { rimAskedAt = DateTime.Now; Rim.Poke(); } }
            if (wheel != null)
            {
                uint down = wheel.Buttons & ~prevButtons;
                for (int i = 0; i < 32; i++) if ((down & (1u << i)) != 0) { lastButton = i; lastButtonAt = DateTime.Now; }
                if (wheel.Pov >= 0)
                {
                    string[] dirs = { "up", "up-right", "right", "down-right", "down", "down-left", "left", "up-left" };
                    lastPov = dirs[(int)Math.Round(wheel.Pov / 4500.0) % 8];
                }
                prevButtons = wheel.Buttons;
            }
            TelemetryTick();
            if (playing >= 0 && (DateTime.Now - playedAt).TotalSeconds > 2.5) playing = -1;

            if (applyResult >= 0)
            {
                int r = applyResult; applyResult = -1; applying = false;
                applied = live.Clone(); pending = live.Clone();
                Toast(r == 0 ? "Applied and saved" : r == 1223 ? "Applied to the wheel · not saved for next start" : "Applied · saving failed (code " + r + ")");
            }

            float target = set.Dark ? 1 : 0;
            T.Dark += (target - T.Dark) * 0.18f;
            if (Math.Abs(target - T.Dark) < 0.002f) T.Dark = target;
            Invalidate();
        }

        bool ffbTried;

        void PlayEffect(int i)
        {
            if (ffb.Play(i)) { playing = i; playedAt = DateTime.Now; } else { playing = -1; Toast(ffb.Status); }
        }


        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            ffb.Dispose();
            ffbTried = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { StopRecording(); ReleaseWheel(); base.OnFormClosed(e); }

        /// <summary>
        /// Sends only the rotation straight to the base, so the new lock angle can be felt at once. Everything else
        /// is applied by Thrustmaster's driver, which keeps the base's force-feedback state (idle spring, games) in sync.
        /// </summary>
        static string SendRotation(DriverCfg c)
        {
            return Hid.Send(Hid.Range(c.Angle));
        }

        /// <summary>Releases the force-feedback test effects (the driver then restores the wheel's idle state).</summary>
        void ReleaseWheel()
        {
            try { ffb.Dispose(); } catch { }
        }

        bool sentOnConnect;

        // ---- game detection: a game (or another program) is using the wheel
        bool gameActive, knownGame;
        string gameName;
        DateTime gameCheckAt = DateTime.MinValue;

        /// <summary>
        /// About every 2 s: a known sim racing game is running (Devices.KnownGames), or the last rim query found the
        /// wheel held exclusively by another program. Games can't be inspected directly (anti-cheat), so these two
        /// signals are used instead.
        /// </summary>
        void CheckGame(bool now = false)
        {
            if (!now && (DateTime.Now - gameCheckAt).TotalMilliseconds < 2000) return;
            gameCheckAt = DateTime.Now;
            string found = null;
            if (wheel != null)
            {
                try
                {
                    foreach (var pr in System.Diagnostics.Process.GetProcesses())
                    {
                        string n; if (found == null && Devices.KnownGames.TryGetValue(pr.ProcessName, out n)) found = n;
                        pr.Dispose();
                    }
                }
                catch { }
                knownGame = found != null;
                if (found == null && Rim.HeldByOtherApp) found = "another program";
            }
            gameName = found;
            gameActive = found != null;

            // the rim couldn't be read while a game was running: read it now that the wheel is free again
            if (wheel != null && !gameActive && Rim.Code == -1 && (DateTime.Now - rimAskedAt).TotalSeconds > 8)
            {
                rimAskedAt = DateTime.Now;
                Rim.Poke();
            }
        }

        DateTime rimAskedAt = DateTime.MinValue;
        /// <summary>Greys out a card and blocks its controls while a game uses the wheel.</summary>
        void LockArea(Graphics g, RectangleF r)
        {
            hits.RemoveAll(h => r.Contains(h.R.X + h.R.Width / 2, h.R.Y + h.R.Height / 2));
            Fill(g, r, 16, Alpha(T.Panel, 175));
            string note = "In use by " + (gameName ?? "a game");
            float w = TextRenderer.MeasureText(note, fSmall).Width + 28;
            var pill = new RectangleF(r.X + (r.Width - w) / 2, r.Y + r.Height / 2 - 15, w, 30);
            Fill(g, pill, 15, T.Panel2);
            StrC(g, note, fSmall, T.Text, pill);
        }

        bool NoWheel { get { return wheel == null && !applying; } }

        // Restart the app: re-detects the wheel and rim and re-reads the driver settings.
        void ReloadApp()
        {
            set.Save();
            StopRecording();
            ReleaseWheel();
            try { System.Diagnostics.Process.Start(Application.ExecutablePath); } catch { Toast("Reload failed"); return; }
            Application.Exit();
        }

        void OpenTmPanel()
        {
            // release force feedback first so Thrustmaster's panel can use the wheel
            ffb.Dispose();
            ffbTried = true;
            if (!ffb.OpenVendorPanel(Handle)) Toast("Thrustmaster panel not available");
            ffb.Dispose();   // the panel is modal; close our DirectInput connection again afterwards
            ffbTried = false;
            // pick up anything changed in Thrustmaster's panel
            applied = DriverCfg.Load(); pending = applied.Clone(); live = applied.Clone();
            if (applied.Available) { set.Range = applied.Angle; set.Save(); }
        }

        /// <summary>
        /// Apply button: 1) send the rotation to the base (instant, no admin), 2) relaunch this exe elevated with
        /// "--apply ..." to store all values in the driver and reconnect the wheel so the driver loads them.
        /// </summary>
        void ApplyToWheel()
        {
            if (applying || !pending.Available) return;
            // 1) live: send the rotation straight to the wheel base
            string err = SendRotation(pending);
            // bases without the T300 command set still get their settings through the driver (step 2)
            if (err != null && err != Hid.NotSupported) { Toast("Could not reach the wheel: " + err); return; }
            live = pending.Clone();
            set.Range = live.Angle; set.Save();
            // 2) persistent: store everything in the driver settings (admin) so it survives a restart
            applying = true;
            string args = pending.ToArgs();
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, args) { Verb = "runas", UseShellExecute = true };
                    using (var p = System.Diagnostics.Process.Start(psi)) { p.WaitForExit(); applyResult = p.ExitCode; }
                }
                catch (System.ComponentModel.Win32Exception ex) { applyResult = ex.NativeErrorCode == 1223 ? 1223 : 9; }
                catch { applyResult = 9; }
            });
            th.IsBackground = true; th.Start();
        }

        /// <summary>Chooses the wheel: a supported base by VID/PID (Devices.Bases), else by name, else the first controller with 3+ axes; never a shifter.</summary>
        void PickDevices()
        {
            var shifter = joys.Find(j => j.LooksLikeShifter); // never pick a shifter as the wheel
            wheel = joys.Find(j => Devices.FindBase(j.Vid, j.Pid) != null)
                 ?? joys.Find(j => j != shifter && Array.Exists(Devices.Bases, b => j.Name.ToUpperInvariant().Contains(b.NameMatch.ToUpperInvariant())))
                 ?? joys.Find(j => j != shifter && j.NumAxes >= 3)
                 ?? joys.Find(j => j != shifter);
        }

        /// <summary>Steering angle in degrees: X axis scaled to the wheel's rotation range (0 = center).</summary>
        float SteerDeg()
        {
            if (wheel == null) return 0;
            float v = wheel.Axis[set.WheelAxis] * 2 - 1;
            if (set.Invert) v = -v;
            return v * set.Range / 2f - set.Center;
        }

        bool Combined { get { return applied != null && applied.Combined; } }

        /// <summary>Pedal travel 0..1 (0 clutch, 1 brake, 2 throttle). In combined mode the raw axis is shown like Thrustmaster's panel.</summary>
        float PedalPct(int i)
        {
            if (wheel == null) return 0;
            if (Combined && i > 0)
            {
                // combined mode: show the raw axis exactly like Thrustmaster's panel (rests at 50 %)
                return Util.Clamp(1 - wheel.Axis[set.PedalAxis[i]], 0, 1);
            }
            float a = wheel.Axis[set.PedalAxis[i]], span = set.Full[i] - set.Rest[i];
            return Math.Abs(span) < 0.01f ? 0 : Util.Clamp((a - set.Rest[i]) / span, 0, 1);
        }

        // ------------------------------------------------------------ mouse
        PointF Logical(Point p) { return new PointF(p.X / scale, p.Y / scale); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var p = Logical(e.Location);
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                var h = hits[i];
                if (!h.R.Contains(p)) continue;
                if (h.Drag != null) { dragging = h; h.Drag(Util.Clamp((p.X - h.R.X) / h.R.Width, 0, 1)); }
                else if (h.Click != null) h.Click();
                Invalidate();
                return;
            }
            if (TelemetryMouseDown(p)) Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = Logical(e.Location);
            if (TelemetryMouseMove(mouse)) return;
            if (dragging != null) { dragging.Drag(Util.Clamp((mouse.X - dragging.R.X) / dragging.R.Width, 0, 1)); return; }
            bool over = hits.Exists(h => h.R.Contains(mouse));
            Cursor = over ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e) { dragging = null; panning = false; }

        void OnClick(RectangleF r, Action a) { hits.Add(new Hit { R = r, Click = a }); }
        bool Hover(RectangleF r) { return r.Contains(mouse); }

        // ------------------------------------------------------------ drawing helpers
        // ------------------------------------------------------------ drawing helpers
        /// <summary>Rounded-rectangle path.</summary>
        static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2);
            if (rad <= 0.5f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = RR(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (var p = RR(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        static void Str(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
        }

        static void StrIn(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(s, f, b, r, sf);
        }

        static void StrC(Graphics g, string s, Font f, Color c, RectangleF r) { StrIn(g, s, f, c, r, StringAlignment.Center, StringAlignment.Center); }

        static Color Alpha(Color c, int a) { return Color.FromArgb(a, c); }

        // Card with the signature angled accent tab next to the heading
        /// <summary>Card background with a heading (red marker + label) and an optional note on the right, all on one line.</summary>
        void Card(Graphics g, RectangleF r, string label, string right)
        {
            Fill(g, r, 16, T.Panel);
            Stroke(g, r, 16, Alpha(T.Line, (int)(255 * (0.5f + 0.5f * T.Dark))), 1);
            if (label == null) return;
            // marker, heading and note share one centre line
            float cy = r.Y + 25;
            using (var b = new SolidBrush(T.Accent))
                g.FillPolygon(b, new[] { new PointF(r.X + 22, cy + 4.5f), new PointF(r.X + 27, cy - 5.5f), new PointF(r.X + 33, cy - 5.5f), new PointF(r.X + 28, cy + 4.5f) });
            TextOnLine(g, label, fLabel, T.Muted, r.X + 39, cy, false);
            if (right != null) TextOnLine(g, right, fSmall, T.Muted, r.Right - 22, cy, true);
        }

        static readonly StringFormat Typo = MakeTypo();
        static StringFormat MakeTypo() { var f = (StringFormat)StringFormat.GenericTypographic.Clone(); f.FormatFlags |= StringFormatFlags.NoWrap; return f; }

        // Draws text so the middle of its capital letters sits exactly on centerY (font metrics, no padding).
        static void TextOnLine(Graphics g, string s, Font f, Color c, float x, float centerY, bool alignRight)
        {
            var ff = f.FontFamily; var st = f.Style;
            float em = ff.GetEmHeight(st);
            float ascent = f.Size * ff.GetCellAscent(st) / em;
            float capHalf = f.Size * 0.70f / 2;            // cap height ~0.70 em for Bahnschrift and Segoe UI
            float y = centerY - ascent + capHalf;
            if (alignRight) x -= g.MeasureString(s, f, PointF.Empty, Typo).Width;
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Typo);
        }

        void Label(Graphics g, string s, float x, float y, string right, float w)
        {
            float cy = y + 8;
            TextOnLine(g, s, fLabel, T.Muted, x, cy, false);
            if (right != null) TextOnLine(g, right, fSmall, T.Muted, x + w, cy, true);
        }

        /// <summary>Segmented/toggle chip (selected = accent color).</summary>
        void Chip(Graphics g, RectangleF r, string text, bool on, Action click)
        {
            Color bg = on ? T.Accent : (Hover(r) ? Alpha(T.Accent, 40) : T.Panel2);
            Fill(g, r, 9, bg);
            StrC(g, text, fNum, on ? Color.White : T.Text, r);
            OnClick(r, click);
        }

        void Button(Graphics g, RectangleF r, string text, bool primary, Action click)
        {
            bool hov = Hover(r);
            if (primary) Fill(g, r, 10, hov ? T.AccentHover : T.Accent);
            else { Fill(g, r, 10, hov ? T.Panel2 : T.Panel); Stroke(g, r, 10, T.Line, 1.2f); }
            StrC(g, text, fNav, primary ? Color.White : T.Text, r);
            OnClick(r, click);
        }

        void Toggle(Graphics g, RectangleF r, bool on, float anim, Action click)
        {
            Color track = on ? T.Accent : T.Panel2;
            Fill(g, r, r.Height / 2, track);
            float d = r.Height - 6, x = r.X + 3 + (r.Width - d - 6) * anim;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, r.Y + 3, d, d);
            OnClick(r, click);
        }

        /// <summary>Horizontal slider; <paramref name="drag"/> receives the new position 0..1 while dragging.</summary>
        void Slider(Graphics g, RectangleF r, float frac, Action<float> drag)
        {
            float cy = r.Y + r.Height / 2;
            Fill(g, new RectangleF(r.X, cy - 3, r.Width, 6), 3, T.Panel2);
            Fill(g, new RectangleF(r.X, cy - 3, r.Width * frac, 6), 3, T.Accent);
            float kx = r.X + r.Width * frac;
            using (var b = new SolidBrush(T.Panel)) g.FillEllipse(b, kx - 9, cy - 9, 18, 18);
            using (var p = new Pen(T.Accent, 4)) g.DrawEllipse(p, kx - 8, cy - 8, 16, 16);
            hits.Add(new Hit { R = new RectangleF(r.X - 10, r.Y - 6, r.Width + 20, r.Height + 12), Drag = drag });
        }

        // ------------------------------------------------------------ paint
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; // crisp text (the back buffer is opaque)
            g.PixelOffsetMode = PixelOffsetMode.None;                 // HighQuality shifts by half a pixel and softens glyphs
            g.ScaleTransform(scale, scale);
            W = ClientSize.Width / scale; H = ClientSize.Height / scale;
            hits.Clear();
            g.Clear(T.Bg);

            DrawRail(g);
            float x0 = RAIL + 32;
            DrawHeader(g, x0);
            var c = new RectangleF(x0, 86, W - x0 - 32, H - 86 - 28);
            int h0 = hits.Count;
            switch (page)
            {
                case 0: PageDashboard(g, c); break;
                case 1: PageSteering(g, c); break;
                case 2: PagePedals(g, c); break;
                case 3: PageButtons(g, c); break;
                case 4: PageForces(g, c); break;
                case 6: PageTelemetry(g, c); break;
                case 7: PageSettings(g, c); break;
                default: PageAbout(g, c); break;
            }
            if (NoWheel && page != 5 && page != 6 && page != 7) // Dashboard shows the overlay; About, Telemetry and Settings stay usable
            {
                // grey out the page and block its controls until the wheel is back
                hits.RemoveRange(h0, hits.Count - h0);
                using (var b = new SolidBrush(Alpha(T.Bg, 185))) g.FillRectangle(b, c.X - 4, c.Y - 4, c.Width + 8, c.Height + 8);
                var m = new RectangleF(c.X + (c.Width - 440) / 2, c.Y + (c.Height - 150) / 2, 440, 150);
                Fill(g, m, 16, T.Panel); Stroke(g, m, 16, T.Line, 1);
                DrawIcon(g, 1, m.X + m.Width / 2 - 10, m.Y + 24, T.Accent);
                StrC(g, "No wheel connected", fTile, T.Text, new RectangleF(m.X, m.Y + 54, m.Width, 26));
                StrC(g, "Plug in the T300 and switch it on. TM Control picks it up automatically.", fSmall, T.Muted, new RectangleF(m.X + 30, m.Y + 86, m.Width - 60, 40));
            }
            DrawToast(g);
        }

        /// <summary>Left sidebar: logo, page list (greyed out without a wheel), Thrustmaster panel button, wheel status, reload and dark mode.</summary>
        void DrawRail(Graphics g)
        {
            using (var b = new SolidBrush(T.Rail)) g.FillRectangle(b, 0, 0, RAIL, H);
            using (var p = new Pen(T.Line)) g.DrawLine(p, RAIL - 0.5f, 0, RAIL - 0.5f, H);

            // logo: the app icon + wordmark
            var tile = new RectangleF(24, 24, 38, 38);
            if (imgLogo != null)
            {
                var im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(imgLogo, tile); g.InterpolationMode = im;
            }
            else { Fill(g, tile, 19, T.Accent); StrC(g, "TM", fTileLogo, Color.White, tile); }
            TextOnLine(g, "Control", fLogo, T.Text, tile.Right + 10, tile.Y + tile.Height / 2, false); // centred on the logo

            float ny = 100;
            foreach (int i in RailOrder)
            {
                if (i < 0)
                {
                    // divider between groups
                    using (var p = new Pen(T.Line)) g.DrawLine(p, 28, ny + 7.5f, RAIL - 28, ny + 7.5f);
                    ny += 16;
                    continue;
                }
                var r = new RectangleF(16, ny, RAIL - 32, 42);
                ny += 46;
                bool on = page == i, off = NoWheel && !FreePage(i);
                if (on) Fill(g, r, 12, T.Panel2);
                else if (!off && Hover(r)) Fill(g, r, 12, Alpha(T.Panel2, 140));
                if (on) Fill(g, new RectangleF(r.X, r.Y + 10, 4, 22), 2, off ? T.Muted : T.Accent);
                Color ic = off ? Alpha(T.Muted, 90) : on ? T.Accent : T.Muted;
                DrawIcon(g, i, r.X + 18, r.Y + 11, ic);
                Str(g, PageNames[i], fNav, off ? Alpha(T.Muted, 90) : on ? T.Text : T.Muted, r.X + 50, r.Y + 10);
                if (i == 6 && rec != null)
                {
                    // recording indicator next to "Telemetry"
                    bool blink = DateTime.Now.Millisecond < 600;
                    using (var b = new SolidBrush(blink ? T.Accent : Alpha(T.Accent, 90))) g.FillEllipse(b, r.Right - 26, r.Y + 16, 10, 10);
                }
                int idx = i;
                if (!off) OnClick(r, () => page = idx);
            }

            // Thrustmaster's own control panel, always one click away
            var tm = new RectangleF(16, H - 196, RAIL - 32, 44);
            Fill(g, tm, 12, !NoWheel && Hover(tm) ? T.Panel2 : Alpha(T.Panel2, 110));
            Glyph(g, "\uE8A7", new RectangleF(tm.X + 14, tm.Y + 10, 26, 24), NoWheel ? Alpha(T.Muted, 90) : T.Text); // OpenInNewWindow
            Str(g, "Thrustmaster panel", fNav, NoWheel ? Alpha(T.Muted, 90) : T.Text, tm.X + 50, tm.Y + 11);
            if (!NoWheel) OnClick(tm, OpenTmPanel);

            // device status
            float y = H - 128;
            using (var p = new Pen(T.Line)) g.DrawLine(p, 24, y - 14, RAIL - 24, y - 14);
            DeviceLine(g, y + 4, "Wheel base", wheel);

            // dark mode switch
            var rl = new RectangleF(18, H - 58, 38, 38);
            Fill(g, rl, 10, Hover(rl) ? T.Panel2 : Alpha(T.Panel2, 110));
            Glyph(g, "\uE72C", rl, Hover(rl) ? T.Text : T.Muted); // Refresh
            OnClick(rl, ReloadApp);
            if (Hover(rl)) Str(g, "Reload", fSmall, T.Muted, rl.Right + 8, rl.Y - 20);

            var tr = new RectangleF(RAIL - 28 - 46, H - 52, 46, 26);
            Str(g, "Dark mode", fNav, T.Text, 66, H - 50);
            Toggle(g, tr, set.Dark, T.Dark, ToggleDark);
            OnClick(new RectangleF(62, H - 56, RAIL - 82, 34), ToggleDark);
        }

        void ToggleDark() { set.Dark = !set.Dark; set.Save(); ApplyTitleBar(); }

        void DeviceLine(Graphics g, float y, string what, Joy j)
        {
            Color dot = j != null ? T.Good : T.Muted;
            if (j != null) using (var b = new SolidBrush(Alpha(T.Good, 50))) g.FillEllipse(b, 26, y + 2, 14, 14);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 29, y + 5, 8, 8);
            Str(g, what, fSmall, T.Text, 48, y - 1);
            StrIn(g, j != null ? j.Name : "Not connected", fSmall, T.Muted, new RectangleF(48, y + 14, RAIL - 70, 18), StringAlignment.Near, StringAlignment.Near);
        }

        // Monochrome icons from the Windows icon font (Segoe Fluent Icons on Windows 11, MDL2 Assets on 10)
        static readonly Font fGlyph = MakeGlyphFont();
        static Font MakeGlyphFont()
        {
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                var f = new Font(name, 17f, GraphicsUnit.Pixel);
                if (f.Name == name) return f;
                f.Dispose();
            }
            return new Font("Segoe UI Symbol", 17f, GraphicsUnit.Pixel);
        }
        void Glyph(Graphics g, string glyph, RectangleF r, Color c)
        {
            var hint = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // icon fonts look cleaner without ClearType fringes
            StrC(g, glyph, fGlyph, c, r);
            g.TextRenderingHint = hint;
        }

        void DrawIcon(Graphics g, int i, float x, float y, Color c)
        {
            using (var p = new Pen(c, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(c))
            {
                switch (i)
                {
                    case 0: // dashboard gauge
                        g.DrawArc(p, x, y + 2, 20, 20, 160, 220);
                        g.DrawLine(p, x + 10, y + 12, x + 15, y + 6);
                        break;
                    case 1: // wheel
                        g.DrawEllipse(p, x, y, 20, 20);
                        g.DrawLine(p, x + 1, y + 9, x + 7, y + 10); g.DrawLine(p, x + 19, y + 9, x + 13, y + 10);
                        g.DrawLine(p, x + 10, y + 13, x + 10, y + 19);
                        g.FillEllipse(b, x + 7, y + 7, 6, 6);
                        break;
                    case 2: // pedals
                        g.DrawLine(p, x + 3, y + 4, x + 3, y + 18); g.DrawLine(p, x + 10, y + 2, x + 10, y + 18); g.DrawLine(p, x + 17, y + 7, x + 17, y + 18);
                        break;
                    case 3: // button grid
                        for (int k = 0; k < 4; k++) g.DrawEllipse(p, x + (k % 2) * 11 + 1, y + (k / 2) * 11 + 1, 7, 7);
                        break;
                    case 4: // force waves
                        g.DrawBezier(p, x, y + 10, x + 4, y + 1, x + 6, y + 1, x + 10, y + 10);
                        g.DrawBezier(p, x + 10, y + 10, x + 14, y + 19, x + 16, y + 19, x + 20, y + 10);
                        g.DrawLine(p, x + 2, y + 18, x + 18, y + 2);
                        break;
                    case 6: // telemetry: chart line with a record dot
                        g.DrawLine(p, x + 1, y + 19, x + 19, y + 19);
                        g.DrawLines(p, new[] { new PointF(x + 1, y + 15), new PointF(x + 6, y + 9), new PointF(x + 10, y + 13), new PointF(x + 15, y + 5) });
                        g.FillEllipse(b, x + 15.5f, y + 0.5f, 5, 5);
                        break;
                    case 7: // settings: gear
                        g.DrawEllipse(p, x + 6, y + 6, 8, 8);
                        for (int k = 0; k < 8; k++)
                        {
                            double a = k * Math.PI / 4;
                            g.DrawLine(p, x + 10 + (float)Math.Cos(a) * 6.5f, y + 10 + (float)Math.Sin(a) * 6.5f, x + 10 + (float)Math.Cos(a) * 9.5f, y + 10 + (float)Math.Sin(a) * 9.5f);
                        }
                        break;
                    default: // info
                        g.DrawEllipse(p, x, y, 20, 20);
                        g.DrawLine(p, x + 10, y + 9, x + 10, y + 15);
                        g.FillEllipse(b, x + 8.8f, y + 4.5f, 2.6f, 2.6f);
                        break;
                }
            }
        }

        /// <summary>Page title, plus Revert / Apply to wheel while there are unapplied wheel settings.</summary>
        void DrawHeader(Graphics g, float x0)
        {
            Str(g, PageNames[page], fTitle, T.Text, x0 - 2, 30);

            if (!NoWheel && !gameActive && pending != null && pending.Available && !pending.Same(applied))
            {
                var ab = new RectangleF(W - 32 - 176, 34, 176, 34);
                Button(g, ab, applying ? "Applying…" : "Apply to wheel", true, ApplyToWheel);
                var rv = new RectangleF(ab.X - 92, 34, 84, 34);
                Button(g, rv, "Revert", false, () => { pending = applied.Clone(); });
            }

        }

        void DrawToast(Graphics g)
        {
            if (toast == null) return;
            double age = (DateTime.Now - toastAt).TotalSeconds;
            if (age > 2.2) { toast = null; return; }
            int a = (int)(255 * Util.Clamp((float)Math.Min(age * 6, (2.2 - age) * 4), 0, 1));
            var sz = TextRenderer.MeasureText(toast, fNav);
            var r = new RectangleF(RAIL + (W - RAIL - sz.Width - 48) / 2, H - 70, sz.Width + 48, 40);
            Fill(g, r, 20, Color.FromArgb(a, 24, 27, 33));
            StrC(g, toast, fNav, Color.FromArgb(a, 255, 255, 255), r);
        }

        // ------------------------------------------------------------ widgets
        Font fAngle;

        /// <summary>Steering gauge: 270-degree arc filled from the center, rim image rotating with the wheel, angle readout below.</summary>
        void Gauge(Graphics g, float cx, float cy, float R)
        {
            float deg = SteerDeg(), half = set.Range / 2f;
            float frac = Util.Clamp(deg / half, -1, 1);
            var rect = new RectangleF(cx - R, cy - R, R * 2, R * 2);

            using (var p = new Pen(T.Panel2, R * 0.075f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(p, rect, 135, 270);

            for (int i = 0; i <= 36; i++)
            {
                double a = (135 + 270.0 * i / 36) * Math.PI / 180;
                bool major = i % 6 == 0;
                float r1 = R * 1.1f, r2 = R * (major ? 1.2f : 1.15f);
                using (var p = new Pen(major ? T.Muted : T.Line, major ? 2 : 1.5f))
                    g.DrawLine(p, cx + (float)Math.Cos(a) * r1, cy + (float)Math.Sin(a) * r1, cx + (float)Math.Cos(a) * r2, cy + (float)Math.Sin(a) * r2);
            }

            float sweep = 135 * frac;
            if (Math.Abs(sweep) > 0.2f)
                using (var p = new Pen(T.Accent, R * 0.075f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p, rect, 270, sweep);
            double ea = (270 + sweep) * Math.PI / 180;
            float ex = cx + (float)Math.Cos(ea) * R, ey = cy + (float)Math.Sin(ea) * R, kr = R * 0.07f;
            using (var b = new SolidBrush(T.Panel)) g.FillEllipse(b, ex - kr, ey - kr, kr * 2, kr * 2);
            using (var p = new Pen(T.Accent, 3)) g.DrawEllipse(p, ex - kr, ey - kr, kr * 2, kr * 2);

            // end labels
            double la = 135 * Math.PI / 180, ra = 45 * Math.PI / 180;
            StrC(g, "-" + half + "°", fSmall, T.Muted, new RectangleF(cx + (float)Math.Cos(la) * R * 1.32f - 30, cy + (float)Math.Sin(la) * R * 1.32f - 8, 60, 18));
            StrC(g, "+" + half + "°", fSmall, T.Muted, new RectangleF(cx + (float)Math.Cos(ra) * R * 1.32f - 30, cy + (float)Math.Sin(ra) * R * 1.32f - 8, 60, 18));

            DrawWheel(g, cx, cy - R * 0.06f, R * 0.6f, deg);
            // readout sized to the gauge and placed below the end labels, clear of the rotating photo
            float fs = Math.Max(28, Math.Min(58, R * 0.36f));
            if (fAngle == null || Math.Abs(fAngle.Size - fs) > 0.5f) { if (fAngle != null) fAngle.Dispose(); fAngle = new Font("Bahnschrift Light", fs, GraphicsUnit.Pixel); }
            StrC(g, deg.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "°", fAngle, T.Text, new RectangleF(cx - R * 1.4f, cy + R * 1.1f, R * 2.8f, fs * 1.3f));
        }

        /// <summary>Loads an image embedded into the exe by build.cmd (/resource:...).</summary>
        static Image LoadRes(string name)
        {
            try
            {
                var st = typeof(MainForm).Assembly.GetManifestResourceStream(name);
                return st == null ? null : Image.FromStream(st);
            }
            catch { return null; }
        }
        static readonly Image imgLogo = LoadRes("logo.png");

        /// <summary>Draws the mounted rim (photo) rotated by <paramref name="deg"/>; empty hub when no rim is attached.</summary>
        void DrawWheel(Graphics g, float cx, float cy, float r, float deg)
        {
            if (Rim.Code == Rim.NoRim || Rim.Code == -1) { DrawNoRim(g, cx, cy, r); return; }
            var look = CurrentRim;
            Image img = look != null ? look.Photo : null;
            if (img != null)
            {
                // real product photo, rotated with the wheel
                float size = r * look.Scale;
                var st0 = g.Save();
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TranslateTransform(cx, cy);
                g.RotateTransform(deg);
                g.DrawImage(img, -size / 2, -size / 2, size, size);
                g.Restore(st0);
                return;
            }
            // no photo for this rim yet: generic drawn wheel
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(deg);
            using (var b = new SolidBrush(T.WheelBody))
            {
                g.FillPolygon(b, new[] { new PointF(-r * 0.93f, -r * 0.02f), new PointF(-r * 0.3f, -r * 0.1f), new PointF(-r * 0.28f, r * 0.24f), new PointF(-r * 0.86f, r * 0.36f) });
                g.FillPolygon(b, new[] { new PointF(r * 0.93f, -r * 0.02f), new PointF(r * 0.3f, -r * 0.1f), new PointF(r * 0.28f, r * 0.24f), new PointF(r * 0.86f, r * 0.36f) });
                g.FillPolygon(b, new[] { new PointF(-r * 0.14f, r * 0.3f), new PointF(r * 0.14f, r * 0.3f), new PointF(r * 0.1f, r * 0.95f), new PointF(-r * 0.1f, r * 0.95f) });
            }
            using (var p = new Pen(T.WheelBody, r * 0.17f)) g.DrawEllipse(p, -r, -r, r * 2, r * 2);
            using (var p = new Pen(T.Accent, r * 0.17f)) g.DrawArc(p, -r, -r, r * 2, r * 2, 263, 14);
            using (var b = new SolidBrush(T.Hub)) g.FillEllipse(b, -r * 0.36f, -r * 0.3f, r * 0.72f, r * 0.72f);
            using (var p = new Pen(T.Accent, r * 0.035f)) g.DrawEllipse(p, -r * 0.16f, -r * 0.1f, r * 0.32f, r * 0.32f);
            using (var b = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
            {
                float d = r * 0.07f;
                g.FillEllipse(b, -r * 0.27f - d / 2, -r * 0.06f - d / 2, d, d); g.FillEllipse(b, -r * 0.27f - d / 2, r * 0.2f - d / 2, d, d);
                g.FillEllipse(b, r * 0.27f - d / 2, -r * 0.06f - d / 2, d, d); g.FillEllipse(b, r * 0.27f - d / 2, r * 0.2f - d / 2, d, d);
            }
            g.Restore(st);
        }

        // No rim on the base: show the bare quick-release hub
        void DrawNoRim(Graphics g, float cx, float cy, float r)
        {
            using (var p = new Pen(Alpha(T.Muted, 120), 2) { DashStyle = DashStyle.Dash }) g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
            using (var b = new SolidBrush(T.Hub)) g.FillEllipse(b, cx - r * 0.34f, cy - r * 0.34f, r * 0.68f, r * 0.68f);
            using (var p = new Pen(T.Muted, r * 0.04f)) g.DrawEllipse(p, cx - r * 0.2f, cy - r * 0.2f, r * 0.4f, r * 0.4f);
            StrC(g, Rim.Code == -1 ? "Detecting rim…" : "No rim", fNav, T.Muted, new RectangleF(cx - r, cy + r * 0.45f, r * 2, 24));
        }

        void PedalBarsH(Graphics g, RectangleF r)
        {
            float row = r.Height / 3;
            for (int i = 0; i < 3; i++)
            {
                float y = r.Y + i * row, pct = PedalPct(i);
                Str(g, PedalNames[i], fNav, T.Text, r.X, y + row / 2 - 10);
                var tr = new RectangleF(r.X + 86, y + row / 2 - 6, r.Width - 86 - 60, 12);
                Fill(g, tr, 6, T.Panel2);
                if (pct > 0.005f) Fill(g, new RectangleF(tr.X, tr.Y, Math.Max(12, tr.Width * pct), tr.Height), 6, T.Pedal[i]);
                StrIn(g, (pct * 100).ToString("0") + "%", fNumB, T.Text, new RectangleF(tr.Right, y, 60, row), StringAlignment.Far, StringAlignment.Center);
            }
        }

        /// <summary>Pedal telemetry graph of the last 5 seconds.</summary>
        void Trace(Graphics g, RectangleF r)
        {
            Fill(g, r, 10, Alpha(T.Panel2, 110));
            using (var p = new Pen(T.Line, 1) { DashStyle = DashStyle.Dash })
                for (int k = 1; k < 4; k++) g.DrawLine(p, r.X + 8, r.Y + r.Height * k / 4, r.Right - 8, r.Y + r.Height * k / 4);
            var ir = new RectangleF(r.X + 10, r.Y + 10, r.Width - 20, r.Height - 20);
            foreach (int i in new[] { 0, 2, 1 })
            {
                var pts = new PointF[TRACE];
                for (int k = 0; k < TRACE; k++)
                {
                    float v = trace[i, (traceHead + k) % TRACE];
                    pts[k] = new PointF(ir.X + ir.Width * k / (TRACE - 1), ir.Bottom - ir.Height * v);
                }
                using (var p = new Pen(i == 0 ? Alpha(T.Pedal[i], 170) : T.Pedal[i], 2.2f) { LineJoin = LineJoin.Round })
                    g.DrawLines(p, pts);
            }
            StrIn(g, "last 5 s", fSmall, T.Muted, new RectangleF(r.X, r.Y + 4, r.Width - 10, 18), StringAlignment.Far, StringAlignment.Near);
        }

        // ------------------------------------------------------------ pages
        // ------------------------------------------------------------ pages
        /// <summary>Dashboard: steering gauge, pedal telemetry and connected devices.</summary>
        void PageDashboard(Graphics g, RectangleF c)
        {
            float lw = (float)Math.Floor(c.Width * 0.5f);
            var L = new RectangleF(c.X, c.Y, lw - 10, c.Height);
            Card(g, L, "STEERING", (Rim.Name ?? "detecting rim…") + "  ·  " + set.Range + "°");
            float R = Math.Min(L.Width * 0.34f, (L.Height - 60) * 0.31f);
            Gauge(g, L.X + L.Width / 2, L.Y + 30 + (L.Height - 60) * 0.47f, R);
            if (wheel != null)
                StrC(g, string.Format(CultureInfo.InvariantCulture, "axis {0:0.0}%", wheel.Axis[set.WheelAxis] * 100),
                    fSmall, T.Muted, new RectangleF(L.X, L.Bottom - 44, L.Width, 20));

            var Rr = new RectangleF(c.X + lw + 10, c.Y, c.Width - lw - 10, c.Height);
            var top = new RectangleF(Rr.X, Rr.Y, Rr.Width, (float)Math.Floor(Rr.Height * 0.58f));
            Card(g, top, "PEDAL TELEMETRY", null);
            PedalBarsH(g, new RectangleF(top.X + 24, top.Y + 50, top.Width - 48, 108));
            Trace(g, new RectangleF(top.X + 24, top.Y + 172, top.Width - 48, top.Height - 196));

            float by = top.Bottom + 20;
            var dc = new RectangleF(Rr.X, by, Rr.Width, Rr.Bottom - by);
            Card(g, dc, "CONNECTED", joys.Count + (joys.Count == 1 ? " device" : " devices"));
            if (joys.Count == 0)
                StrC(g, "Plug in the wheel — it shows up here automatically.", fSmall, T.Muted, new RectangleF(dc.X + 20, dc.Y + 40, dc.Width - 40, dc.Height - 60));
            for (int i = 0; i < joys.Count && i < 4; i++)
            {
                var j = joys[i]; float y = dc.Y + 52 + i * 48;
                Fill(g, new RectangleF(dc.X + 22, y, 36, 36), 10, Alpha(T.Accent, 36));
                DrawIcon(g, 1, dc.X + 30, y + 8, T.Accent);
                StrIn(g, j.Name, fNav, T.Text, new RectangleF(dc.X + 70, y - 1, dc.Width - 90, 20), StringAlignment.Near, StringAlignment.Near);
                Str(g, string.Format("{0} axes · {1} buttons", j.NumAxes, j.NumButtons), fSmall, T.Muted, dc.X + 70, y + 18);
            }
        }

        /// <summary>Steering: live gauge, rotation + auto-center (driver), force strength + boost (driver).</summary>
        void PageSteering(Graphics g, RectangleF c)
        {
            float gap = 20;
            float gw = (float)Math.Floor(c.Width * 0.36f), cw = (float)Math.Floor((c.Width - gw - gap * 2) / 2);

            // 1) live steering
            var L = new RectangleF(c.X, c.Y, gw, c.Height);
            Card(g, L, "LIVE STEERING", Rim.Name);
            float R = Math.Min(L.Width * 0.32f, (L.Height - 60) * 0.31f);
            Gauge(g, L.X + L.Width / 2, L.Y + 30 + (L.Height - 60) * 0.47f, R);
            int n = Math.Min(jitterN, jitter.Length);
            string q = "–";
            if (n > 10)
            {
                float m = 0, v = 0;
                for (int i = 0; i < n; i++) m += jitter[i];
                m /= n;
                for (int i = 0; i < n; i++) v += (jitter[i] - m) * (jitter[i] - m);
                float sd = (float)Math.Sqrt(v / n);
                q = sd < 0.05f ? "steady  ·  ±" + sd.ToString("0.000", CultureInfo.InvariantCulture) + "°" : "moving";
            }
            StrC(g, "Signal: " + q, fSmall, T.Muted, new RectangleF(L.X, L.Bottom - 44, L.Width, 20));

            // 2) wheel: rotation + auto-center
            var M = new RectangleF(L.Right + gap, c.Y, cw, c.Height);
            Card(g, M, "WHEEL", null);
            float x = M.X + 24, w = M.Width - 48, y = M.Y + 60;
            y = RotationControl(g, x, y, w);
            if (!pending.Available)
            {
                StrIn(g, "Force strength and auto-center need Thrustmaster's driver (tmhidusb). Install the T300 RS driver package to change them here.",
                    fBody, T.Muted, new RectangleF(x, y + 52, w, 90), StringAlignment.Near, StringAlignment.Near);
                return;
            }
            y += 52;
            Label(g, "AUTO-CENTER", x, y, null, w);
            y += 24;
            Chip(g, new RectangleF(x, y, (w - 8) / 2, 36), "By the game", !pending.AcByWheel, () => pending.AcByWheel = false);
            Chip(g, new RectangleF(x + (w - 8) / 2 + 8, y, (w - 8) / 2, 36), "By the wheel", pending.AcByWheel, () => pending.AcByWheel = true);
            y += 54;
            GainRow(g, "Center spring", null, x, y, w, pending.AcStrength, v => pending.AcStrength = v, pending.AcByWheel);
            y += 84;
            Button(g, new RectangleF(x, y, 160, 38), "Load defaults", false, () => { pending = DriverCfg.Defaults(); });
            StrIn(g, "Changes apply with Apply to wheel at the top: one admin prompt, and the wheel reconnects for a moment.",
                fSmall, T.Muted, new RectangleF(x, M.Bottom - 76, w, 56), StringAlignment.Near, StringAlignment.Near);

            // 3) force strength
            var F = new RectangleF(M.Right + gap, c.Y, c.Right - M.Right - gap, c.Height);
            Card(g, F, "FORCE STRENGTH", null);
            x = F.X + 24; w = F.Width - 48; y = F.Y + 62;
            GainRow(g, "Overall", null, x, y, w, pending.Gain, v => pending.Gain = v, true);
            y += 78;
            using (var p = new Pen(T.Line)) g.DrawLine(p, x, y - 12, x + w, y - 12);
            Label(g, "DETAILED GAINS", x, y, null, w);
            y += 30;
            GainRow(g, "Constant", null, x, y, w, pending.Constant, v => pending.Constant = v, true); y += 70;
            GainRow(g, "Periodic", null, x, y, w, pending.Periodic, v => pending.Periodic = v, true); y += 70;
            GainRow(g, "Spring", null, x, y, w, pending.Spring, v => pending.Spring = v, true); y += 70;
            GainRow(g, "Damper", null, x, y, w, pending.Damper, v => pending.Damper = v, true);

            y += 82;
            using (var p = new Pen(T.Line)) g.DrawLine(p, x, y - 14, x + w, y - 14);
            Label(g, "BOOST", x, y, null, w);
            y += 24;
            Chip(g, new RectangleF(x, y, (w - 8) / 2, 36), "Off", !pending.Boost, () => pending.Boost = false);
            Chip(g, new RectangleF(x + (w - 8) / 2 + 8, y, (w - 8) / 2, 36), "On", pending.Boost, () => pending.Boost = true);

            if (gameActive) { LockArea(g, M); LockArea(g, F); }
        }
        // Rotation chips + slider. Edits the driver's wheel angle when the Thrustmaster driver is present,
        // otherwise only the display range.
        /// <summary>Rotation presets + slider. Edits the driver's lock angle (or only the display range without the driver).</summary>
        float RotationControl(Graphics g, float x, float y, float w)
        {
            bool drv = pending.Available;
            int cur = drv ? pending.Angle : set.Range;
            Action<int> setA = v => { if (drv) pending.Angle = v; else { set.Range = v; set.Save(); } };
            Label(g, "ROTATION RANGE", x, y, drv ? (pending.Angle != applied.Angle ? "not applied yet" : null) : "display only · driver not found", w);
            y += 24;
            float cw = (w - 4 * 8) / 5;
            for (int i = 0; i < RangePresets.Length; i++)
            {
                int v = RangePresets[i];
                Chip(g, new RectangleF(x + i * (cw + 8), y, cw, 34), v + "°", cur == v, () => setA(v));
            }
            y += 50;
            Slider(g, new RectangleF(x, y, w - 96, 22), (cur - 40) / 1040f, f => setA((int)(Math.Round((40 + f * 1040) / 10) * 10)));
            var vb = new RectangleF(x + w - 78, y - 6, 78, 34);
            Fill(g, vb, 9, T.Panel2);
            StrC(g, cur + "°", fNumB, T.Text, vb);
            return y;
        }

        static readonly string[] PedalAxisNames = { "Slider 0", "Y axis", "Rz axis" };
        readonly float[] peak = new float[3];
        readonly DateTime[] peakAt = new DateTime[3];
        readonly Font fPct = new Font("Bahnschrift Light", 44f, GraphicsUnit.Pixel);

        /// <summary>Pedals: three bars with peak hold, telemetry, and the Separate/Combined pedal mode (driver setting).</summary>
        void PagePedals(Graphics g, RectangleF c)
        {
            float gap = 20, lw = (float)Math.Floor(c.Width * 0.58f);
            float pw = (lw - gap * 2) / 3;

            // three tall pedal cards
            for (int i = 0; i < 3; i++)
            {
                var r = new RectangleF(c.X + i * (pw + gap), c.Y, pw, c.Height);
                Card(g, r, PedalNames[i].ToUpperInvariant(), null);
                float pct = PedalPct(i);

                // peak hold (1.5 s)
                if (pct >= peak[i] || (DateTime.Now - peakAt[i]).TotalSeconds > 1.5) { peak[i] = pct; peakAt[i] = DateTime.Now; }

                float bw = Math.Min(86, pw - 64);
                var tr = new RectangleF(r.X + (r.Width - bw) / 2, r.Y + 56, bw, r.Height - 56 - 150);
                Fill(g, tr, 18, T.Panel2);
                if (pct > 0.005f)
                {
                    float fh = Math.Max(18, tr.Height * pct);
                    using (var p = RR(new RectangleF(tr.X, tr.Bottom - fh, tr.Width, fh), 18))
                    using (var br = new LinearGradientBrush(new RectangleF(tr.X, tr.Y - 1, tr.Width, tr.Height + 2), Alpha(T.Pedal[i], 255), Alpha(T.Pedal[i], 150), LinearGradientMode.Vertical))
                        g.FillPath(br, p);
                }
                // quarter ticks
                using (var p = new Pen(Alpha(T.Muted, 70), 1))
                    for (int k = 1; k < 4; k++) { float ty = tr.Bottom - tr.Height * k / 4; g.DrawLine(p, tr.Right + 6, ty, tr.Right + 14, ty); }
                // peak marker
                if (peak[i] > 0.01f)
                {
                    float py = tr.Bottom - tr.Height * peak[i];
                    using (var p = new Pen(T.Text, 2.5f)) g.DrawLine(p, tr.X - 8, py, tr.Right + 8, py);
                }
                if (Combined && i > 0)
                    using (var p = new Pen(Alpha(T.Text, 120), 2) { DashStyle = DashStyle.Dash })
                        g.DrawLine(p, tr.X - 8, tr.Y + tr.Height / 2, tr.Right + 8, tr.Y + tr.Height / 2);

                StrC(g, (pct * 100).ToString("0") + "%", fPct, T.Text, new RectangleF(r.X, tr.Bottom + 14, r.Width, 54));
                string axis = PedalAxisNames[i] + (Combined && i > 0 ? " · combined" : "");
                StrC(g, axis, fSmall, T.Muted, new RectangleF(r.X, tr.Bottom + 70, r.Width, 18));
                if (wheel != null)
                    StrC(g, "raw " + wheel.Axis[set.PedalAxis[i]].ToString("0.000", CultureInfo.InvariantCulture), fNum, T.Muted, new RectangleF(r.X, tr.Bottom + 92, r.Width, 18));
            }

            // telemetry
            var R = new RectangleF(c.X + lw + gap, c.Y, c.Width - lw - gap, (float)Math.Floor(c.Height * 0.56f));
            Card(g, R, "TELEMETRY", null);
            Trace(g, new RectangleF(R.X + 24, R.Y + 56, R.Width - 48, R.Height - 104));
            float lx = R.X + 24;
            for (int i = 0; i < 3; i++)
            {
                using (var b = new SolidBrush(T.Pedal[i])) g.FillEllipse(b, lx, R.Bottom - 34, 10, 10);
                Str(g, PedalNames[i], fSmall, T.Muted, lx + 14, R.Bottom - 38);
                lx += 14 + TextRenderer.MeasureText(PedalNames[i], fSmall).Width + 18;
            }

            // pedal mode
            var M = new RectangleF(R.X, R.Bottom + gap, R.Width, c.Bottom - R.Bottom - gap);
            Card(g, M, "PEDAL MODE", pending.Available && pending.Combined != applied.Combined ? "not applied yet" : null);
            float x = M.X + 24, y = M.Y + 56, w = M.Width - 48;
            if (!pending.Available)
            {
                StrIn(g, "Pedal mode needs the Thrustmaster driver.", fBody, T.Muted, new RectangleF(x, y, w, 40), StringAlignment.Near, StringAlignment.Near);
                return;
            }
            float hw = (w - 8) / 2;
            Chip(g, new RectangleF(x, y, hw, 38), "Separate", !pending.Combined, () => pending.Combined = false);
            Chip(g, new RectangleF(x + hw + 8, y, hw, 38), "Combined", pending.Combined, () => pending.Combined = true);
            StrIn(g, pending.Combined
                    ? "Brake and throttle share one axis, for older games that read only one pedal axis. Pressing both at once cancels out."
                    : "Clutch, brake and throttle each have their own axis. Use this for modern games (default).",
                fSmall, T.Muted, new RectangleF(x, y + 52, w, 50), StringAlignment.Near, StringAlignment.Near);
            if (gameActive) LockArea(g, M);
        }
        readonly Font fBtn = new Font("Bahnschrift SemiBold", 22f, GraphicsUnit.Pixel);
        int lastButton = -1; DateTime lastButtonAt;
        string lastPov = "centered";

        // Button positions on the rim photos (512 px image coordinates). Btn = 0-based button index, -1 = not mapped yet.
        class Spot { public int Btn; public float X, Y, R; public bool Paddle; public string Name; }
        static Spot S(int btn, float x, float y, float r, string name) { return new Spot { Btn = btn, X = x, Y = y, R = r, Name = name }; }
        static Spot P(int btn, float x, float y, string name) { return new Spot { Btn = btn, X = x, Y = y, R = 0, Paddle = true, Name = name }; }

        /// <summary>
        /// How a rim looks in the app: its image (embedded resource, 512x512 PNG drawn by draw-rims.ps1),
        /// the image's size relative to the steering gauge, its buttons and the D-pad center (in image coordinates).
        /// Add a new rim here and its name in Devices.RimNames; see docs\ADDING-DEVICES.md.
        /// </summary>
        class RimLook
        {
            public int Code; public string Resource; public float Scale; public Spot[] Spots; public PointF Dpad;
            Image photo; bool loaded;
            public Image Photo { get { if (!loaded) { loaded = true; photo = LoadRes(Resource); } return photo; } }
        }

        static readonly RimLook[] Rims =
        {
            // T300 RS GT default rim, recorded on the user's rim. L3/R3 (buttons 11/12) sit on the base, not on the rim.
            new RimLook
            {
                Code = 6, Resource = "rim_gt.png", Scale = 2.2f, Dpad = new PointF(183, 251),
                Spots = new[]
                {
                    P(0, 121, 168, "left paddle"), P(1, 394, 168, "right paddle"),
                    S(9, 135, 199, 13, "L2"), S(8, 376, 199, 13, "R2"),
                    S(3, 315, 251, 11, "square"), S(2, 330, 234, 11, "triangle"), S(4, 349, 251, 11, "circle"), S(5, 330, 269, 11, "cross"),
                    S(6, 173, 300, 13, "SE"), S(7, 338, 300, 13, "ST"), S(12, 255, 342, 12, "PS"),
                },
            },
            // TM Open Wheel, recorded on the user's rim: matches the printed numbers except the rotary
            // (printed 13 sends button 8, printed 8 sends button 13). Buttons 11/12 are not on the front.
            new RimLook
            {
                Code = 9, Resource = "rim_open.png", Scale = 2.5f, Dpad = new PointF(183, 259),
                Spots = new[]
                {
                    P(0, 85, 210, "left paddle"), P(1, 430, 210, "right paddle"),
                    S(9, 134, 192, 17, "10"), S(2, 171, 192, 17, "3"), S(4, 340, 195, 17, "5"), S(8, 376, 194, 17, "9"),
                    S(3, 158, 327, 17, "4"), S(5, 195, 324, 17, "6"),
                    S(6, 323, 321, 11, "7"), S(7, 336, 306, 10, "13"), S(12, 353, 303, 10, "8"),
                },
            },
        };

        /// <summary>Look of the mounted rim, or null (no rim, still detecting, or a rim without an entry).</summary>
        static RimLook CurrentRim { get { foreach (var r in Rims) if (r.Code == Rim.Code) return r; return null; } }
        /// <summary>Buttons page: photo of the mounted rim with every pressed button and D-pad direction highlighted.</summary>
        void DrawRimButtons(Graphics g, RectangleF area)
        {
            var look = CurrentRim;
            Image img = look != null ? look.Photo : null;
            if (img == null)
            {
                StrC(g, Rim.Code == -1 ? "Detecting rim…" : Rim.Code == Rim.NoRim ? "No rim attached" : (Rim.Name + " · no image yet"), fNav, T.Muted, area);
                return;
            }
            float size = Math.Min(area.Width, area.Height), k = size / 512f;
            float ox = area.X + (area.Width - size) / 2, oy = area.Y + (area.Height - size) / 2;
            var im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, ox, oy, size, size);
            g.InterpolationMode = im;

            foreach (var sp in look.Spots)
            {
                if (sp.Btn < 0 || wheel == null || !wheel.Btn(sp.Btn)) continue;
                float x = ox + sp.X * k, y = oy + sp.Y * k;
                if (sp.Paddle)
                {
                    var pr = new RectangleF(x - 14 * k, y - 34 * k, 28 * k, 68 * k);
                    Fill(g, new RectangleF(pr.X - 5 * k, pr.Y - 5 * k, pr.Width + 10 * k, pr.Height + 10 * k), 16 * k, Alpha(T.Accent, 70));
                    Fill(g, pr, 12 * k, Alpha(T.Accent, 210));
                }
                else
                {
                    float r = sp.R * k;
                    using (var b = new SolidBrush(Alpha(T.Accent, 70))) g.FillEllipse(b, x - r * 1.6f, y - r * 1.6f, r * 3.2f, r * 3.2f);
                    using (var b = new SolidBrush(Alpha(T.Accent, 215))) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
                    using (var p = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1.5f, 2 * k))) g.DrawEllipse(p, x - r, y - r, r * 2, r * 2);
                }
            }

            // D-pad: light the pressed direction(s) on the rim's cross
            int pov = wheel != null ? wheel.Pov : -1;
            if (pov >= 0)
            {
                int dir = (int)Math.Round(pov / 4500.0) % 8;
                bool u = dir == 7 || dir == 0 || dir == 1, rt = dir >= 1 && dir <= 3, d = dir >= 3 && dir <= 5, l = dir >= 5 && dir <= 7;
                var dp = look.Dpad;
                float cx = ox + dp.X * k, cy = oy + dp.Y * k, off = 24 * k, rr = 9 * k;
                Action<float, float> lit = (dx, dy) =>
                {
                    using (var b = new SolidBrush(Alpha(T.Accent, 80))) g.FillEllipse(b, cx + dx - rr * 1.6f, cy + dy - rr * 1.6f, rr * 3.2f, rr * 3.2f);
                    using (var b = new SolidBrush(Alpha(T.Accent, 225))) g.FillEllipse(b, cx + dx - rr, cy + dy - rr, rr * 2, rr * 2);
                };
                if (u) lit(0, -off); if (d) lit(0, off); if (l) lit(-off, 0); if (rt) lit(off, 0);
            }
        }

        /// <summary>Buttons: rim photo with highlights, numbered button grid and the last input.</summary>
        void PageButtons(Graphics g, RectangleF c)
        {
            float lw = (float)Math.Floor(c.Width * 0.62f);
            var L = new RectangleF(c.X, c.Y, lw - 10, c.Height);
            Card(g, L, "RIM", Rim.Name);
            DrawRimButtons(g, new RectangleF(L.X + 16, L.Y + 44, L.Width - 32, L.Height - 60));

            var R = new RectangleF(c.X + lw + 10, c.Y, c.Width - lw - 10, c.Height);
            int nb = wheel != null ? Math.Max(1, Math.Min(32, wheel.NumButtons)) : 13;
            float gh = (float)Math.Floor(R.Height * 0.62f);
            var G = new RectangleF(R.X, R.Y, R.Width, gh);
            Card(g, G, "BUTTONS", null);
            int cols = 4;
            float gap = 10, x = G.X + 24, y = G.Y + 58, w = G.Width - 48;
            float bw = (w - gap * (cols - 1)) / cols, bh = Math.Min(64, bw * 0.75f);
            for (int i = 0; i < nb; i++)
            {
                var br = new RectangleF(x + (i % cols) * (bw + gap), y + (i / cols) * (bh + gap), bw, bh);
                bool on = wheel != null && wheel.Btn(i);
                bool recent = !on && i == lastButton && (DateTime.Now - lastButtonAt).TotalSeconds < 1.2;
                Fill(g, br, 12, on ? T.Accent : recent ? Alpha(T.Accent, 50) : T.Panel2);
                StrC(g, (i + 1).ToString(), fNumB, on ? Color.White : T.Text, br);
            }

            var Li = new RectangleF(R.X, G.Bottom + 20, R.Width, R.Bottom - G.Bottom - 20);
            Card(g, Li, "LAST INPUT", null);
            string last = lastButton >= 0 ? "Button " + (lastButton + 1) : "–";
            Str(g, last, fMid, T.Text, Li.X + 22, Li.Y + 52);
            Str(g, "D-pad: " + lastPov, fBody, T.Muted, Li.X + 24, Li.Y + 96);
        }
        readonly Font fTile = new Font("Bahnschrift SemiBold", 17f, GraphicsUnit.Pixel);

        /// <summary>Forces: Thrustmaster's 12 test effects (click or press wheel button 1-12) and a live steering view.</summary>
        void PageForces(Graphics g, RectangleF c)
        {
            float sw = (float)Math.Floor(c.Width * 0.34f), sgap = 20;
            var S = new RectangleF(c.Right - sw, c.Y, sw, c.Height);
            ForcesSteering(g, S);
            c = new RectangleF(c.X, c.Y, c.Width - sw - sgap, c.Height);
            Card(g, c, "TEST FORCES", !ffb.Ready && ffbTried ? ffb.Status : null); // only show problems
            float x = c.X + 24, y = c.Y + 60, w = c.Width - 48, h = c.Height - 60 - 92;
            if (effectList.Count == 0)
            {
                StrC(g, "Thrustmaster's effect files (.ffe) were not found. Install the Thrustmaster force feedback driver package.", fBody, T.Muted, new RectangleF(x, y, w, h));
            }
            int cols = 3, rows = Math.Max(1, (effectList.Count + cols - 1) / cols);
            float gap = 14, tw = (w - gap * (cols - 1)) / cols, th = Math.Min(118, (h - gap * (rows - 1)) / rows);
            for (int i = 0; i < effectList.Count; i++)
            {
                var r = new RectangleF(x + (i % cols) * (tw + gap), y + (i / cols) * (th + gap), tw, th);
                bool on = playing == i;
                Fill(g, r, 14, on ? Alpha(T.Accent, 46) : (Hover(r) ? T.Panel2 : Alpha(T.Panel2, 130)));
                if (on) Stroke(g, r, 14, T.Accent, 1.5f);
                var badge = new RectangleF(r.X + 16, r.Y + 16, 32, 32);
                Fill(g, badge, 9, on ? T.Accent : T.Panel);
                StrC(g, (i + 1).ToString(), fNumB, on ? Color.White : T.Text, badge);
                StrIn(g, effectList[i].Name, fTile, T.Text, new RectangleF(r.X + 16, r.Y + 58, r.Width - 32, 24), StringAlignment.Near, StringAlignment.Near);
                bool bad = ffb.Ready && i < ffb.Effects.Count && ffb.Effects[i].Error != null;
                if (bad) Str(g, "not supported on this wheel", fSmall, T.Pedal[1], r.X + 16, r.Y + 84);
                // play glyph
                float px = r.Right - 40, py = r.Y + 20;
                using (var b = new SolidBrush(on ? T.Accent : T.Muted))
                    g.FillPolygon(b, new[] { new PointF(px, py), new PointF(px + 16, py + 10), new PointF(px, py + 20) });
                if (on)
                {
                    float t = Util.Clamp((float)((DateTime.Now - playedAt).TotalSeconds / 2.5), 0, 1);
                    Fill(g, new RectangleF(r.X + 16, r.Bottom - 10, (r.Width - 32) * (1 - t), 3), 1.5f, T.Accent);
                }
                int idx = i;
                OnClick(r, () =>
                {
                    if (!ffb.Ready) { ffbTried = false; ffb.Start(Handle); }
                    if (ffb.Ready) PlayEffect(idx); else Toast(ffb.Status);
                });
            }
            float by = c.Bottom - 70;
            Button(g, new RectangleF(x, by, 120, 40), "Stop", true, () => { ffb.StopAll(); playing = -1; });
            StrIn(g, "Hold the wheel. Effects use the strength set on the Steering page and only play while this window is active.",
                fSmall, T.Muted, new RectangleF(x + 140, by, w - 140, 40), StringAlignment.Near, StringAlignment.Center);
            if (gameActive) LockArea(g, c);
        }

        // Live steering next to the effects: gauge with the rim photo plus the angle over the last 5 s.
        void ForcesSteering(Graphics g, RectangleF S)
        {
            Card(g, S, "STEERING", Rim.Name);
            float gh = S.Height * 0.58f;
            float R = Math.Min(S.Width * 0.3f, gh * 0.33f);
            Gauge(g, S.X + S.Width / 2, S.Y + 40 + gh * 0.44f, R);

            var tr = new RectangleF(S.X + 24, S.Y + gh + 40, S.Width - 48, S.Bottom - (S.Y + gh + 40) - 24);
            Fill(g, tr, 10, Alpha(T.Panel2, 110));
            float mid = tr.Y + tr.Height / 2;
            using (var p = new Pen(T.Line, 1) { DashStyle = DashStyle.Dash }) g.DrawLine(p, tr.X + 8, mid, tr.Right - 8, mid);
            // scale: largest recent deflection (at least 10°) so small effect wiggles stay visible
            float peakDeg = 10;
            for (int k = 0; k < TRACE; k++) peakDeg = Math.Max(peakDeg, Math.Abs(steerTrace[k]));
            var pts = new PointF[TRACE];
            var ir = new RectangleF(tr.X + 10, tr.Y + 12, tr.Width - 20, tr.Height - 24);
            for (int k = 0; k < TRACE; k++)
            {
                float v = steerTrace[(traceHead + k) % TRACE] / peakDeg;
                pts[k] = new PointF(ir.X + ir.Width * k / (TRACE - 1), ir.Y + ir.Height / 2 - v * ir.Height / 2);
            }
            using (var p = new Pen(T.Accent, 2.2f) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
            StrIn(g, "angle · last 5 s", fSmall, T.Muted, new RectangleF(tr.X + 10, tr.Y + 4, tr.Width - 20, 18), StringAlignment.Near, StringAlignment.Near);
            StrIn(g, "±" + Math.Round(peakDeg) + "°", fSmall, T.Muted, new RectangleF(tr.X + 10, tr.Y + 4, tr.Width - 20, 18), StringAlignment.Far, StringAlignment.Near);
        }

        void GainRow(Graphics g, string name, string hint, float x, float y, float w, int val, Action<int> setV, bool enabled)
        {
            Color tc = enabled ? T.Text : T.Muted;
            Str(g, name, fNav, tc, x, y);
            if (hint != null) Str(g, hint, fSmall, T.Muted, x + TextRenderer.MeasureText(name, fNav).Width + 6, y + 2);
            StrIn(g, (val / 100) + " %", fNumB, tc, new RectangleF(x, y - 2, w, 22), StringAlignment.Far, StringAlignment.Near);
            if (enabled) Slider(g, new RectangleF(x, y + 28, w, 22), val / 10000f, f => setV((int)Math.Round(f * 100) * 100));
            else Fill(g, new RectangleF(x, y + 36, w, 6), 3, T.Panel2);
        }

        string infoPackage, infoDriver, infoFirmware; DateTime infoAt = DateTime.MinValue;

        /// <summary>About: package, driver and firmware versions and the mounted rim.</summary>
        void PageAbout(Graphics g, RectangleF c)
        {
            if ((DateTime.Now - infoAt).TotalSeconds > 5)
            {
                infoAt = DateTime.Now;
                infoPackage = DriverCfg.PackageVersion();
                infoDriver = DriverCfg.DriverVersion();
                try { infoFirmware = wheel != null ? Hid.Firmware() : null; } catch { infoFirmware = null; }
            }
            var r = new RectangleF(c.X, c.Y, Math.Min(520, c.Width), 228);
            Card(g, r, "THRUSTMASTER T300 RS GT", null);
            string[] labels = { "Package", "Driver", "Firmware", "Rim" };
            string[] values = { infoPackage, infoDriver, infoFirmware, Rim.Name };
            float y = r.Y + 58;
            for (int i = 0; i < labels.Length; i++)
            {
                if (i > 0) using (var p = new Pen(T.Line)) g.DrawLine(p, r.X + 24, y - 9, r.Right - 24, y - 9);
                Str(g, labels[i], fNav, T.Muted, r.X + 24, y);
                StrIn(g, values[i] ?? "–", fNumB, T.Text, new RectangleF(r.X + 140, y, r.Width - 164, 22), StringAlignment.Far, StringAlignment.Near);
                y += 40;
            }
        }
    }

    /// <summary>
    /// Entry point. "--apply key=value ..." is the elevated helper mode used by Apply (writes the driver
    /// settings and reconnects the wheel); otherwise the window starts.
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--apply")
            {
                try { return DriverCfg.ApplyElevated(args); } catch { return 5; }
            }
            // per-monitor DPI awareness (v2), falling back to system awareness on older Windows
            bool pm = false;
            try { pm = Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            if (!pm) try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new MainForm();
            // "--page N" opens a page directly (0 Dashboard ... 6 Telemetry, 7 Settings), e.g. for screenshots
            int startPage; if (args.Length > 1 && args[0] == "--page" && int.TryParse(args[1], out startPage)) form.StartPage = startPage;
            Application.Run(form);
            return 0;
        }
    }
}
