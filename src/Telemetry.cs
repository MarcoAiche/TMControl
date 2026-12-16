// Telemetry recording: samples of the three pedals and the steering angle, started and stopped by a keybind.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TMControl
{
    /// <summary>One recorded moment: time since the start, pedals 0..100 % and the steering angle in degrees.</summary>
    struct Sample
    {
        public float T, Clutch, Brake, Throttle, Steer;
        public float Pedal(int i) { return i == 0 ? Clutch : i == 1 ? Brake : Throttle; }
    }

    /// <summary>
    /// One recording. Samples are taken by the main window's input loop (about every 15 ms) and saved as CSV in
    /// %APPDATA%\TMControl\recordings. Saved recordings are listed at startup and their samples loaded when opened.
    /// </summary>
    class Recording
    {
        public DateTime Started;
        public int Range = 900;                 // wheel rotation while recording: the steering graph shows ±Range/2
        public bool Combined;                   // pedals were in combined mode
        public List<Sample> Samples = new List<Sample>();
        public string File;                     // null until saved
        float duration;                         // known from the file name list before the samples are loaded
        bool loaded = true;

        public float Duration { get { return Samples.Count > 0 ? Samples[Samples.Count - 1].T : duration; } }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Folder
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TMControl", "recordings");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        /// <summary>Writes the recording as CSV: a few "# key=value" header lines, then one row per sample.</summary>
        public bool Save()
        {
            try
            {
                if (File == null) File = Path.Combine(Folder, Started.ToString("yyyy-MM-dd_HH-mm-ss", Inv) + ".csv");
                using (var w = new StreamWriter(File))
                {
                    w.WriteLine("# TM Control recording");
                    w.WriteLine("# started=" + Started.ToString("yyyy-MM-ddTHH:mm:ss.fff", Inv));
                    w.WriteLine("# range=" + Range);
                    w.WriteLine("# combined=" + Combined);
                    w.WriteLine("# duration=" + Duration.ToString("0.000", Inv));
                    w.WriteLine("time_s,clutch_pct,brake_pct,throttle_pct,steering_deg");
                    foreach (var s in Samples)
                        w.WriteLine(string.Format(Inv, "{0:0.000},{1:0.0},{2:0.0},{3:0.0},{4:0.0}", s.T, s.Clutch, s.Brake, s.Throttle, s.Steer));
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Reads only the header (start time, range, duration), so the list opens fast.</summary>
        public static Recording Peek(string path)
        {
            var r = new Recording { File = path, loaded = false, Started = System.IO.File.GetCreationTime(path) };
            try
            {
                using (var rd = new StreamReader(path))
                {
                    string line;
                    while ((line = rd.ReadLine()) != null && line.StartsWith("#")) r.Header(line);
                }
            }
            catch { return null; }
            return r;
        }

        void Header(string line)
        {
            int eq = line.IndexOf('='); if (eq < 0) return;
            string k = line.Substring(1, eq - 1).Trim(), v = line.Substring(eq + 1).Trim();
            DateTime d; int i; float f; bool b;
            if (k == "started" && DateTime.TryParse(v, Inv, DateTimeStyles.None, out d)) Started = d;
            else if (k == "range" && int.TryParse(v, out i) && i > 0) Range = i;
            else if (k == "combined" && bool.TryParse(v, out b)) Combined = b;
            else if (k == "duration" && float.TryParse(v, NumberStyles.Float, Inv, out f)) duration = f;
        }

        /// <summary>Loads the samples of a recording listed by <see cref="Peek"/>.</summary>
        public void EnsureLoaded()
        {
            if (loaded || File == null) return;
            loaded = true;
            try
            {
                foreach (var line in System.IO.File.ReadLines(File))
                {
                    if (line.Length == 0 || line[0] == '#' || line[0] == 't') continue;
                    var p = line.Split(',');
                    if (p.Length < 5) continue;
                    Samples.Add(new Sample
                    {
                        T = float.Parse(p[0], Inv), Clutch = float.Parse(p[1], Inv), Brake = float.Parse(p[2], Inv),
                        Throttle = float.Parse(p[3], Inv), Steer = float.Parse(p[4], Inv)
                    });
                }
            }
            catch { }
        }

        /// <summary>All saved recordings, newest first.</summary>
        public static List<Recording> ListSaved()
        {
            var list = new List<Recording>();
            try
            {
                foreach (var f in Directory.GetFiles(Folder, "*.csv"))
                {
                    var r = Peek(f);
                    if (r != null) list.Add(r);
                }
            }
            catch { }
            list.Sort((a, b) => b.Started.CompareTo(a.Started));
            return list;
        }

        /// <summary>Index of the last sample at or before time t (binary search).</summary>
        public int IndexAt(float t)
        {
            int lo = 0, hi = Samples.Count - 1;
            if (hi < 0) return -1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Samples[mid].T <= t) lo = mid; else hi = mid - 1;
            }
            return lo;
        }
    }

    /// <summary>
    /// A keybind for starting or stopping a recording: a keyboard key, a wheel button or a D-pad direction.
    /// Keys are read with GetAsyncKeyState and the wheel through winmm, so both work while a game has the focus.
    /// Stored as "key:120", "btn:3" or "pov:9000".
    /// </summary>
    class Bind
    {
        public string Kind = "none";   // none, key, btn, pov
        public int Code;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        public static Bind Parse(string s)
        {
            var b = new Bind();
            if (string.IsNullOrEmpty(s)) return b;
            int c = s.IndexOf(':'), code;
            if (c > 0 && int.TryParse(s.Substring(c + 1), out code)) { b.Kind = s.Substring(0, c); b.Code = code; }
            return b;
        }

        public override string ToString() { return Kind + ":" + Code; }

        public bool Same(Bind o) { return o != null && o.Kind == Kind && o.Code == Code && Kind != "none"; }

        public static bool KeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        /// <summary>True while the key, button or D-pad direction is held.</summary>
        public bool Down(Joy wheel)
        {
            switch (Kind)
            {
                case "key": return KeyDown(Code);
                case "btn": return wheel != null && wheel.Btn(Code);
                case "pov":
                    if (wheel == null || wheel.Pov < 0) return false;
                    int d = Math.Abs(wheel.Pov - Code) % 36000; if (d > 18000) d = 36000 - d;
                    return d <= 4500;   // diagonals count for both neighbours
                default: return false;
            }
        }

        public string Name
        {
            get
            {
                switch (Kind)
                {
                    case "key": return KeyName(Code);
                    case "btn": return "Wheel button " + (Code + 1);
                    case "pov":
                        return "D-pad " + (Code == 0 ? "up" : Code == 9000 ? "right" : Code == 18000 ? "down" : Code == 27000 ? "left" : Code / 100 + "°");
                    default: return "Not set";
                }
            }
        }

        static string KeyName(int vk)
        {
            var k = (Keys)vk;
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (vk - (int)Keys.D0))).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num " + (vk - (int)Keys.NumPad0);
            switch (k)
            {
                case Keys.ShiftKey: case Keys.LShiftKey: case Keys.RShiftKey: return "Shift";
                case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey: return "Ctrl";
                case Keys.Menu: case Keys.LMenu: case Keys.RMenu: return "Alt";
                case Keys.Return: return "Enter";
                case Keys.Back: return "Backspace";
                case Keys.Capital: return "Caps Lock";
                case Keys.Next: return "Page Down";
                case Keys.Prior: return "Page Up";
                case Keys.Oemplus: return "+";
                case Keys.OemMinus: return "-";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.Multiply: return "Num *";
                case Keys.Add: return "Num +";
                case Keys.Subtract: return "Num -";
                case Keys.Divide: return "Num /";
                case Keys.Decimal: return "Num .";
            }
            return k.ToString();
        }

        /// <summary>
        /// For "press a key or button" capture: the first key, wheel button or D-pad direction that is down and
        /// wasn't down when capture started. Mouse buttons and Escape are ignored (Escape cancels).
        /// </summary>
        public static Bind Detect(Joy wheel, HashSet<string> heldAtStart)
        {
            for (int vk = 8; vk < 255; vk++)
            {
                if (vk == 0x1B || (vk >= 0xA0 && vk <= 0xA5)) continue; // Esc; left/right Shift/Ctrl/Alt (the generic ones are used)
                if (KeyDown(vk) && !heldAtStart.Contains("key:" + vk)) return new Bind { Kind = "key", Code = vk };
            }
            if (wheel != null)
            {
                for (int i = 0; i < Math.Min(32, wheel.NumButtons); i++)
                    if (wheel.Btn(i) && !heldAtStart.Contains("btn:" + i)) return new Bind { Kind = "btn", Code = i };
                if (wheel.Pov >= 0)
                {
                    int dir = (int)(Math.Round(wheel.Pov / 9000.0) % 4) * 9000;
                    if (!heldAtStart.Contains("pov:" + dir)) return new Bind { Kind = "pov", Code = dir };
                }
            }
            return null;
        }

        /// <summary>Everything held right now, so a key still held from the click isn't taken.</summary>
        public static HashSet<string> Held(Joy wheel)
        {
            var h = new HashSet<string>();
            for (int vk = 8; vk < 255; vk++) if (KeyDown(vk)) h.Add("key:" + vk);
            if (wheel != null)
            {
                for (int i = 0; i < Math.Min(32, wheel.NumButtons); i++) if (wheel.Btn(i)) h.Add("btn:" + i);
                if (wheel.Pov >= 0) h.Add("pov:" + (int)(Math.Round(wheel.Pov / 9000.0) % 4) * 9000);
            }
            return h;
        }
    }
}
