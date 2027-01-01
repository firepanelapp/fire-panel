// The optional seventh page. Only this program's own choices are saved.
// An activity sample contains a running flag and a UTC time, never a path.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;

namespace PanelApp
{
    sealed class TeamOptions
    {
        public const int Page = Face.Pages;
        public const string FileName = "team.ini";
        public static readonly string[] Programs = { "None", "Claude", "Codex", "Antigravity", "DeepSeek" };
        public static readonly string[] Processes = { "", "claude", "codex", "Antigravity", "DeepSeek Harness" };
        public bool On;
        public readonly int[] App = new int[4];
        public readonly string[] Label = { "", "", "", "" };
        public int Pages { get { return On ? Page + 1 : Page; } }
        public int Accept(int page) { return page >= 0 && page < Pages ? page : 0; }
        public int Turn(int page, int by) { return (Accept(page) + by + Pages) % Pages; }
        public bool Any { get { return On && Array.Exists(App, x => x != 0); } }
        public string Name(int n) { string t = Label[n].Trim(); return t.Length == 0 ? Programs[App[n]] : t; }
        public static string Clean(string s)
        {
            string t = new string((s ?? "").Where(c => !char.IsControl(c) && c != '\u2028' && c != '\u2029').Take(16).ToArray());
            return t.Length > 0 && char.IsHighSurrogate(t[t.Length - 1]) ? t.Substring(0, t.Length - 1) : t;
        }
        // Switched on for the first time: the programs that are on this PC are chosen already.
        public void Fill()
        {
            int n = 0; var look = new TeamTimes(() => false, Environment.GetEnvironmentVariable("USERPROFILE"), Environment.GetEnvironmentVariable("LOCALAPPDATA"));
            for (int i = 1; i < Programs.Length; i++) { bool here = false; try { here = TeamTimes.Open(Processes[i]) == true || look.Newest(i).HasValue; } catch (Exception) { } if (here) App[n++] = i; }
        }
        public string Text()
        {
            var lines = new string[5]; lines[0] = On ? "1" : "0";
            for (int i = 0; i < 4; i++) lines[i + 1] = App[i].ToString() + "|" + Clean(Label[i]);
            return string.Join("\n", lines);
        }
        public TeamOptions Copy() { return Read(Text()); }
        public static TeamOptions Read(string text)
        {
            var a = (text ?? "").Replace("\r", "").Split('\n'); var o = new TeamOptions();
            if (a.Length != 5 || (a[0] != "0" && a[0] != "1")) return o;
            for (int i = 0; i < 4; i++)
            {
                string s = a[i + 1]; if (s.Length < 2 || s[1] != '|' || s[0] < '0' || s[0] > '4') return new TeamOptions();
                o.App[i] = s[0] - '0'; o.Label[i] = Clean(s.Substring(2));
            }
            o.On = a[0] == "1"; return o;
        }
        public static TeamOptions Load(string home)
        {
            if (home != null) try { string f = Path.Combine(home, FileName); if (Stamina.There(f) && new FileInfo(f).Length < 2048) return Read(Look.Take_(f)); } catch (Exception) { }
            return new TeamOptions();
        }
        public void Save(string home) { Look.Put(Path.Combine(home, FileName), Text()); }
    }

    sealed class TeamView
    {
        public readonly TeamOptions Options;
        public readonly bool?[] Running = new bool?[5];
        public readonly DateTime?[] Changed = new DateTime?[5];
        public TeamView(TeamOptions options) { Options = options; }
        public string State(int app, DateTime now)
        {
            if (Running[app] == false) return "CLOSED";
            if (Running[app] != true || !Changed[app].HasValue || Changed[app].Value > now) return "--";
            return (now - Changed[app].Value).TotalSeconds <= 180 ? "WORKING" : "RESTING";
        }
        public string Ago(int app, DateTime now)
        {
            if (!Changed[app].HasValue || Changed[app].Value > now) return "--";
            long s = (long)(now - Changed[app].Value).TotalSeconds;
            return s < 60 ? s + " s ago" : s < 3600 ? s / 60 + " min ago" : s / 3600 + " h ago";
        }
        public string Heading(DateTime now)
        {
            int count = 0, working = 0; bool unknown = false;
            foreach (int app in Options.App) if (app != 0) { count++; string s = State(app, now); if (s == "WORKING") working++; if (s == "--") unknown = true; }
            return count == 0 ? "AI team" : (unknown ? "--" : working.ToString()) + " of " + count + " working";
        }
        public static TeamView Sample(TeamOptions options, Func<string, bool?> running, Func<int, DateTime?> newest, Func<bool> stop)
        {
            var view = new TeamView(options); if (!options.Any) return view; var visited = new bool[5];
            foreach (int app in options.App)
            {
                if (app == 0 || visited[app]) continue; visited[app] = true; if (stop()) break;
                try { view.Running[app] = running(TeamOptions.Processes[app]); } catch (Exception) { }
                if (stop()) break;
                try { view.Changed[app] = newest(app); } catch (Exception) { }
            }
            return view;
        }
        public static TeamView Demo(DateTime now, int count, bool longNames)
        {
            var o = new TeamOptions { On = true }; var v = new TeamView(o);
            for (int i = 0; i < count; i++) { o.App[i] = i + 1; if (longNames) o.Label[i] = "WWWWWWWWWWWWWWWW"; v.Running[i + 1] = i != 3; v.Changed[i + 1] = now.AddSeconds(-new[] { 12, 48, 210, 7200 }[i]); }
            return v;
        }
    }

    // A bounded walk of the selected applications' own session folders. Directory
    // enumeration supplies the timestamps. There is no stream or file reader here.
    sealed class TeamTimes
    {
        public const int Limit = 200;
        readonly Func<bool> stop; readonly string profile, local; readonly Stopwatch clock = Stopwatch.StartNew();
        int left, folders; DateTime? best; public int Listed { get; private set; }
        // Codex writes on into a session file whose time stays at its start (seen on 31 December 2026). So the sizes of the last look are remembered,
        // under a number made from the whole path, because many session files have the same name. A file that has another size than at the last look was written to just now.
        Dictionary<long, long> sizes = new Dictionary<long, long>(), sizesNow = new Dictionary<long, long>(); readonly DateTime?[] grew = new DateTime?[5]; int asked;
        void Size(FileInfo f)
        {
            long key = asked; foreach (char c in f.FullName) key = unchecked(key * 1099511628211L + c);
            long now = f.Length, was; if (sizes.TryGetValue(key, out was) && was != now) grew[asked] = DateTime.UtcNow; sizesNow[key] = now;
        }
        // After all chosen programs were looked at once.
        public void NextLook() { sizes = sizesNow; sizesNow = new Dictionary<long, long>(); }
        public TeamTimes(Func<bool> cancelled, string user, string data) { stop = cancelled; profile = user; local = data; }
        public static bool? Open(string name)
        {
            var processes = Process.GetProcessesByName(name);
            try { return processes.Length != 0; } finally { foreach (var p in processes) p.Dispose(); }
        }
        bool End { get { return left <= 0 || folders <= 0 || stop() || clock.ElapsedMilliseconds > 2500; } }
        static bool Safe(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) == 0; }
        static bool Ignore(string name)
        {
            string s = name.ToLowerInvariant();
            return s == "logs" || s == "log" || s == "cache" || s == "caches" || s == "sentry" || s == "network" || s == "local storage" || s == "cookies" || s == "keys" || s == "settings" || s == "auth" || s == "signin" || s == "plugin-list" || s.StartsWith("settings.") || s.StartsWith("credentials.") || s.StartsWith("auth.") || s.StartsWith("plugin-list.") || s.EndsWith(".log") || s.Contains(".log.") || s.EndsWith(".lock") || s.EndsWith("-wal") || s.EndsWith("-shm");
        }
        DirectoryInfo Root(string root, params string[] parts)
        {
            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root) || root.StartsWith(@"\\") || End) return null;
            try
            {
                var d = new DirectoryInfo(root); if (!d.Exists || !Safe(d)) return null;
                foreach (string part in parts) { if (End) return null; d = new DirectoryInfo(Path.Combine(d.FullName, part)); if (!d.Exists || !Safe(d)) return null; }
                return d;
            }
            catch (Exception) { return null; }
        }
        // Date folders are visited newest first. Other branches use directory times,
        // which are only a search order and never evidence of activity.
        List<DirectoryInfo> Children(DirectoryInfo d, bool dates, string prefix)
        {
            var a = new List<DirectoryInfo>(); if (d == null || End) return a;
            try
            {
                foreach (var child in d.EnumerateDirectories())
                {
                    if (End) break; folders--;
                    if (!Safe(child) || Ignore(child.Name) || !child.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (dates && !child.Name.All(char.IsDigit)) continue;
                    a.Add(child);
                }
                a.Sort(delegate (DirectoryInfo x, DirectoryInfo y) { return dates ? string.CompareOrdinal(y.Name, x.Name) : y.LastWriteTimeUtc.CompareTo(x.LastWriteTimeUtc); });
            }
            catch (Exception) { }
            return a;
        }
        void Files(DirectoryInfo d, string suffix, int ceiling)
        {
            if (d == null || End) return;
            try
            {
                using (var it = d.EnumerateFiles(suffix == "" ? "*" : "*" + suffix).GetEnumerator())
                {
                    while (!End && ceiling-- > 0 && it.MoveNext())
                    {
                        left--; Listed++; var f = it.Current;
                        if (!Safe(f) || Ignore(f.Name) || !f.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        Size(f); DateTime t = f.LastWriteTimeUtc; if (t.Year > 1601 && (!best.HasValue || t > best.Value)) best = t;
                    }
                }
            }
            catch (Exception) { }
        }
        void Walk(DirectoryInfo d, int levels, string suffix, bool dates, int reserve)
        {
            if (d == null || End || left <= reserve) return;
            if (levels == 0) { Files(d, suffix, left - reserve); return; }
            foreach (var child in Children(d, dates, "")) { if (End || left <= reserve) break; Walk(child, levels - 1, suffix, dates, reserve); }
        }
        void Desktop(DirectoryInfo d, int depth)
        {
            if (d == null || End) return; Files(d, "", Math.Min(32, left)); if (depth == 0) return;
            foreach (var child in Children(d, false, "")) { if (End) break; Desktop(child, depth - 1); }
        }
        public DateTime? Newest(int app)
        {
            asked = app; best = null; left = Limit; folders = 256; Listed = 0; clock.Restart();
            if (app == 1)
            {
                Walk(Root(profile, ".claude", "projects"), 1, ".jsonl", false, 60);
                Files(Root(profile, ".claude", "sessions"), ".json", 20);
                foreach (var id in Children(Root(local, "Claude-Data"), false, "claude_")) { if (End) break; Desktop(Root(id.FullName, "claude-code-sessions"), 4); }
            }
            else if (app == 2) Walk(Root(profile, ".codex", "sessions"), 3, ".jsonl", true, 0);
            else if (app == 3)
            {
                Files(Root(profile, ".gemini", "antigravity", "conversations"), ".db", 140);
                Walk(Root(profile, ".gemini", "antigravity", "brain"), 1, "", false, 0);
            }
            else if (app == 4) Walk(Root(profile, ".dsh", "sessions"), 2, ".zstd", false, 0);
            return grew[app].HasValue && (!best.HasValue || grew[app].Value > best.Value) ? grew[app] : best;
        }
    }

    // A single worker per running display program. The new sample is published
    // in one step. An old sample cannot come back after Apply or after shutdown.
    static class TeamFeed
    {
        static readonly object gate = new object(); static bool started;
        static volatile TeamView view = new TeamView(new TeamOptions());
        public static TeamView View { get { return view; } }
        public static bool On { get { return view.Options.On; } }
        public static void Load(string home) { Use(TeamOptions.Load(home)); }
        public static void Stop() { Use(new TeamOptions()); }
        public static void Use(TeamOptions options)
        {
            lock (gate)
            {
                if (view.Options.Text() == options.Text()) return;
                view = new TeamView(options.Copy()); System.Threading.Monitor.PulseAll(gate);
                if (started || !view.Options.Any) return;
                var worker = new Thread(Watch) { Name = "AI team", IsBackground = true, Priority = ThreadPriority.BelowNormal };
                started = true; try { worker.Start(); } catch (Exception) { started = false; }
            }
        }
        static void Watch()
        {
            TeamTimes files = null; TeamOptions filesFor = null;
            for (;;)
            {
                TeamOptions o;
                lock (gate) { o = view.Options; if (!o.Any) { started = false; return; } }
                var elapsed = Stopwatch.StartNew(); Func<bool> stop = () => view.Options != o;
                try
                {
                    if (filesFor != o) { filesFor = o; files = new TeamTimes(stop, Environment.GetEnvironmentVariable("USERPROFILE"), Environment.GetEnvironmentVariable("LOCALAPPDATA")); }
                    var next = TeamView.Sample(o, TeamTimes.Open, files.Newest, stop); files.NextLook();
                    lock (gate) { if (!stop()) view = next; }
                }
                catch (Exception) { }
                lock (gate) { if (!stop()) System.Threading.Monitor.Wait(gate, (int)Math.Max(100, 10000 - elapsed.ElapsedMilliseconds)); }
            }
        }
    }

    public sealed partial class Face
    {
        // This page has its own fixed cards. It never borrows one of the six
        // editable layouts or their masks, backgrounds, borders or sparks.
        sealed class Hearth
        {
            public Rectangle Box; public int Slot; public string State;
            public int[] Card;
        }
        readonly List<Hearth> hearths = new List<Hearth>();
        bool[] campMask, campGlass; ushort[] campGround; int[] campPalette, campHeat;
        internal bool CampDark;
        internal TeamView CampPreview;
        internal DateTime? CampClock;
        internal bool CampFits = true;
        bool[] CampMask { get { return campMask ?? (campMask = new bool[W * H]); } }
        void TeamLine(string text, Rectangle box, int size, Color ink, bool quiet)
        {
            int p = Math.Max(1, Math.Min(size, (int)(box.Height / 1.08f))); Font f;
            for (;;) { f = quiet ? Thin(p) : Bold(p); if (p <= 1 || WidthOf(text, f) <= box.Width - 4) break; p--; }
            float x = box.Left + box.Width / 2f, y = box.Top + box.Height / 2f - p * 0.055f;
            int n = Placed == null ? 0 : Placed.Count; T(text, f, ink, x, y, mid);
            if (Placed != null && Placed.Count > n) { var r = Placed[n]; CampFits &= r.Left >= box.Left && r.Right <= box.Right && r.Top >= box.Top && r.Bottom <= box.Bottom && p >= 8; }
        }
        static Rectangle TeamBox(int w, int h, int count, int index)
        {
            bool tall = h > w; int start = tall ? 48 : 44;
            int rows = tall ? count : Math.Min(2, count);
            int row = tall || count < 3 ? index : count == 3 ? (index == 0 ? 0 : 1) : index / 2;
            int cols = !tall && (count == 4 || count == 3 && row == 1) ? 2 : 1;
            int col = cols == 1 ? 0 : count == 3 ? index - 1 : index % 2;
            int x = 4 + col * (w - 4) / cols, y = start + row * (h - start) / rows;
            return Rectangle.FromLTRB(x, y, (col + 1) * (w - 4) / cols, start + (row + 1) * (h - start) / rows - 4);
        }
        void TeamCard(Rectangle b, string name, string state, string when, int slot)
        {
            using (var shape = Round(new Rectangle(b.X, b.Y, b.Width - 1, b.Height - 1), 11))
            using (var fill = new LinearGradientBrush(b, Color.FromArgb(27, 18, 15), Color.FromArgb(11, 9, 10), 90f))
            using (var line = new Pen(state == "WORKING" ? Color.FromArgb(179, 89, 28) : Color.FromArgb(83, 58, 44), 1.3f)) { g.FillPath(fill, shape); g.DrawPath(line, shape); }
            Rectangle flame, title, word, age;
            int w = b.Width, h = b.Height, x = b.X, y = b.Y;
            if (h > w && h >= 300)
            {
                int fireH = Math.Min(h * 53 / 100, w - 24), fw = Math.Min(w - 24, fireH);
                flame = new Rectangle(x + (w - fw) / 2, y + 10, fw, fireH);
                int a = flame.Bottom + 5, room = b.Bottom - a - 10;
                title = new Rectangle(x + 10, a, w - 20, room * 43 / 100);
                word = new Rectangle(x + 10, title.Bottom, w - 20, room * 32 / 100);
                age = Rectangle.FromLTRB(x + 10, word.Bottom, b.Right - 10, b.Bottom - 10);
            }
            else if (w < 300 && h >= 122)
            {
                int th = Math.Min(48, h * 29 / 100), fh = h - th - 16, fw = Math.Min(w * 34 / 100, fh);
                title = new Rectangle(x + 8, y + 3, w - 16, th);
                flame = new Rectangle(x + 8, y + th + 5, fw, fh);
                int a = flame.Right + 5, room = b.Right - a - 7;
                word = new Rectangle(a, flame.Top + fh / 10, room, fh * 43 / 100);
                age = new Rectangle(a, word.Bottom + 1, room, fh * 34 / 100);
            }
            else
            {
                int fw = Math.Min(w * 34 / 100, Math.Min(h - 16, Math.Max(68, w * 29 / 100)));
                int fh = Math.Min(h - 16, fw * 14 / 10);
                flame = new Rectangle(x + 9, y + (h - fh) / 2, fw, fh);
                int a = flame.Right + 7, room = b.Right - a - 9, block = Math.Min(h - 10, Math.Max(100, room * 3 / 4)), top = y + (h - block) / 2;
                title = new Rectangle(a, top, room, block * 42 / 100);
                word = new Rectangle(a, title.Bottom, room, block * 32 / 100);
                age = Rectangle.FromLTRB(a, word.Bottom, b.Right - 9, top + block);
            }
            if (Placed != null) CampFits &= b.Contains(flame) && b.Contains(title) && b.Contains(word) && b.Contains(age) && !flame.IntersectsWith(title) && !flame.IntersectsWith(word) && !flame.IntersectsWith(age) && !word.IntersectsWith(age) && !title.IntersectsWith(word);
            TeamLine(name, title, 60, Color.FromArgb(255, 248, 232), false);
            TeamLine(state, word, 42, state == "WORKING" ? Color.FromArgb(255, 172, 70) : state == "RESTING" ? Color.FromArgb(237, 140, 85) : Color.FromArgb(182, 179, 179), false);
            TeamLine(when, age, 30, Color.FromArgb(220, 203, 185), true);
            var r = pw == 0 ? flame : Rectangle.FromLTRB((int)Math.Round(flame.Left * big), (int)Math.Round(flame.Top * big), (int)Math.Round(flame.Right * big), (int)Math.Round(flame.Bottom * big));
            r.Intersect(new Rectangle(0, 0, canvas.Width, canvas.Height)); if (r.Width < 1 || r.Height < 1) return;
            hearths.Add(new Hearth { Box = r, Slot = slot, State = state });
            if (pw == 0) for (int j = r.Top; j < r.Bottom; j++) for (int i = r.Left; i < r.Right; i++) campMask[At(i, j, turn)] = true;
        }
        void TeamPicture(ushort[] panel, int[] screen)
        {
            marks = null; hearths.Clear(); CampFits = true;
            if (pw == 0) Array.Clear(CampMask, 0, W * H);
            g.ResetTransform(); if (pw > 0) g.ScaleTransform(big, big); g.CompositingMode = CompositingMode.SourceOver; g.Clear(Color.Black);
            var v = CampPreview ?? TeamFeed.View; DateTime now = CampClock ?? DateTime.UtcNow;
            if (!CampDark && v.Options.On)
            {
                var slots = new List<int>(); for (int i = 0; i < 4; i++) if (v.Options.App[i] != 0) slots.Add(i);
                TeamLine(v.Heading(now), new Rectangle(4, 2, cw - 8, ch > cw ? 42 : 38), 32, Color.FromArgb(255, 190, 105), false);
                if (slots.Count == 0) { TeamLine("Choose your AI programs", new Rectangle(8, ch / 2 - 36, cw - 16, 38), 28, Color.White, false); TeamLine("Settings, Style, AI team", new Rectangle(8, ch / 2 + 8, cw - 16, 32), 22, Color.FromArgb(255, 190, 105), true); }
                for (int i = 0; i < slots.Count; i++) { int slot = slots[i], app = v.Options.App[slot]; TeamCard(TeamBox(cw, ch, slots.Count, i), v.Options.Name(slot), v.State(app, now), v.Ago(app, now), slot); }
            }
            g.Flush();
            if (screen != null) Take(canvas, screen);
            else
            {
                var pixels = Pixels(canvas);
                for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int c = pixels[y * cw + x]; panel[At(x, y, turn)] = Rgb565(light == 100 ? c : ((c >> 16 & 255) * light / 100 << 16) | ((c >> 8 & 255) * light / 100 << 8) | (c & 255) * light / 100); }
            }
            if (screen == null) foreach (var a in hearths) SaveCampCard(a, panel, null);
        }

        // Keep the original card under every fire. The monitor applies its
        // brightness after Sheet, so capture that card at its first paint.
        readonly int[][] campCards = new int[4][];
        void SaveCampCard(Hearth a, ushort[] panel, int[] screen)
        {
            Rectangle r = a.Box;
            int length = r.Width * r.Height;
            int[] card = campCards[a.Slot];
            if (card == null || card.Length != length) campCards[a.Slot] = card = new int[length];
            a.Card = card;
            for (int y = 0; y < r.Height; y++)
            {
                int row = y * r.Width;
                if (screen != null) Array.Copy(screen, (r.Y + y) * pw + r.X, card, row, r.Width);
                else for (int x = 0; x < r.Width; x++)
                {
                    int c = panel[At(r.X + x, r.Y + y, turn)];
                    card[row + x] = ((c & 0xf800) << 8) | ((c & 0x07e0) << 5) | ((c & 31) << 3);
                }
            }
        }

        // A small working picture keeps the cost of sampling the real fire
        // independent of the monitor resolution.
        const int CoalW = 96, CoalH = 104;
        static double SmoothEdge(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }
        static double FlameTime(double seconds, int slot) { return Math.Max(0, seconds) * (0.89 + slot * 0.073) + 0.61 + 2.417 * slot; }
        internal void Campfires(FireLoop loop, double seconds, ushort[] panel, int[] screen)
        {
            if (hearths.Count == 0) return;
            Func<double, int, int, int> sample = loop == null ? null : new Func<double, int, int, int>(loop.One);
            PaintHearths(sample, seconds, panel, screen);
        }
        struct CampWood
        {
            public int Cold, Brown, Cover, CoalA, CoalB;
        }
        struct CampRow
        {
            public double Width, Rise;
            public int Fade, Core, Reach, Depth;
        }
        sealed class CampArt
        {
            public int[] X, Y;
            public CampWood[] Wood;
            public double Root;
        }
        readonly Dictionary<Size, CampArt> campArt = new Dictionary<Size, CampArt>();
        CampRow[] campRows;
        int[] campEdge, campCore, campEmber;

        static int CampMix(int a, int b, int n)
        {
            unchecked
            {
                int m = 256 - n;
                return ((((a & 0xff00ff) * m + (b & 0xff00ff) * n) >> 8) & 0xff00ff)
                    | ((((a & 0x00ff00) * m + (b & 0x00ff00) * n) >> 8) & 0x00ff00);
            }
        }
        static int CampAdd(int a, int b)
        {
            if (b == 0) return a;
            int red = Math.Min(255, ((a >> 16) & 255) + ((b >> 16) & 255));
            int green = Math.Min(255, ((a >> 8) & 255) + ((b >> 8) & 255));
            int blue = Math.Min(255, (a & 255) + (b & 255));
            return (a & unchecked((int)0xff000000)) | (red << 16) | (green << 8) | blue;
        }
        void PrepareCampLight()
        {
            double brightness = look.Num("flame_light") * light / 10000.0;
            // The measured orange-to-gold fire colours, independent of custom page colours.
            campPalette = FireLoop.Smooth(null, brightness);
            campHeat = new int[CoalW * CoalH];
            campRows = new CampRow[257]; campEdge = new int[257]; campCore = new int[257];
            campEmber = new int[256];
            for (int i = 0; i <= 256; i++)
            {
                double t = i / 256.0;
                // Rounded shoulders, a full heart and a long feathered tip.
                campRows[i] = new CampRow {
                    Width = (0.73 + 0.27 * SmoothEdge(t / 0.19)) * (1 - 0.91 * t * (0.58 + 0.42 * t)),
                    Rise = SmoothEdge(t / 0.72),
                    Fade = (int)(256 * SmoothEdge(t / 0.105) * SmoothEdge((1 - t) / 0.135)),
                    Core = (int)(535 - 235 * t), Reach = (int)(51 - 24 * t),
                    Depth = (int)(4 + 79 * t + 0.5)
                };
                campEdge[i] = (int)(256 * SmoothEdge((1 - t) / 0.48));
                campCore[i] = (int)(256 * SmoothEdge(1 - t / 0.73));
            }
            for (int i = 0; i < 256; i++)
            {
                double t = i / 255.0;
                int red = (int)(brightness * Math.Min(255, 355 * t));
                int green = (int)(brightness * (12 * t + 139 * t * t * t));
                int blue = (int)(brightness * 19 * t * t * t * t);
                campEmber[i] = (red << 16) | (green << 8) | blue;
            }
        }
        static double CampSpot(double x, double y)
        {
            return SmoothEdge(1 - x * x - y * y);
        }
        // Each log has a rounded cut end, a lighter upper face, a split in
        // the bark and a broken seam of embers along its underside.
        void CampLog(ref CampWood wood, double x, double up, bool front)
        {
            double u = front ? x : -x;
            double centre = (front ? 0.158 : 0.164) + u * (front ? 0.292 : 0.277);
            double v = (up - centre) / (front ? 0.054 : 0.050);
            double end = Math.Max(0, (Math.Abs(u) - 0.302) / 0.043);
            double distance = Math.Sqrt(end * end + v * v);
            if (distance > 1.19) return;
            double cover = SmoothEdge((1.17 - distance) / 0.32);
            int alpha = (int)(256 * cover + 0.5);
            if (alpha == 0) return;
            double cut = Math.Sqrt(Math.Pow((u + 0.300) / 0.041, 2) + v * v);
            double top = SmoothEdge((v + 0.76) / 1.55);
            double split = CampSpot((u + 0.025) / 0.255, (v - 0.18 - 0.10 * Math.Sin(19 * u)) / 0.16);
            double shade = 42 + 48 * top + 21 * Math.Max(0, 1 - v * v) - 32 * split;
            shade += 17 * CampSpot(u / 0.32, (v - 0.72) / 0.22);
            if (cut < 1.08)
            {
                double face = 120 - 40 * cut - 29 * Math.Exp(-85 * (cut - 0.64) * (cut - 0.64));
                shade += (face - shade) * SmoothEdge((1.08 - cut) / 0.22);
            }
            int value = (int)(shade * (front ? 1.0 : 0.76) * light / 100.0);
            int cold = (value << 16) | (value * 89 / 100 << 8) | value * 76 / 100;
            int brown = (value * 67 / 100 << 16) | (value * 34 / 100 << 8) | value * 15 / 100;
            wood.Cold = CampMix(wood.Cold, cold, alpha);
            wood.Brown = CampMix(wood.Brown, brown, alpha);
            wood.Cover += ((256 - wood.Cover) * alpha) >> 8;
            double seam = SmoothEdge(1 - Math.Abs(v + 0.69) / 0.47) * SmoothEdge((0.318 - Math.Abs(u)) / 0.085);
            double patches = 0.44 + 0.28 * Math.Sin(37 * u + (front ? 1.3 : 3.7)) + 0.22 * Math.Sin(69 * u + 2.1);
            double spots = CampSpot((u + 0.219) / 0.066, (v + 0.38) / 0.54)
                + CampSpot((u + 0.078) / 0.042, (v + 0.54) / 0.43)
                + CampSpot((u - 0.074) / 0.061, (v + 0.31) / 0.53)
                + CampSpot((u - 0.207) / 0.050, (v + 0.55) / 0.41);
            double heat = Math.Min(1, seam * (0.42 + 0.58 * patches) + spots * 0.96);
            double group = 0.5 + 0.5 * Math.Sin(23 * u + (front ? 0.4 : 3.2));
            wood.CoalA = (int)(wood.CoalA * (1 - cover) + 255 * cover * heat * group);
            wood.CoalB = (int)(wood.CoalB * (1 - cover) + 255 * cover * heat * (1 - group));
        }
        static int[] CampScale(int count, int source)
        {
            int[] map = new int[count];
            for (int i = 0; i < count; i++) map[i] = i * (source - 1) * 256 / Math.Max(1, count - 1);
            return map;
        }
        CampArt PrepareCampArt(Size size)
        {
            CampArt art;
            if (campArt.TryGetValue(size, out art)) return art;
            double aspect = Math.Min(1.0, (double)size.Width / size.Height);
            art = new CampArt { X = CampScale(size.Width, CoalW), Y = CampScale(size.Height, CoalH),
                Wood = new CampWood[CoalW * CoalH], Root = 0.086 * aspect };
            for (int y = 0; y < CoalH; y++)
            {
                double up = (1.0 - (double)y / (CoalH - 1)) / aspect;
                if (up > 0.34) continue;
                for (int x = 0; x < CoalW; x++)
                {
                    double across = (double)x / (CoalW - 1) - 0.5;
                    int p = y * CoalW + x;
                    CampLog(ref art.Wood[p], across, up, false);
                    CampLog(ref art.Wood[p], across, up, true);
                }
            }
            campArt.Add(size, art);
            return art;
        }

        // Three different stretches of the loop share one time and one bed.
        // The two shorter tongues separate as they rise. The centre stays fed
        // even when the sampled stretch of the wide fire passes through a gap.
        void CampPlume(Func<double, int, int, int> sample, double time, int origin,
            double root, double tip, double width, double lean, double phase, bool main)
        {
            double height = tip - root;
            double beat = 4.1 * time + phase;
            int bottom = Math.Min(CoalH - 1, (int)((1 - root) * (CoalH - 1)));
            int top = Math.Max(1, (int)((1 - tip) * (CoalH - 1)));
            for (int y = bottom; y >= top; y--)
            {
                double t = (1 - (double)y / (CoalH - 1) - root) / height;
                if (t <= 0 || t >= 1) continue;
                CampRow row = campRows[(int)(t * 256 + 0.5)];
                if (row.Fade == 0) continue;
                double wave = Math.Sin(beat - 7.4 * t) + 0.42 * Math.Sin(1.83 * beat - 13.1 * t);
                double sway = t * wave * (main ? 0.058 : 0.044);
                double centre = (CoalW - 1) * (0.5 + lean * (0.30 + 0.70 * row.Rise) + sway);
                double radius = width * (CoalW - 1) * row.Width * (1 + 0.075 * wave);
                double step = 256.0 / radius;
                int left = Math.Max(1, (int)Math.Ceiling(centre - radius));
                int right = Math.Min(CoalW - 2, (int)Math.Floor(centre + radius));
                int sy = FireLoop.H - 1 - (main ? row.Depth : row.Depth * 3 / 4);
                int core = main ? row.Core : row.Core * 68 / 100;
                int reach = main ? row.Reach : row.Reach * 3 / 4;
                int p = y * CoalW + left;
                double q = (left - centre) * step;
                for (int x = left; x <= right; x++, p++, q += step)
                {
                    int dx = (int)q, d = Math.Min(256, Math.Abs(dx));
                    int edge = campEdge[d];
                    if (edge == 0) continue;
                    int sx = origin + ((dx * reach) >> 8);
                    int texture = sample == null ? 72 : sample(time, sx, sy);
                    int z = (core * campCore[d] + texture * 3 * edge) >> 8;
                    z = (z * row.Fade) >> 8;
                    int old = campHeat[p];
                    campHeat[p] = Math.Min(1023, Math.Max(old, z) + (Math.Min(old, z) >> 2));
                }
            }
        }
        void CampPicture(CampArt art, Hearth a, Func<double, int, int, int> sample, double time)
        {
            bool hot = a.State == "WORKING", warm = a.State == "RESTING";
            Array.Clear(campHeat, 0, campHeat.Length);
            if (hot)
            {
                int origin = 62 + 31 * a.Slot;
                double height = 0.794 + 0.139 * Math.Sin(2.32 * time + 0.7) + 0.052 * Math.Sin(5.13 * time);
                double left = Math.Min(height - 0.054, 0.485 + 0.104 * Math.Sin(3.29 * time + 2.3));
                double right = Math.Min(height - 0.068, 0.512 + 0.122 * Math.Sin(2.87 * time + 4.8));
                double drift = 0.042 * Math.Sin(2.85 * time);
                CampPlume(sample, time, origin, art.Root, left, 0.224, -0.177 + drift, 1.8, false);
                CampPlume(sample, time, origin + 126, art.Root, right, 0.213, 0.171 + drift, 4.6, false);
                CampPlume(sample, time, origin + 252, art.Root, height, 0.337, drift, 0.2, true);
            }
            int pulseA = hot ? 244 : (int)(197 + 51 * Math.Sin(1.29 * time + 0.3));
            int pulseB = hot ? 224 : (int)(192 + 58 * Math.Sin(0.97 * time + 3.6));
            for (int i = 0; i < campHeat.Length; i++)
            {
                CampWood wood = art.Wood[i];
                if (!hot && !warm) { campHeat[i] = wood.Cold; continue; }
                int c = hot ? campPalette[campHeat[i]] : 0;
                if (wood.Cover != 0)
                {
                    c = CampAdd(CampMix(c, 0, wood.Cover), wood.Brown);
                    int coal = Math.Min(255, (wood.CoalA * pulseA + wood.CoalB * pulseB) >> 8);
                    c = CampAdd(c, campEmber[coal]);
                }
                campHeat[i] = c;
            }
        }
        internal void PaintHearths(Func<double, int, int, int> sample, double seconds, ushort[] panel, int[] screen)
        {
            if (hearths.Count == 0) return;
            if (campPalette == null) PrepareCampLight();
            foreach (var a in hearths)
            {
                Rectangle r = a.Box;
                if (a.Card == null) SaveCampCard(a, panel, screen);
                CampArt art = PrepareCampArt(r.Size);
                if (!CampDark) CampPicture(art, a, sample, FlameTime(seconds, a.Slot));
                for (int y = 0; y < r.Height; y++)
                {
                    int fy = art.Y[y], j = Math.Min(CoalH - 2, fy >> 8), v = fy - (j << 8);
                    int row = j * CoalW, cardRow = y * r.Width, monitorRow = (r.Y + y) * pw + r.X;
                    for (int x = 0; x < r.Width; x++)
                    {
                        int fx = art.X[x], i = Math.Min(CoalW - 2, fx >> 8), u = fx - (i << 8), p = row + i;
                        int c = 0;
                        if (!CampDark)
                        {
                            int upper = CampMix(campHeat[p], campHeat[p + 1], u);
                            int lower = CampMix(campHeat[p + CoalW], campHeat[p + CoalW + 1], u);
                            c = CampAdd(a.Card[cardRow + x], CampMix(upper, lower, v));
                        }
                        if (screen != null) screen[monitorRow + x] = c;
                        else
                        {
                            int at = At(r.X + x, r.Y + y, turn);
                            if (CampMask[at]) panel[at] = Rgb565(c);
                        }
                    }
                }
            }
        }
    }

    static class TeamChecks
    {
        public static void States(Action<bool, string> check)
        {
            DateTime now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc); var o = new TeamOptions(); int processes = 0, times = 0;
            for (int i = 0; i < 4; i++) o.App[i] = i + 1;
            Func<string, bool?> runs = name => { processes++; return name != "DeepSeek Harness"; };
            Func<int, DateTime?> stamp = app => { times++; return now.AddSeconds(-new[] { 0, 12, 180, 181, 7200 }[app]); };
            Func<bool> keep = () => false;
            TeamView.Sample(o, runs, stamp, keep);
            check(processes == 0 && times == 0 && o.Pages == 6 && o.Turn(5, 1) == 0 && o.Turn(0, -1) == 5 && o.Accept(6) == 0, "off means six pages and no program or file checks");
            o.On = true; var v = TeamView.Sample(o, runs, stamp, keep);
            check(processes == 4 && times == 4 && v.State(1, now) == "WORKING" && v.Heading(now) == "2 of 4 working" && v.Ago(1, now) == "12 s ago", "two of four are working and a recent change shows seconds");
            check(v.State(2, now) == "WORKING" && v.State(2, now.AddTicks(1)) == "RESTING", "exactly 180 seconds still counts, one tick later it rests");
            check(v.State(3, now) == "RESTING" && v.Ago(3, now) == "3 min ago", "an older change with the program open means resting");
            check(v.State(4, now) == "CLOSED" && v.Ago(4, now) == "2 h ago", "a closed program shows the last change in hours");
            v.Changed[4] = now; check(v.State(4, now) == "CLOSED", "even a fresh change cannot make a closed program work");
            v.Changed[1] = null; v.Changed[2] = now.AddSeconds(1); v.Running[3] = null;
            check(v.State(1, now) == "--" && v.Ago(1, now) == "--" && v.State(2, now) == "--" && v.Ago(2, now) == "--" && v.State(3, now) == "--" && v.Heading(now) == "-- of 4 working", "missing, future and uncertain readings are unknown");
            o.App[1] = 1; o.App[2] = o.App[3] = 0; processes = times = 0; TeamView.Sample(o, runs, stamp, keep);
            check(processes == 1 && times == 1 && o.Pages == 7 && o.Turn(5, 1) == 6 && o.Turn(6, 1) == 0, "two places for Claude need just one check and the extra page follows This PC");
            string home = Path.Combine(Path.GetTempPath(), "firepanel-team-" + Guid.NewGuid().ToString("N"));
            bool missing = false, locked = false, bounded = false, grown = false;
            try
            {
                var scan = new TeamTimes(keep, home, home); missing = scan.Newest(2) == null;
                string d = Path.Combine(home, ".codex", "sessions", "2026", "12", "31"); Directory.CreateDirectory(d);
                string file = Path.Combine(d, "sample.jsonl"); File.WriteAllText(file, "pretend"); File.SetLastWriteTimeUtc(file, now);
                using (var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) locked = scan.Newest(2) == now && held.Position == 0;
                string twin = Path.Combine(home, ".codex", "sessions", "2026", "12", "30"); Directory.CreateDirectory(twin); File.WriteAllText(Path.Combine(twin, "sample.jsonl"), "another size"); File.SetLastWriteTimeUtc(Path.Combine(twin, "sample.jsonl"), now.AddDays(-1));
                scan.NextLook(); scan.Newest(2); scan.NextLook(); bool same = scan.Newest(2) == now; scan.NextLook(); File.AppendAllText(file, " and more"); File.SetLastWriteTimeUtc(file, now); var late = scan.Newest(2); scan.NextLook();
                grown = same && late.HasValue && Math.Abs((DateTime.UtcNow - late.Value).TotalSeconds) < 30 && scan.Newest(2) == late; scan.NextLook();
                for (int i = 0; i < TeamTimes.Limit + 5; i++) File.WriteAllText(Path.Combine(d, i + ".jsonl"), "");
                scan.Newest(2); bounded = scan.Listed > 0 && scan.Listed <= TeamTimes.Limit;
            }
            catch (Exception) { }
            finally { try { if (Directory.Exists(home)) Directory.Delete(home, true); } catch (Exception) { } }
            check(missing && locked, "a missing folder has no time and the time of a file held against opening is still found");
            check(grown, "a file that grows counts as work, also when its time stands still");
            check(bounded, "even a large session folder stops at the file limit");
        }
        public static void Drawing(Action<bool, string> check)
        {
            DateTime now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc); bool fit = true, bigFit = true, safe = true, different = true;
            for (int count = 1; count <= 4; count++)
            {
                var v = TeamView.Demo(now, count, true); for (int i = 1; i <= count; i++) { v.Running[i] = true; v.Changed[i] = now.AddSeconds(-12); }
                for (int turn = 0; turn < 4; turn++)
                {
                    var l = new Look(); l.Put("turn", turn);
                    using (var f = new Face(l))
                    {
                        f.CampPreview = v; f.CampClock = now; f.Placed = new List<RectangleF>(); var p = new ushort[Face.W * Face.H]; f.Draw(Reading.Demo(), TeamOptions.Page, p);
                        fit &= f.CampFits && f.Placed.Count == 1 + count * 3 && Inside(f.Placed, l.W, l.H);
                        var before = (ushort[])p.Clone(); var phases = new HashSet<int>();
                        f.PaintHearths((t, x, y) => { phases.Add((int)(t * 1000)); return 190; }, 2, p, null);
                        var mask = f.FireArea(TeamOptions.Page); int lit = 0; for (int i = 0; i < p.Length; i++) { if (!mask[i] && p[i] != before[i]) safe = false; if (mask[i] && p[i] != 0) lit++; }
                        safe &= lit > 100; different &= phases.Count == count;
                        f.CampDark = true; f.Draw(Reading.Demo(), TeamOptions.Page, p); f.Campfires(null, 1, p, null); safe &= Array.TrueForAll(p, x => x == 0);
                    }
                }
                foreach (var size in new[] { new Size(1280, 720), new Size(600, 1024), new Size(720, 720) }) using (var f = new Face(new Look(), 100, size.Width, size.Height))
                {
                    f.CampPreview = v; f.CampClock = now; f.Placed = new List<RectangleF>(); var p = new int[size.Width * size.Height]; f.Sheet(Reading.Demo(), TeamOptions.Page, p); f.Campfires(null, 1, null, p); var units = Face.Units(size.Width, size.Height);
                    bigFit &= f.CampFits && f.Placed.Count == 1 + 3 * count && Inside(f.Placed, units.Width, units.Height);
                }
            }
            check(fit, "one to four names of sixteen wide letters, states and times fit in all four panel turns");
            check(bigFit, "the team fits wide, upright and square monitors at their own resolution");
            check(safe && different, "each fire has its own time, leaves the words alone and goes black with the USB screen");
        }
        static bool Inside(List<RectangleF> lines, int w, int h)
        {
            for (int i = 0; i < lines.Count; i++) { var a = lines[i]; if (a.Left < 0 || a.Top < 0 || a.Right > w || a.Bottom > h) return false; for (int j = 0; j < i; j++) if (a.IntersectsWith(lines[j])) return false; } return true;
        }
    }
}
