// Telemetry page (recording, session list, scrollable pedal and steering graphs) and the Settings page.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace TMControl
{
    partial class MainForm
    {
        // ---- recording state
        List<Recording> recordings = new List<Recording>();
        Recording rec;                     // recording in progress, null when idle
        Recording view;                    // recording shown in the graphs
        readonly Stopwatch recClock = new Stopwatch();
        bool prevStartDown = true, prevStopDown = true;   // true: a key held at startup doesn't trigger

        // ---- graph view
        float viewStart;                   // seconds from the start of the recording at the left edge
        bool follow = true;                // keep the newest samples in view while recording
        RectangleF graphZone, listZone;    // for the mouse wheel
        float listScroll;

        // ---- keybind capture on the Settings page
        string capturing;                  // "start" / "stop" while waiting for a key or button
        HashSet<string> capHeld;

        static readonly int[] AccentChoices = { 0xB61705, 0xE8590C, 0xD99A00, 0x1F9D55, 0x0E9AA7, 0x2F6FEB, 0x7C4DFF, 0xD6336C };
        static readonly float[] ViewChoices = { 10, 30, 60, 300, 0 };   // 0 = whole recording

        /// <summary>
        /// Called from the input loop: keybind capture, start/stop by keybind (also while a game has the focus) and
        /// one sample per tick while recording. Recording only reads the wheel, so it never disturbs a game.
        /// </summary>
        void TelemetryTick()
        {
            if (capturing != null)
            {
                if (Bind.KeyDown(0x1B)) { capturing = null; return; }   // Esc cancels
                var b = Bind.Detect(wheel, capHeld);
                if (b != null)
                {
                    if (capturing == "start") set.StartBind = b.ToString(); else set.StopBind = b.ToString();
                    set.Save();
                    capturing = null;
                    prevStartDown = prevStopDown = true;   // the key that was just bound must be released first
                }
                return;
            }

            Bind start = Bind.Parse(set.StartBind), stop = Bind.Parse(set.StopBind);
            bool sd = start.Down(wheel), ed = stop.Down(wheel);
            if (start.Same(stop))
            {
                if (sd && !prevStartDown) { if (rec == null) StartRecording(); else StopRecording(); }
            }
            else
            {
                if (sd && !prevStartDown && rec == null) StartRecording();
                if (ed && !prevStopDown && rec != null) StopRecording();
            }
            prevStartDown = sd; prevStopDown = ed;

            if (rec != null)
            {
                if (wheel == null) { StopRecording(); return; }
                rec.Samples.Add(new Sample
                {
                    T = (float)recClock.Elapsed.TotalSeconds,
                    Clutch = PedalPct(0) * 100, Brake = PedalPct(1) * 100, Throttle = PedalPct(2) * 100,
                    Steer = SteerDeg()
                });
            }
        }

        void StartRecording()
        {
            if (rec != null) return;
            if (wheel == null) { Toast("Connect the wheel to record"); return; }
            rec = new Recording { Started = DateTime.Now, Range = set.Range, Combined = Combined };
            recClock.Restart();
            view = rec; follow = true; viewStart = 0; listScroll = 0;
            Beep(1175, 90);
        }

        void StopRecording()
        {
            if (rec == null) return;
            var r = rec; rec = null; recClock.Stop();
            if (r.Samples.Count < 2) { if (view == r) view = null; return; }
            bool saved = set.AutoSave && r.Save();
            recordings.Insert(0, r);
            view = r;
            Beep(784, 140);
            Toast((saved ? "Recording saved · " : "Recording stopped · ") + Fmt(r.Duration, true));
        }

        /// <summary>
        /// Short tone through the normal audio output (an in-memory WAV). Console.Beep is not used: it goes through the
        /// legacy Beep device, which can look like a device change to games and once cut force feedback in Le Mans Ultimate.
        /// </summary>
        void Beep(int freq, int ms)
        {
            if (!set.Sound) return;
            try
            {
                var player = new System.Media.SoundPlayer(Tone(freq, ms));
                beepPlayer = player;   // keep it alive while it plays
                player.Play();         // asynchronous
            }
            catch { }
        }
        System.Media.SoundPlayer beepPlayer;

        /// <summary>16-bit mono 44.1 kHz WAV with a sine tone and short fades (no clicks).</summary>
        static System.IO.MemoryStream Tone(int freq, int ms)
        {
            const int rate = 44100;
            int n = rate * ms / 1000, fade = rate * 8 / 1000;
            var st = new System.IO.MemoryStream();
            var w = new System.IO.BinaryWriter(st);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + n * 2);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(n * 2);
            for (int i = 0; i < n; i++)
            {
                double env = Math.Min(1.0, Math.Min(i, n - 1 - i) / (double)fade);
                w.Write((short)(Math.Sin(2 * Math.PI * freq * i / rate) * 9000 * env));
            }
            w.Flush(); st.Position = 0;
            return st;
        }

        static string Fmt(double s, bool tenths)
        {
            if (s < 0) s = 0;
            int h = (int)(s / 3600), m = (int)(s / 60) % 60;
            double sec = s % 60;
            string ss = tenths ? sec.ToString("00.0", CultureInfo.InvariantCulture) : ((int)sec).ToString("00");
            if (tenths && ss == "60.0") ss = "59.9";
            return h > 0 ? h + ":" + m.ToString("00") + ":" + ss : m + ":" + ss;
        }

        // ------------------------------------------------------------ telemetry page
        /// <summary>Telemetry: record button and saved recordings on the left, pedals and steering graphs on the right.</summary>
        void PageTelemetry(Graphics g, RectangleF c)
        {
            float lw = 250;
            var L = new RectangleF(c.X, c.Y, lw, c.Height);
            DrawRecordings(g, L);

            var R = new RectangleF(c.X + lw + 20, c.Y, c.Width - lw - 20, c.Height);
            var r = view;
            if (r != null && r != rec) r.EnsureLoaded();
            float dur = r != null ? r.Duration : 0;

            // visible window
            float win = EffectiveWindow(r);
            float maxStart = Math.Max(0, dur - win);
            if (r == rec && follow) viewStart = maxStart;
            viewStart = Util.Clamp(viewStart, 0, maxStart);
            float t0 = viewStart, t1 = viewStart + win;

            // toolbar: what is shown, and the time window
            float ty = R.Y + 17;
            string what = r == null ? "No recording" :
                r.Started.ToString("ddd d MMM yyyy · HH:mm:ss", CultureInfo.InvariantCulture) + "  ·  " + Fmt(dur, true);
            TextOnLine(g, what, fNav, r == null ? T.Muted : T.Text, R.X + 2, ty, false);
            string[] names = { "10 s", "30 s", "1 min", "5 min", "All" };
            float cx = R.Right;
            for (int i = ViewChoices.Length - 1; i >= 0; i--)
            {
                float w = i == 4 ? 46 : i >= 2 ? 58 : 50;
                cx -= w;
                float v = ViewChoices[i];
                Chip(g, new RectangleF(cx, R.Y, w, 32), names[i], Math.Abs(set.ViewSeconds - v) < 0.01f, () => { SetWindow(v); });
                cx -= 6;
            }

            float top = R.Y + 48, gap = 20, ch = (R.Bottom - top - gap) / 2;
            var P = new RectangleF(R.X, top, R.Width, ch);
            var S = new RectangleF(R.X, top + ch + gap, R.Width, ch);
            graphZone = new RectangleF(R.X, top, R.Width, R.Bottom - top);

            Card(g, P, "PEDALS", null);
            // legend
            float lx = P.Right - 22;
            for (int i = 2; i >= 0; i--)
            {
                float tw = g.MeasureString(PedalNames[i], fSmall, PointF.Empty, Typo).Width;
                lx -= tw; TextOnLine(g, PedalNames[i], fSmall, T.Muted, lx, P.Y + 25, false);
                lx -= 14; using (var b = new SolidBrush(T.Pedal[i])) g.FillEllipse(b, lx, P.Y + 21, 8, 8);
                lx -= 14;
            }
            int range = r != null ? r.Range : set.Range;
            Card(g, S, "STEERING", range + "° rotation");

            var pp = PlotArea(P, 0); var sp = PlotArea(S, 18);
            plotRect = pp;
            DrawPlot(g, pp, r, t0, t1, true, range);
            DrawPlot(g, sp, r, t0, t1, false, range);

            // scrollbar under the steering graph
            var track = new RectangleF(sp.X, S.Bottom - 22, sp.Width, 8);
            Fill(g, track, 4, T.Panel2);
            if (r != null && dur > win)
            {
                float tw = Math.Max(30, track.Width * win / dur);
                float tx = track.X + (track.Width - tw) * (maxStart > 0 ? viewStart / maxStart : 0);
                Fill(g, new RectangleF(tx, track.Y, tw, track.Height), 4, Hover(new RectangleF(track.X, track.Y - 8, track.Width, 24)) ? T.Accent : Alpha(T.Accent, 170));
                float wCopy = win, dCopy = dur;
                hits.Add(new Hit
                {
                    R = new RectangleF(track.X, track.Y - 8, track.Width, 24),
                    Drag = f =>
                    {
                        viewStart = Util.Clamp(f * dCopy - wCopy / 2, 0, Math.Max(0, dCopy - wCopy));
                        follow = viewStart >= dCopy - wCopy - 0.05f;
                    }
                });
            }

            // hover: values at the time under the mouse, in both graphs
            if (r != null && r.Samples.Count > 0 && mouse.X >= pp.X && mouse.X <= pp.Right &&
                ((mouse.Y >= pp.Y && mouse.Y <= pp.Bottom) || (mouse.Y >= sp.Y && mouse.Y <= sp.Bottom)))
            {
                float t = t0 + (mouse.X - pp.X) / pp.Width * (t1 - t0);
                int k = r.IndexAt(t);
                if (k >= 0 && t <= dur)
                {
                    var s = r.Samples[k];
                    using (var pen = new Pen(Alpha(T.Text, 120), 1))
                    {
                        g.DrawLine(pen, mouse.X, pp.Y, mouse.X, pp.Bottom);
                        g.DrawLine(pen, mouse.X, sp.Y, mouse.X, sp.Bottom);
                    }
                    var box = new RectangleF(mouse.X + 14, pp.Y + 8, 168, 112);
                    if (box.Right > pp.Right - 4) box.X = mouse.X - 14 - box.Width;
                    Fill(g, box, 10, T.Panel); Stroke(g, box, 10, T.Line, 1);
                    TextOnLine(g, Fmt(s.T, true), fNumB, T.Text, box.X + 12, box.Y + 16, false);
                    TextOnLine(g, r.Started.AddSeconds(s.T).ToString("HH:mm:ss", CultureInfo.InvariantCulture), fSmall, T.Muted, box.Right - 12, box.Y + 16, true);
                    for (int i = 0; i < 3; i++)
                    {
                        float yy = box.Y + 40 + i * 20;
                        using (var b = new SolidBrush(T.Pedal[i])) g.FillEllipse(b, box.X + 12, yy - 4, 8, 8);
                        TextOnLine(g, PedalNames[i], fSmall, T.Muted, box.X + 26, yy, false);
                        TextOnLine(g, s.Pedal(i).ToString("0", CultureInfo.InvariantCulture) + "%", fNum, T.Text, box.Right - 12, yy, true);
                    }
                    float sy = box.Y + 100;
                    using (var b = new SolidBrush(T.Accent)) g.FillEllipse(b, box.X + 12, sy - 4, 8, 8);
                    TextOnLine(g, "Steering", fSmall, T.Muted, box.X + 26, sy, false);
                    TextOnLine(g, s.Steer.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "°", fNum, T.Text, box.Right - 12, sy, true);
                }
            }
        }

        void SetWindow(float seconds)
        {
            set.ViewSeconds = seconds; set.Save();
            if (view == rec) follow = true;
        }

        static RectangleF PlotArea(RectangleF card, float extraBottom)
        {
            return new RectangleF(card.X + 66, card.Y + 52, card.Width - 66 - 24, card.Height - 52 - 34 - extraBottom);
        }

        /// <summary>One graph: pedals 0-100 % (three lines) or steering ±range/2, with time labels below.</summary>
        void DrawPlot(Graphics g, RectangleF p, Recording r, float t0, float t1, bool pedals, int range)
        {
            Fill(g, p, 8, Alpha(T.Panel2, 110));
            float half = range / 2f;
            float vmin = pedals ? 0 : -half, vmax = pedals ? 100 : half;

            // value grid
            for (int k = 0; k <= 4; k++)
            {
                float v = vmin + (vmax - vmin) * k / 4;
                float y = p.Bottom - p.Height * k / 4;
                if (k > 0 && k < 4)
                    using (var pen = new Pen(k == 2 && !pedals ? T.Muted : T.Line, 1) { DashStyle = k == 2 && !pedals ? DashStyle.Solid : DashStyle.Dash })
                        g.DrawLine(pen, p.X, y, p.Right, y);
                string lbl = pedals ? v.ToString("0", CultureInfo.InvariantCulture) + "%"
                                    : (v > 0 ? "+" : "") + v.ToString("0", CultureInfo.InvariantCulture) + "°";
                TextOnLine(g, lbl, fSmall, T.Muted, p.X - 10, y, true);
            }

            // time grid and labels: a "nice" step that leaves about 90 px between labels
            float span = Math.Max(0.001f, t1 - t0);
            float[] steps = { 0.1f, 0.2f, 0.5f, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 };
            float step = steps[steps.Length - 1];
            foreach (var st in steps) if (span / st <= p.Width / 90) { step = st; break; }
            double first = Math.Ceiling(t0 / step - 1e-6) * step;
            for (double t = first; t <= t1 + 1e-6; t += step)
            {
                float x = p.X + (float)((t - t0) / span) * p.Width;
                using (var pen = new Pen(Alpha(T.Line, 160), 1)) g.DrawLine(pen, x, p.Y, x, p.Bottom);
                string lbl = Fmt(t, step < 1);
                float w = g.MeasureString(lbl, fSmall, PointF.Empty, Typo).Width;
                float lxx = Util.Clamp(x - w / 2, p.X - 4, p.Right - w + 4);
                TextOnLine(g, lbl, fSmall, T.Muted, lxx, p.Bottom + 14, false);
            }

            if (r == null || r.Samples.Count < 2) return;
            var clip = g.Clip; g.SetClip(new RectangleF(p.X, p.Y - 2, p.Width, p.Height + 4));
            if (pedals)
            {
                foreach (int i in new[] { 0, 2, 1 })
                {
                    var pts = Line(r, i, t0, t1, p, vmin, vmax);
                    if (pts != null)
                        using (var pen = new Pen(i == 0 ? Alpha(T.Pedal[i], 190) : T.Pedal[i], 2f) { LineJoin = LineJoin.Round })
                            g.DrawLines(pen, pts);
                }
            }
            else
            {
                var pts = Line(r, 3, t0, t1, p, vmin, vmax);
                if (pts != null) using (var pen = new Pen(T.Accent, 2f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
            }
            g.Clip = clip;
        }

        static float Val(Sample s, int ch) { return ch < 3 ? s.Pedal(ch) : s.Steer; }

        /// <summary>Points of one channel between t0 and t1. Dense data is reduced to a min/max pair per pixel column, so peaks stay visible.</summary>
        static PointF[] Line(Recording r, int ch, float t0, float t1, RectangleF p, float vmin, float vmax)
        {
            var sm = r.Samples;
            int i0 = Math.Max(0, r.IndexAt(t0)), i1 = Math.Min(sm.Count - 1, r.IndexAt(t1) + 1);
            if (i1 - i0 < 1) return null;
            float span = Math.Max(0.001f, t1 - t0), vs = vmax - vmin;
            Func<float, float> X = t => p.X + (t - t0) / span * p.Width;
            Func<float, float> Y = v => p.Bottom - Util.Clamp((v - vmin) / vs, -0.01f, 1.01f) * p.Height;
            var pts = new List<PointF>();
            if (i1 - i0 + 1 <= p.Width * 2)
            {
                for (int i = i0; i <= i1; i++) pts.Add(new PointF(X(sm[i].T), Y(Val(sm[i], ch))));
            }
            else
            {
                int col = -1; float lo = 0, hi = 0, colX = 0;
                for (int i = i0; i <= i1; i++)
                {
                    float x = X(sm[i].T), v = Val(sm[i], ch);
                    int c = (int)Math.Floor(x);
                    if (c != col)
                    {
                        if (col >= 0) { pts.Add(new PointF(colX, Y(lo))); if (hi != lo) pts.Add(new PointF(colX, Y(hi))); }
                        col = c; lo = hi = v; colX = x;
                    }
                    else { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                }
                pts.Add(new PointF(colX, Y(lo))); if (hi != lo) pts.Add(new PointF(colX, Y(hi)));
            }
            return pts.Count >= 2 ? pts.ToArray() : null;
        }

        /// <summary>Left column: record button, status, the list of recordings and actions for the selected one.</summary>
        void DrawRecordings(Graphics g, RectangleF L)
        {
            Card(g, L, "RECORDINGS", recordings.Count > 0 ? recordings.Count.ToString() : null);
            float x = L.X + 18, w = L.Width - 36;

            // record / stop
            var rb = new RectangleF(x, L.Y + 52, w, 44);
            bool on = rec != null;
            bool hov = Hover(rb) && (on || wheel != null);
            Fill(g, rb, 12, on ? (hov ? T.AccentHover : T.Accent) : wheel == null ? T.Panel2 : hov ? T.AccentHover : T.Accent);
            Color fg = on || wheel != null ? Color.White : T.Muted;
            if (on) using (var b = new SolidBrush(fg)) g.FillRectangle(b, rb.X + 20, rb.Y + 16, 12, 12);
            else using (var b = new SolidBrush(fg)) g.FillEllipse(b, rb.X + 19, rb.Y + 15, 14, 14);
            TextOnLine(g, on ? "Stop  ·  " + Fmt(recClock.Elapsed.TotalSeconds, true) : "Record", fNav, fg, rb.X + 44, rb.Y + 22, false);
            if (on || wheel != null) OnClick(rb, () => { if (rec == null) StartRecording(); else StopRecording(); });

            // keybinds
            Bind sb = Bind.Parse(set.StartBind), eb = Bind.Parse(set.StopBind);
            string keys = sb.Same(eb) ? sb.Name + " starts and stops" : sb.Name + " starts · " + eb.Name + " stops";
            StrIn(g, keys, fSmall, T.Muted, new RectangleF(x, rb.Bottom + 8, w, 18), StringAlignment.Center, StringAlignment.Near);

            // list
            float ly = rb.Bottom + 38, bottom = L.Bottom - 64;
            using (var pen = new Pen(T.Line)) g.DrawLine(pen, x, ly - 6, x + w, ly - 6);
            listZone = new RectangleF(L.X, ly, L.Width, bottom - ly);
            var items = new List<Recording>();
            if (rec != null) items.Add(rec);
            items.AddRange(recordings);
            float rowH = 50, content = items.Count * (rowH + 4);
            listScroll = Util.Clamp(listScroll, 0, Math.Max(0, content - listZone.Height));
            var clip = g.Clip; g.SetClip(listZone);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var row = new RectangleF(L.X + 10, ly + i * (rowH + 4) - listScroll, L.Width - 20, rowH);
                if (row.Bottom < listZone.Y || row.Y > listZone.Bottom) continue;
                bool sel = it == view;
                if (sel) Fill(g, row, 10, T.Panel2);
                else if (Hover(row) && listZone.Contains(mouse)) Fill(g, row, 10, Alpha(T.Panel2, 120));
                if (sel) Fill(g, new RectangleF(row.X, row.Y + 12, 3, 26), 1.5f, T.Accent);
                string title = it.Started.ToString("ddd d MMM · HH:mm", CultureInfo.InvariantCulture);
                TextOnLine(g, title, fNav, T.Text, row.X + 14, row.Y + 17, false);
                if (it == rec)
                {
                    using (var b = new SolidBrush(DateTime.Now.Millisecond < 600 ? T.Accent : Alpha(T.Accent, 90))) g.FillEllipse(b, row.X + 14, row.Y + 30, 8, 8);
                    TextOnLine(g, "Recording  ·  " + Fmt(it.Duration, true), fSmall, T.Accent, row.X + 28, row.Y + 35, false);
                }
                else
                    TextOnLine(g, Fmt(it.Duration, true) + "  ·  " + it.Range + "°" + (it.File == null ? "  ·  not saved" : ""), fSmall, T.Muted, row.X + 14, row.Y + 35, false);
                var copy = it;
                if (listZone.Contains(row.X + 1, Math.Max(row.Y, listZone.Y) + 1))
                    OnClick(RectangleF.Intersect(row, listZone), () => { view = copy; viewStart = 0; follow = copy == rec; });
            }
            g.Clip = clip;
            if (items.Count == 0)
                StrIn(g, "No recordings yet", fSmall, T.Muted, new RectangleF(x, ly + 10, w, 20), StringAlignment.Center, StringAlignment.Near);

            // actions for the selected recording
            var v = view;
            if (v != null && v != rec)
            {
                float by = L.Bottom - 54, bw = (w - 8) / 2;
                if (v.File == null)
                    Button(g, new RectangleF(x, by, bw, 36), "Save", false, () => { if (v.Save()) Toast("Saved"); else Toast("Saving failed"); });
                else
                    Button(g, new RectangleF(x, by, bw, 36), "Show file", false, () =>
                    {
                        try { Process.Start("explorer.exe", "/select,\"" + v.File + "\""); } catch { }
                    });
                Button(g, new RectangleF(x + bw + 8, by, bw, 36), "Delete", false, () => DeleteRecording(v));
            }
        }

        void DeleteRecording(Recording v)
        {
            string when = v.Started.ToString("d MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture);
            if (MessageBox.Show(this, "Delete the recording from " + when + "?" + (v.File != null ? "\n\nThe file is moved to the Recycle Bin." : ""),
                "TM Control", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            if (v.File != null)
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(v.File,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch { Toast("Could not delete the file"); return; }
            }
            int i = recordings.IndexOf(v);
            recordings.Remove(v);
            view = recordings.Count == 0 ? null : recordings[Math.Min(Math.Max(0, i), recordings.Count - 1)];
            viewStart = 0;
        }

        /// <summary>Visible seconds: the chosen window, or the whole recording when it is shorter (and not live).</summary>
        float EffectiveWindow(Recording r)
        {
            float dur = r != null ? r.Duration : 0;
            float win = set.ViewSeconds <= 0 ? Math.Max(dur, 1) : set.ViewSeconds;
            if (r != null && r != rec && dur < win) win = Math.Max(dur, 0.5f);
            return win;
        }

        // graph navigation: wheel zooms around the cursor, Shift + wheel / horizontal wheel / drag scroll in time
        RectangleF plotRect;              // pedal plot of the last paint (both plots share its x axis)
        bool panning; float panX, panStart;

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var m = mouse;
            float notches = e.Delta / 120f;
            if (page == 6 && listZone.Contains(m)) { listScroll -= notches * 54; Invalidate(); return; }
            if (page != 6 || !graphZone.Contains(m) || view == null) return;
            if ((ModifierKeys & Keys.Shift) != 0) ScrollGraph(-notches * 0.15f);
            else ZoomGraph(notches > 0 ? 0.8f : 1.25f, m.X);
            Invalidate();
        }

        // horizontal wheel (tilt wheel, touchpad swipe): scroll in time
        bool TelemetryWndProc(ref Message m)
        {
            const int WM_MOUSEHWHEEL = 0x020E;
            if (m.Msg != WM_MOUSEHWHEEL || page != 6 || view == null || !graphZone.Contains(mouse)) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            ScrollGraph(delta / 120f * 0.15f);
            Invalidate();
            m.Result = new IntPtr(1);
            return true;
        }

        /// <summary>Moves the view by a fraction of the visible window (positive = later).</summary>
        void ScrollGraph(float frac)
        {
            float dur = view.Duration, win = EffectiveWindow(view);
            viewStart = Util.Clamp(viewStart + frac * win, 0, Math.Max(0, dur - win));
            follow = view == rec && viewStart >= dur - win - 0.05f;
        }

        /// <summary>Zooms by <paramref name="factor"/> (below 1 = in), keeping the time under the cursor in place.</summary>
        void ZoomGraph(float factor, float mouseX)
        {
            float dur = view.Duration, win = EffectiveWindow(view);
            float fx = plotRect.Width > 0 ? Util.Clamp((mouseX - plotRect.X) / plotRect.Width, 0, 1) : 0.5f;
            float tAt = viewStart + fx * win;
            float nw = Util.Clamp(win * factor, 1, Math.Max(1, view == rec ? Math.Max(dur, win) : dur));
            if (Math.Abs(nw - win) < 0.001f) return;
            set.ViewSeconds = nw >= dur && view != rec ? 0 : nw;   // zoomed all the way out = "All"
            set.Save();
            bool wasFollowing = follow && view == rec;
            viewStart = Util.Clamp(tAt - fx * nw, 0, Math.Max(0, dur - nw));
            follow = wasFollowing;
        }

        /// <summary>Mouse down in a graph (not on a control): start dragging the view through time.</summary>
        bool TelemetryMouseDown(PointF p)
        {
            if (page != 6 || view == null || !graphZone.Contains(p)) return false;
            panning = true; panX = p.X; panStart = viewStart;
            return true;
        }

        bool TelemetryMouseMove(PointF p)
        {
            if (!panning) return false;
            if (plotRect.Width > 0)
            {
                float dur = view.Duration, win = EffectiveWindow(view);
                viewStart = Util.Clamp(panStart - (p.X - panX) / plotRect.Width * win, 0, Math.Max(0, dur - win));
                follow = view == rec && viewStart >= dur - win - 0.05f;
            }
            Cursor = Cursors.SizeWE;
            return true;
        }
        // ------------------------------------------------------------ settings page
        /// <summary>Settings: recording keybinds and options on the left, appearance on the right.</summary>
        void PageSettings(Graphics g, RectangleF c)
        {
            float cw = (float)Math.Floor((c.Width - 20) / 2);
            var A = new RectangleF(c.X, c.Y, cw, 58 + 6 * 56 - 6);
            Card(g, A, "TELEMETRY RECORDING", null);
            float x = A.X + 24, w = A.Width - 48, y = A.Y + 58;

            BindRow(g, "Start recording", "start", set.StartBind, x, y, w); y += 56;
            BindRow(g, "Stop recording", "stop", set.StopBind, x, y, w); y += 56;
            ToggleRow(g, "Sound on start and stop", set.Sound, () => { set.Sound = !set.Sound; set.Save(); if (set.Sound) Beep(1175, 90); }, x, y, w); y += 56;
            ToggleRow(g, "Save recordings automatically", set.AutoSave, () => { set.AutoSave = !set.AutoSave; set.Save(); }, x, y, w); y += 56;
            Row(g, "Recordings folder", x, y, w);
            Button(g, new RectangleF(x + w - 120, y - 1, 120, 34), "Open", false, () =>
            {
                try { Process.Start("explorer.exe", "\"" + Recording.Folder + "\""); } catch { }
            });
            y += 56;
            Row(g, "Graph time window", x, y, w, false);
            string[] names = { "10 s", "30 s", "1 min", "5 min", "All" };
            float cx = x + w;
            for (int i = ViewChoices.Length - 1; i >= 0; i--)
            {
                float bw = i == 4 ? 44 : i >= 2 ? 56 : 48;
                cx -= bw; float v = ViewChoices[i];
                Chip(g, new RectangleF(cx, y, bw, 32), names[i], Math.Abs(set.ViewSeconds - v) < 0.01f, () => SetWindow(v));
                cx -= 6;
            }

            var B = new RectangleF(c.X + cw + 20, c.Y, c.Width - cw - 20, 58 + 2 * 56 - 6);
            Card(g, B, "APPEARANCE", null);
            x = B.X + 24; w = B.Width - 48; y = B.Y + 58;
            ToggleRow(g, "Dark mode", set.Dark, ToggleDark, x, y, w); y += 56;
            Row(g, "Accent color", x, y, w, false);
            float sx = x + w - AccentChoices.Length * 34 + 6;
            for (int i = 0; i < AccentChoices.Length; i++)
            {
                int rgb = AccentChoices[i];
                var col = Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
                var sr = new RectangleF(sx + i * 34, y + 2, 28, 28);
                bool sel = set.Accent == rgb;
                if (sel || Hover(sr)) using (var p = new Pen(sel ? T.Text : T.Muted, 2)) g.DrawEllipse(p, sr.X - 3, sr.Y - 3, sr.Width + 6, sr.Height + 6);
                using (var b = new SolidBrush(col)) g.FillEllipse(b, sr);
                OnClick(sr, () => { set.Accent = rgb; T.SetAccent(rgb); set.Save(); });
            }
        }

        // label on the left with a divider below (not under the last row of a card)
        void Row(Graphics g, string label, float x, float y, float w, bool divider = true)
        {
            TextOnLine(g, label, fNav, T.Text, x, y + 16, false);
            if (divider) using (var p = new Pen(T.Line)) g.DrawLine(p, x, y + 44, x + w, y + 44);
        }

        void ToggleRow(Graphics g, string label, bool on, Action click, float x, float y, float w)
        {
            Row(g, label, x, y, w);
            Toggle(g, new RectangleF(x + w - 46, y + 3, 46, 26), on, on ? 1 : 0, click);
        }

        /// <summary>Keybind field: shows the key or button; click it, then press a key, wheel button or D-pad direction (Esc cancels).</summary>
        void BindRow(Graphics g, string label, string which, string value, float x, float y, float w)
        {
            Row(g, label, x, y, w);
            var r = new RectangleF(x + w - 200, y - 1, 200, 34);
            bool cap = capturing == which;
            Fill(g, r, 9, cap ? Alpha(T.Accent, 40) : Hover(r) ? T.Panel2 : Alpha(T.Panel2, 150));
            if (cap) Stroke(g, r, 9, T.Accent, 1.5f);
            StrC(g, cap ? "Press a key or button…" : Bind.Parse(value).Name, cap ? fSmall : fNum, cap ? T.Text : T.Text, r);
            OnClick(r, () =>
            {
                if (capturing == which) { capturing = null; return; }
                capturing = which; capHeld = Bind.Held(wheel);
            });
        }
    }
}
