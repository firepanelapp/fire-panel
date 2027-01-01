// Fire Panel on any screen Windows knows: it fills a monitor or an extra display, or runs in a window. It is its own small program ("Fire Panel Remote.exe" --wall),
// so nothing it does can disturb the USB screen. It never lies over a game: when something else fills the same monitor it stops drawing and stays behind it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PanelApp
{
    public sealed class Display { public string Id, Name, Gdi; public Rectangle Area; public bool Main; public override string ToString() { return Name + ", " + Area.Width + " x " + Area.Height; } }
    public static class Displays
    {
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);
        static byte[] Ask(int type, int size, byte[] paths, int at) { var b = new byte[size]; BitConverter.GetBytes(type).CopyTo(b, 0); BitConverter.GetBytes(size).CopyTo(b, 4); Array.Copy(paths, at, b, 8, 12); return DisplayConfigGetDeviceInfo(b) == 0 ? b : null; }
        static string Text(byte[] b, int at, int bytes) { string s = Encoding.Unicode.GetString(b, at, bytes); int z = s.IndexOf('\0'); return z < 0 ? s : s.Substring(0, z); }
        public static List<Display> Pretend;      // for tests: other screens than this PC has
        public static List<Display> All()
        {
            if (Pretend != null) return Pretend.ToList(); var l = new List<Display>(); int n = 0; foreach (var s in Screen.AllScreens) l.Add(new Display { Gdi = s.DeviceName, Id = s.DeviceName, Name = "Monitor " + ++n, Area = s.Bounds, Main = s.Primary });
            try
            {
                uint np, nm; if (GetDisplayConfigBufferSizes(2, out np, out nm) != 0 || np > 100 || nm > 400) return l; var p = new byte[np * 72]; var m = new byte[nm * 64]; if (QueryDisplayConfig(2, ref np, p, ref nm, m, IntPtr.Zero) != 0) return l;
                for (int i = 0; i < np; i++) { var a = Ask(1, 84, p, i * 72); var b = Ask(2, 420, p, i * 72 + 20); if (a == null || b == null) continue; var d = l.FirstOrDefault(x => x.Gdi == Text(a, 20, 64)); if (d == null) continue; string name = Text(b, 36, 128).Trim(), id = Text(b, 164, 256); if (name != "") d.Name = name; if (id != "") d.Id = id; }
            }
            catch (Exception) { }
            foreach (var g in l.GroupBy(x => x.Name).Where(x => x.Count() > 1)) { int k = 0; foreach (var d in g.ToArray()) d.Name += " (" + ++k + ")"; } return l;
        }
    }

    // A large number on every monitor for a few seconds, so it is clear which one is which. Only on a click in the settings, and never while a game runs.
    sealed class Number : Form
    {
        readonly string big, small;
        Number(Display d, int n) { big = n.ToString(); small = d.Name; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Skin.Side; int h = Math.Max(160, d.Area.Height / 4), w = h * 2; Bounds = new Rectangle(d.Area.X + (d.Area.Width - w) / 2, d.Area.Y + (d.Area.Height - h) / 2, w, h); var age = Stopwatch.StartNew(); var t = new System.Windows.Forms.Timer { Interval = 250 }; Disposed += delegate { t.Dispose(); }; t.Tick += delegate { if (age.ElapsedMilliseconds < 3500 && !Games.On()) return; t.Stop(); Close(); }; t.Start(); }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x080000A0; return c; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; using (var pen = new Pen(Skin.Amber, 4)) g.DrawRectangle(pen, 2, 2, Width - 5, Height - 5);
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var a = new Font("Segoe UI Semibold", Height * 0.5f, GraphicsUnit.Pixel)) using (var b = new Font("Segoe UI", Height * 0.11f, GraphicsUnit.Pixel)) using (var c = new SolidBrush(Skin.Amber)) using (var k = new SolidBrush(Skin.Text1)) { g.DrawString(big, a, c, new RectangleF(0, 0, Width, Height * 0.76f), mid); g.DrawString(small, b, k, new RectangleF(0, Height * 0.7f, Width, Height * 0.24f), mid); }
        }
        public static bool Show(List<Display> all) { if (Games.On()) return false; int n = 0; foreach (var d in all) new Number(d, ++n).Show(); return true; }
    }

    // Where Fire Panel shows, and which page. Kept in screens.ini, apart from the look, because it belongs to this PC only.
    public sealed class Screens
    {
        public const string FileName = "screens.ini"; public readonly HashSet<string> On = new HashSet<string>(); public bool Window, UsbOff; public readonly Dictionary<string, int> Small = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); /* small USB screens of other makers, and how far each is turned */ readonly Dictionary<string, int> pages = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); public Rectangle Place = new Rectangle(120, 120, 960, 640);
        public bool Any { get { return Window || On.Count > 0 || Small.Count > 0; } }
        // The page of one monitor, or of the window (WindowId). -1: the same page as the USB screen.
        public const string WindowId = "window"; public int PageOf(string id) { int p; return pages.TryGetValue(id, out p) ? p : -1; } public void Page(string id, int p) { if (p >= 0 && p <= TeamOptions.Page) pages[id] = p; else pages.Remove(id); }
        public Screens Copy() { return Read(Text()); } public bool Same(Screens o) { var a = Copy(); a.Place = o.Place; return a.Text() == o.Text(); }
        // What was changed in a draft goes into what the file says now. Whatever else changed there meanwhile stays.
        public void WithoutTeam() { foreach (string id in pages.Keys.ToArray()) if (pages[id] == TeamOptions.Page) pages[id] = 0; }
        public static Screens Merge(Screens was, Screens want, Screens now) { var z = now.Copy(); if (want.Window != was.Window) z.Window = want.Window; if (want.UsbOff != was.UsbOff) z.UsbOff = want.UsbOff; foreach (string id in want.On.Except(was.On)) z.On.Add(id); foreach (string id in was.On.Except(want.On)) z.On.Remove(id); foreach (var s in want.Small) { int had; if (!was.Small.TryGetValue(s.Key, out had) || had != s.Value) z.Small[s.Key] = s.Value; } foreach (string id in was.Small.Keys.Where(x => !want.Small.ContainsKey(x)).ToList()) z.Small.Remove(id); foreach (string id in was.pages.Keys.Union(want.pages.Keys).ToList()) if (want.PageOf(id) != was.PageOf(id)) z.Page(id, want.PageOf(id)); return z; }
        // Every one has a page of its own, so none of them follows the remote.
        public bool AllOwn { get { return Any && (!Window || PageOf(WindowId) >= 0) && On.All(id => PageOf(id) >= 0) && Small.Keys.All(id => PageOf(id) >= 0); } }
        public static Screens Load(string home) { return TryLoad(home) ?? new Screens(); }
        // Null: the file is there, but something holds it. That is not the same as "show nothing".
        public static Screens TryLoad(string home) { try { string f = Path.Combine(home, FileName); return Stamina.There(f) ? Read(Look.Take_(f)) : new Screens(); } catch (FileNotFoundException) { return new Screens(); } catch (Exception) { return null; } }
        public static Screens Read(string text)
        {
            var s = new Screens(); foreach (var line in text.Split('\n')) { var l = line.Trim(); if (l.StartsWith("monitor=") && l.Length > 8 && l.Length < 400) s.On.Add(l.Substring(8)); else if (l.StartsWith("small=")) { int cut = l.IndexOf((char)124), turn; string known = cut > 6 && l.Length < 200 ? SmallScreens.Known(l.Substring(cut + 1)) : null; if (known != null && int.TryParse(l.Substring(6, cut - 6), out turn) && turn >= 0 && turn < 360 && turn % 90 == 0) s.Small[known] = turn; } else if (l == "window=1") s.Window = true; else if (l == "usb=0") s.UsbOff = true; else if (l.StartsWith("page=")) { int cut = l.IndexOf((char)124), p; if (cut > 5 && cut < l.Length - 1 && l.Length < 420 && int.TryParse(l.Substring(5, cut - 5), out p)) s.Page(l.Substring(cut + 1), p); } else if (l.StartsWith("place=")) { var p = l.Substring(6).Split(','); var n = new int[4]; bool ok = p.Length == 4; for (int i = 0; ok && i < 4; i++) ok = int.TryParse(p[i], out n[i]) && Math.Abs((long)n[i]) < 30000; if (ok && n[2] >= 160 && n[3] >= 120) s.Place = new Rectangle(n[0], n[1], n[2], n[3]); } } return s;
        }
        public string Text() { var b = new StringBuilder("# Where Fire Panel shows, and which page. Written by the settings.\r\n"); if (UsbOff) b.Append("usb=0\r\n"); foreach (var m in On.OrderBy(x => x, StringComparer.Ordinal)) b.Append("monitor=" + m + "\r\n"); foreach (var m in Small.OrderBy(x => x.Key, StringComparer.Ordinal)) b.Append("small=" + m.Value + "|" + m.Key + "\r\n"); if (Window) b.Append("window=1\r\n"); foreach (var p in pages.OrderBy(x => x.Key, StringComparer.Ordinal)) b.Append("page=" + p.Value + "|" + p.Key + "\r\n"); b.Append("place=" + Place.X + "," + Place.Y + "," + Place.Width + "," + Place.Height + "\r\n"); return b.ToString(); }
        public void Save(string home) { Look.Put(Path.Combine(home, FileName), Text()); }

        // Starts the program that shows it, now and at every sign-in, or takes it out of the sign-in list again.
        public static void Run(bool any)
        {
            string me = Application.ExecutablePath; try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) if (any) k.SetValue("Fire Panel screens", "\"" + me + "\" --wall"); else k.DeleteValue("Fire Panel screens", false); } catch (Exception) { }
            if (any) try { Process.Start(new ProcessStartInfo(me, "--wall") { UseShellExecute = false }); } catch (Exception) { }
        }
    }

    // What one screen shows. All drawing happens on one thread for all of them.
    sealed class Canvas : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Head { public int Size, W, H; public short Planes, Bits; public int Comp, Bytes, X, Y, Used, Important; }
        [DllImport("gdi32.dll")] static extern int SetDIBitsToDevice(IntPtr dc, int x, int y, int w, int h, int sx, int sy, int start, int lines, int[] bits, ref Head head, int use);
        Face face; BigFire fire; BigEmbers embers; public int[] Now, Out; public int W, H; int page = -1; public bool Moves;
        public void Dispose() { if (face != null) face.Dispose(); face = null; }
        public void Size(Look look, int w, int h, DateTime t) { Dispose(); W = H = 0; Moves = false; fire = null; embers = null; page = -1; /* no size until all of it is there: memory can run out in between */ Now = new int[w * h]; Out = new int[w * h]; int light = look.BrightnessAt(t); face = new Face(look, light, w, h); if (look.Is("flames")) { fire = new BigFire(w, h, look, light); embers = new BigEmbers(w, h, fire.Top, fire.Table); } Moves = fire != null; W = w; H = h; }
        public void Fill(Reading r, int p, FireLoop f, double seconds)
        {
            page = p; face.Sheet(r, p, Now); if (p != TeamOptions.Page && fire != null) { fire.Prepare(Now, face.Bare(p), face.Open(p)); embers.Prepare(Now, face.Bare(p), face.CardRgb, face.GroundRgb); } int k = face.Percent; if (k < 100) for (int i = 0; i < Now.Length; i++) { int c = Now[i]; Now[i] = (c >> 16 & 255) * k / 100 << 16 | (c >> 8 & 255) * k / 100 << 8 | (c & 255) * k / 100; }
            if (p == TeamOptions.Page) face.Campfires(f, fire == null ? 3 : seconds, null, Now);
            Buffer.BlockCopy(Now, 0, Out, 0, Now.Length * 4); if (p != TeamOptions.Page && f != null) Burn(f, seconds);
        }
        public void Burn(FireLoop f, double seconds) { if (page == TeamOptions.Page) { if (fire != null) face.Campfires(f, seconds, null, Out); return; } if (fire != null && page >= 0) { fire.Burn(f, seconds, Now, Out); embers.Burn(seconds, Now, Out); } }
        public BigEmbers Embers { get { return embers; } }
        public int Top { get { return page == TeamOptions.Page || fire == null ? 0 : fire.Top; } }
        public bool Put(IntPtr dc, int from) { var h = new Head { Size = 40, W = W, H = -(H - from), Planes = 1, Bits = 32 }; var pin = GCHandle.Alloc(Out, GCHandleType.Pinned); try
            {
                bool ok = Put2(dc, 0, from, W, H - from, 0, 0, 0, H - from, IntPtr.Add(pin.AddrOfPinnedObject(), from * W * 4), ref h, 0) != 0; if (from == 0 || embers == null) return ok;
                foreach (var r in embers.Touched) { h.H = -r.Height; ok &= Put2(dc, r.X, r.Y, r.Width, r.Height, r.X, 0, 0, r.Height, IntPtr.Add(pin.AddrOfPinnedObject(), r.Y * W * 4), ref h, 0) != 0; } return ok;
            }
            finally { pin.Free(); } }
        [DllImport("gdi32.dll", EntryPoint = "SetDIBitsToDevice")] static extern int Put2(IntPtr dc, int x, int y, int w, int h, int sx, int sy, int start, int lines, IntPtr bits, ref Head head, int use);
        public Bitmap Picture() { var b = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppRgb); var d = b.LockBits(new Rectangle(0, 0, W, H), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat); for (int y = 0; y < H; y++) Marshal.Copy(Out, y * W, IntPtr.Add(d.Scan0, y * d.Stride), W); b.UnlockBits(d); return b; }
    }

    sealed class WallForm : Form
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box b);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);

        public string Key { get { return Where == null ? Screens.WindowId : Where.Id; } } public int PageNow { get { return page; } } public Bitmap Picture() { return canvas.Picture(); }
        public readonly Display Where; readonly bool alone; readonly WallHost host; readonly Canvas canvas = new Canvas(); volatile bool dirty = true, gone; int w, h; IntPtr hwnd; long nextRead, nextLook, nextSize, nextCamp; readonly object busy = new object(); int page = -1, mark = -1, lit = -1; bool behind;
        public double Ms; public int Drawn;
        public WallForm(WallHost host, Display where, bool alone, Rectangle place)
        {
            this.host = host; Where = where; this.alone = alone; Text = "Fire Panel"; BackColor = Color.Black; ShowInTaskbar = where == null; StartPosition = FormStartPosition.Manual; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            if (where != null) { FormBorderStyle = FormBorderStyle.None; Bounds = where.Area; } else { MinimumSize = new Size(240, 180); if (!Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(place))) place.Location = Screen.PrimaryScreen.WorkingArea.Location; Bounds = place; }
            var m = new ContextMenuStrip(); m.Items.Add("Next page", null, delegate { host.Turn(this, 1); }); m.Items.Add("Previous page", null, delegate { host.Turn(this, -1); }); m.Items.Add("-"); m.Items.Add("Settings", null, delegate { host.Settings(); }); m.Items.Add(where == null ? "Close this window" : "Close it on this monitor", null, delegate { host.Off(this); }); ContextMenuStrip = m;
            MouseDoubleClick += delegate { host.Settings(); };
        }
        // On an extra display it never takes the keyboard away from what you are doing. On the only monitor it may, so that Esc can close it.
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var c = base.CreateParams; if (Where != null && !alone) c.ExStyle |= 0x08000080; return c; } }
        protected override void WndProc(ref Message m) { Games.Unmark(ref m); base.WndProc(ref m); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); hwnd = Handle; Games.Mark(hwnd); w = ClientSize.Width; h = ClientSize.Height; }
        protected override void OnResize(EventArgs e) { base.OnResize(e); w = WindowState == FormWindowState.Minimized ? 0 : ClientSize.Width; h = ClientSize.Height; dirty = true; }
        protected override void OnPaint(PaintEventArgs e) { dirty = true; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape && Where != null) host.Off(this); else if (e.KeyCode == Keys.Right) host.Turn(this, 1); else if (e.KeyCode == Keys.Left) host.Turn(this, -1); }
        protected override void OnFormClosing(FormClosingEventArgs e) { gone = true; if (Where == null && WindowState == FormWindowState.Normal) host.Moved(Bounds); if (e.CloseReason == CloseReason.UserClosing) host.Off(this); base.OnFormClosing(e); }

        readonly DrawHealth health = new DrawHealth();
        long retryDraw;
        public long NextRepair;
        public bool Repair { get { return health.Repair; } }
        IntPtr previous;
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        int Missing(long ms)
        {
            dirty = true;
            if (GetForegroundWindow() != IntPtr.Zero) return -1;
            // Only probe after failure. Never switch desktops. Unknown errors remain faults.
            IntPtr desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero) {
                int code = DrawHealth.Missing(true, Marshal.GetLastWin32Error() == 5);
                if (code == 0) retryDraw = ms + 500;
                return code;
            }
            CloseDesktop(desktop); return -1;
        }
        bool Covered(IntPtr f)
        {
            if (f == IntPtr.Zero || f == hwnd) return false; Box b; if (!GetWindowRect(f, out b)) return false; var a = Where != null ? Where.Area : Screen.FromHandle(hwnd).Bounds; if (b.L > a.Left || b.T > a.Top || b.R < a.Right || b.B < a.Bottom) return false;
            var s = new StringBuilder(64); GetClassNameW(f, s, 64); string c = s.ToString(); return c != "Progman" && c != "WorkerW";
        }
        // Called by the drawing thread, about 30 times a second.
        // 1: something was drawn, 0: there was nothing to do, -1: Windows drew nothing.
        public int Step(long ms, Reading r, Look look, int wanted, FireLoop fire) {
            lock (busy)
            {
                if (ms < retryDraw) return 0;
                int result;
                try { result = Draw(ms, r, look, wanted, fire); }
                catch (Exception) { dirty = true; result = -1; }
                if (result < 0) retryDraw = ms + 500;
                health.Record(result, ms); return result;
            }
        }
        int Draw(long ms, Reading r, Look look, int wanted, FireLoop fire)
        {
            if (gone || hwnd == IntPtr.Zero || w < 32 || h < 32) return 0; var front = GetForegroundWindow();
            if (front != previous || ms >= nextLook) {
                previous = front; nextLook = ms + 150;
                bool covered = Covered(front); if (behind && !covered) dirty = true; behind = covered;
            }
            if (behind) return 0; int cw = w, ch = h, light = look.BrightnessAt(DateTime.Now); bool full = false; double t = ms / 1000.0 * look.Num("flame_speed") / 107.0; long began = Stopwatch.GetTimestamp();
            if ((canvas.W != cw || canvas.H != ch) && canvas.W > 0 && ms < nextSize) return 0;      // while somebody drags the edge, a new size is drawn a few times a second, not at every step
            if (canvas.W != cw || canvas.H != ch) nextSize = ms + 150; if (canvas.W != cw || canvas.H != ch || mark != look.Mark || lit != light) { canvas.Size(look, cw, ch, DateTime.Now); mark = look.Mark; lit = light; full = true; } if (dirty || wanted != page) full = true;
            if (wanted == TeamOptions.Page && !full && ms < nextRead && ms < nextCamp) return 0;
            if (wanted == TeamOptions.Page) nextCamp = ms + 90;
            if (full || ms >= nextRead) { dirty = false; nextRead = ms + 1000; page = wanted; canvas.Fill(r, page, fire, t); full = true; } else if (canvas.Moves && fire != null) canvas.Burn(fire, t); else return 0;
            bool drew; var dc = GetDC(hwnd); if (dc == IntPtr.Zero) return Missing(ms); try { drew = canvas.Put(dc, full ? 0 : canvas.Top); } finally { ReleaseDC(hwnd, dc); } double took = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency; Ms = Drawn == 0 ? took : Ms * 0.95 + took * 0.05; Drawn++; return drew ? 1 : Missing(ms);
        }
        protected override void Dispose(bool all) { gone = true; base.Dispose(all); }
        public bool TryFree()
        {
            gone = true;
            if (!Monitor.TryEnter(busy)) return false;
            try { canvas.Dispose(); return true; } finally { Monitor.Exit(busy); }
        }      // never while the other thread is still drawing with it
    }

    sealed class WallHost : ApplicationContext
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        readonly string home; readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 }; readonly object gate = new object(); readonly List<WallForm> forms = new List<WallForm>(); volatile Screens screens; DateTime seen = DateTime.MinValue; volatile bool over; readonly Thread painter; string layout = "";
        readonly string adapter; readonly Look normal; public readonly bool Trial;
        public WallHost(string home, string adapter, Look normal, bool trial = false) { Trial = trial; this.home = home; this.adapter = adapter; this.normal = normal; Pc.Start(home, false, null); Guard.Read(home, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3)); screens = Screens.TryLoad(home); known = screens != null; if (!known) screens = new Screens(); born = Mine(); timer.Tick += delegate { CheckSafely(); Alive(); Renewed(); Newer(); Healthy(); try { if (!Trial && !over) { if (asked == null) asked = new EventWaitHandle(false, EventResetMode.AutoReset, Games.WallStop); if (asked.WaitOne(0)) Quit(); } } catch (Exception) { } }; timer.Start(); painter = new Thread(Paint) { IsBackground = true, Name = "wall", Priority = ThreadPriority.BelowNormal }; Alive(); CheckSafely(); if (!over) painter.Start(); }
        EventWaitHandle pulse; Process sitter; DateTime sitterAt = DateTime.MinValue; long painted = Stopwatch.GetTimestamp();
        // A sign of life every second, as long as the pictures really move on. Without it for 30 seconds the sitter starts this program again.
        void Alive()
        {
            if (Trial || over) return; if (pulse == null) pulse = Sitter.Pulse("", true); if (pulse != null && (Stopwatch.GetTimestamp() - Interlocked.Read(ref painted)) / (double)Stopwatch.Frequency < 10) pulse.Set();
            if (Steady.Now < sitterAt) return; sitterAt = Steady.Now.AddSeconds(30); bool gone = true; try { gone = sitter == null || sitter.HasExited; } catch (Exception) { } if (gone) { if (sitter != null) sitter.Dispose(); sitter = Sitter.Start(AppDomain.CurrentDomain.BaseDirectory, "", true); }
        }
        // An update puts another program in place of this one. When that has stayed there for two minutes, so it was not taken back, the new one takes over.
        bool known; /* the choices were read at least once */ string born, other; DateTime otherAt; static string Mine() { try { var f = new FileInfo(Application.ExecutablePath); return f.Exists ? f.Length + "|" + f.LastWriteTimeUtc.Ticks : ""; } catch (Exception) { return ""; } }
        void Renewed()
        {
            if (Trial || over) return; string now = Mine(); if (now == "" || now == born || File.Exists(Path.Combine(home, Updater.PendingFile))) { other = null; return; } if (now != other) { other = now; otherAt = Steady.Now; return; } if ((Steady.Now - otherAt).TotalSeconds < 120) return; other = null;
            try { using (Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--wall") { UseShellExecute = false })) { } } catch (Exception) { return; } Quit();
        }
        // Without a USB display this program looks for new versions. It goes on until the update itself asks it to end, so it is never gone for nothing.
        readonly Stopwatch age = Stopwatch.StartNew(); long newerAt = 20000; EventWaitHandle asked;
        void Newer()
        {
            if (Trial || over || !Updater.On || age.ElapsedMilliseconds < newerAt) return; newerAt = age.ElapsedMilliseconds + 20000; if (Sending) return;
            Renewal.Step(home, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version, age.ElapsedMilliseconds, Games.On(), false, " --wall", Say);
        }
        static bool Sending { get { Mutex m; try { if (!Mutex.TryOpenExisting(@"Global\FirePanelSender", out m)) return false; m.Dispose(); return true; } catch (Exception) { return true; } } }
        void Say(string s) { try { File.AppendAllText(Path.Combine(home, "panel.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + "\r\n"); } catch (Exception) { } }
        // Without a USB display nobody else looks whether everything can be read, so once a minute this program does. The USB screen itself is no question here.
        long healthAt = 60000; volatile SensorFeed readings;
        void Healthy()
        {
            var feed = readings; if (Trial || over || feed == null || age.ElapsedMilliseconds < healthAt) return; healthAt = age.ElapsedMilliseconds + 60000; if (Sending) return; var r = feed.Latest;
            Checkup.Look(home, new Facts { Run = age.ElapsedMilliseconds, Rests = true, WallOn = true, WallOnly = true, Plugged = 2, Load = r.CpuLoad.HasValue, CpuTemp = r.CpuTemp.HasValue, Cards = r.Cards.Count, Answers = (Steady.Now - Sensors.HelperAt).TotalSeconds < 60 }, Say);
        }
        public WallForm[] Forms { get { lock (gate) return forms.ToArray(); } }
        // Small USB screens of other makers. Each stays as it is while monitors come and go.
        readonly List<SmallView> small = new List<SmallView>(); SmallView[] Smalls { get { lock (gate) return small.ToArray(); } }
        readonly List<SmallView> parting = new List<SmallView>();      // told to leave, but their port may still be open
        void Little()
        {
            var want = over ? new Dictionary<string, int>() : screens.Small; foreach (var v in Smalls) { int turn; if (want.TryGetValue(v.Key, out turn) && turn == v.Turn) continue; lock (gate) small.Remove(v); v.Leave(); parting.Add(v); }
            foreach (var v in parting.ToArray()) if (v.Ended) { v.DisposeEvents(); parting.Remove(v); } else v.Hurry();
            foreach (var s in want.OrderBy(x => x.Key, StringComparer.Ordinal).Take(4)) if (Smalls.Concat(parting).All(v => !string.Equals(v.Key, s.Key, StringComparison.OrdinalIgnoreCase))) { var v = new SmallView(s.Key, s.Value, Say).Start(); lock (gate) small.Add(v); }
        }

        // Once a second: were the settings changed, or a monitor plugged in or pulled out?
        readonly List<WallForm> retired = new List<WallForm>();
        void Retire(WallForm f)
        {
            f.Hide(); if (f.TryFree()) f.Dispose(); else retired.Add(f);
        }
        void RepairForms()
        {
            foreach (var f in Forms)
            {
                if (!f.Repair || f.IsDisposed || age.ElapsedMilliseconds < f.NextRepair || Games.On()) continue;
                f.NextRepair = age.ElapsedMilliseconds + 120000;
                WallForm next = null;
                try {
                    next = new WallForm(this, f.Where, Displays.All().Count == 1, f.Where == null ? f.Bounds : f.Where.Area);
                    if (f.Where == null) next.WindowState = f.WindowState;
                    next.NextRepair = f.NextRepair; next.Show();
                } catch (Exception e) {
                    if (next != null) Retire(next);
                    Say("Monitor replacement failed: " + e.GetType().Name); continue;
                }
                lock (gate) forms[forms.IndexOf(f)] = next;
                Retire(f); Say("Recreated one monitor after repeated drawing failures.");
            }
        }
        long retryLayout;
        void CheckSafely()
        {
            if (Trial) { Check(); return; }
            if (over || age.ElapsedMilliseconds < retryLayout) return;
            try { Check(); }
            catch (Exception e) {
                retryLayout = age.ElapsedMilliseconds + 15000;
                Say("Monitor check failed, retry in 15 seconds: " + e.GetType().Name);
            }
        }
        void Check()
        {
            foreach (var oldForm in retired.ToArray()) if (oldForm.TryFree()) { retired.Remove(oldForm); oldForm.Dispose(); }
            Keep(); try { string f = Path.Combine(home, Screens.FileName); var t = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue; if (t != seen) { var z = Screens.TryLoad(home); if (z != null) { foreach (var w in late) w(z); seen = t; screens = z; known = true; } } } catch (Exception) { } if (!known) return; if (!screens.Any && late.Count == 0 /* else it is closed, but not written down yet */) { if (closed && !Trial) Screens.Run(false); Quit(); return; } if (!Trial) Little();
            var all = Displays.All(); var want = all.Where(d => screens.On.Contains(d.Id)).ToList(); string now = string.Join("|", want.Select(d => d.Id + d.Area)) + (screens.Window ? "|window" : "") + (all.Count == 1); if (now == layout) { RepairForms(); return; } foreach (var f in Forms) if (f.Where == null && screens.Window && f.WindowState == FormWindowState.Normal && f.Bounds != screens.Place) Moved(f.Bounds);      // it is made anew below, where it was moved to
            var made = new List<WallForm>();
            try {
                foreach (var d in want) made.Add(new WallForm(this, d, all.Count == 1, d.Area));
                if (screens.Window) made.Add(new WallForm(this, null, false, screens.Place));
                foreach (var f in made) f.Show();
            } catch { foreach (var f in made) Retire(f); throw; }
            WallForm[] old; lock (gate) { old = forms.ToArray(); forms.Clear(); forms.AddRange(made); layout = now; }
            foreach (var f in old) Retire(f);
        }
        public void Quit() { over = true; timer.Stop(); for (int i = 0; i < 8 && late.Count > 0; i++) { Thread.Sleep(250); Keep(); } foreach (var f in Forms) f.Hide(); if (painter.IsAlive) painter.Join(3000); Little(); for (int i = 0; i < 70 && parting.Count > 0; i++) { Thread.Sleep(50); Little(); } ExitThread(); }
        public bool Over { get { return over; } }
        // The settings may have written the file a moment ago, so each change goes into what is there now. While something holds the file it waits, and is tried again every second.
        bool closed; readonly List<Action<Screens>> late = new List<Action<Screens>>(); void Change(Action<Screens> what) { late.Add(what); Keep(); }
        void Keep() { if (late.Count == 0) return; var disk = Screens.TryLoad(home); var z = (disk ?? screens).Copy(); foreach (var w in late) w(z); screens = z; if (disk == null) return; try { z.Save(home); late.Clear(); } catch (Exception) { } }
        public void Moved(Rectangle r) { Change(z => z.Place = r); }
        public void Off(WallForm f)
        {
            string id = f.Where == null ? null : f.Where.Id; Change(z => { if (id == null) z.Window = false; else z.On.Remove(id); }); closed = true; var t = new System.Windows.Forms.Timer { Interval = 10 }; t.Tick += delegate { t.Dispose(); CheckSafely(); }; t.Start();
        }
        string PageFile { get { return Path.Combine(home, "page.txt"); } }
        // Turning the page here gives this one screen its own page. The USB screen and the others stay as they are. When this is all there is, it turns the common page, so the remote goes on working for it.
        public void Turn(WallForm f, int by) { int now = screens.PageOf(f.Key); if (TeamFeed.On && (now == TeamOptions.Page || now < 0 && RemoteLink.Load(PageFile) == TeamOptions.Page)) return; if (now < 0) now = RemoteLink.Load(PageFile); int to = (now + by + Face.Pages) % Face.Pages; string id = f.Key; bool only = Forms.Length == 1 && Smalls.Length == 0 && !Sending; if (only) RemoteLink.Save(PageFile, to); Change(z => z.Page(id, only ? -1 : to)); }
        public void Settings() { if (!Trial) try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false }); } catch (Exception) { } }

        void Paint()
        {
            var clock = Stopwatch.StartNew(); var watch = new LookWatch(home, normal); var look = watch.Next() ?? normal.Fresh(); long nextSlow = 0; int page = RemoteLink.Load(PageFile); bool game = false; FireLoop fire = null; bool asked = false, fine = false;
            SensorFeed feed = null; Mutex reads = null; long shownAt = 0; var moving = new Moving(); try
                {
                    while (!over)
                    {
                        long ms = clock.ElapsedMilliseconds; if (moving.Still(ms)) Interlocked.Exchange(ref painted, Stopwatch.GetTimestamp());
                        // The only monitor it shows on was unplugged. Until it is back there is nothing to read and nothing to draw.
                        var all = Forms; var little = Smalls; bool lit = little.Any(x => x.Ready); if (all.Length == 0) moving.Went(true, ms); if (all.Length > 0 || lit) shownAt = ms; else if (feed == null || ms - shownAt > 10000)
                        {
                            if (feed != null) { if (TeamFeed.On) TeamFeed.Stop(); readings = null; feed.Dispose(); feed = null; } if (reads != null) { reads.Dispose(); reads = null; } if (fine) { fine = false; timeEndPeriod(1); } if (!Trial) PanelApp.Alive.Beat(PanelApp.Alive.Wall); Thread.Sleep(500); continue;
                        }
                        try
                        {
                            if (feed == null) TeamFeed.Load(home); if (feed == null && !Trial) reads = new Mutex(false, Games.WallReads); if (feed == null) readings = feed = new SensorFeed(delegate { return new Sensors(adapter); }, 1000, 30000);
                            if (ms >= nextSlow) { nextSlow = ms + 300; page = RemoteLink.Load(PageFile); var l = watch.Next(); if (l != null) look = l; game = Games.On(); if ((look.Is("flames") || TeamFeed.On) && !asked) { asked = true; ThreadPool.QueueUserWorkItem(delegate { try { fire = FireLoop.Load(Path.Combine(home, "fire.loop")) ?? FireLoop.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fire.loop")); } catch (Exception) { } }); } }
                            var team = TeamFeed.View.Options; var where = screens; foreach (var f in all) { int own = where.PageOf(f.Key); f.Step(ms, feed.Latest, look, team.Accept(own < 0 ? page : own), fire); } foreach (var v in little) { int own = where.PageOf(v.Key); v.Step(ms, feed.Latest, look, team.Accept(own < 0 ? page : own), fire); } moving.Went(true, ms); if (!Trial) PanelApp.Alive.Beat(PanelApp.Alive.Wall);
                        }
                        catch (Exception e) { moving.Went(false, ms); if (Trial) File.AppendAllText(Path.Combine(home, "wall-trouble.txt"), e + "\r\n"); Thread.Sleep(500); }
                        bool want = look.Is("flames") && !game; if (want != fine) { fine = want; if (fine) timeBeginPeriod(1); else timeEndPeriod(1); }      // even steps, only while flames move outside games
                        // A slow PC with a very large screen gets fewer pictures a second, so this program never keeps a processor core busy without a rest.
                        Thread.Sleep(Rest(look.Is("flames") ? game ? 66 : 33 : 200, (int)(clock.ElapsedMilliseconds - ms)));
                    }
                }
                finally { if (TeamFeed.On) TeamFeed.Stop(); if (fine) timeEndPeriod(1); readings = null; if (feed != null) feed.Dispose(); if (reads != null) reads.Dispose(); }
        }
        internal static int Rest(int every, int took) { return Math.Max(2, Math.Max(every - took, Math.Min(1000, took * 2 / 3))); }

        // Test: shows a window and the given monitors for some seconds, saves what they look like and what it costs.
        public static int Try(string home, string adapter, Look normal, int seconds)
        {
            Directory.CreateDirectory(home); var h = new WallHost(home, adapter, normal, true); var notes = new List<string>(); var me = Process.GetCurrentProcess(); var run = Stopwatch.StartNew(); TimeSpan cpu = me.TotalProcessorTime; double from = 0; bool begun = false; var t = new System.Windows.Forms.Timer { Interval = 500 };
            t.Tick += delegate
            {
                if (!begun && run.Elapsed.TotalSeconds > 4) { begun = true; cpu = me.TotalProcessorTime; from = run.Elapsed.TotalSeconds; foreach (var f in h.Forms) f.Drawn = 1; } if (run.Elapsed.TotalSeconds < seconds) return; t.Stop(); me.Refresh(); double span = run.Elapsed.TotalSeconds - from; int n = 0;
                foreach (var f in h.Forms) { notes.Add((f.Where == null ? "window" : f.Where.ToString()) + " " + f.ClientSize.Width + "x" + f.ClientSize.Height + ": " + (f.Drawn / span).ToString("0.0") + " pictures/s, " + Math.Round(f.Ms, 1) + " ms each"); notes.Add("  " + f.Key + " shows page " + f.PageNow); if (Displays.Pretend == null) using (var b = new Bitmap(f.Width, f.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Location, Point.Empty, f.Size); b.Save(Path.Combine(home, "wall" + n++ + ".png")); } }
                notes.Add("processor " + ((me.TotalProcessorTime - cpu).TotalSeconds / span * 100 / Environment.ProcessorCount).ToString("0.00") + "% of the PC, memory " + me.WorkingSet64 / 1048576 + " MB"); File.WriteAllLines(Path.Combine(home, "wall.txt"), notes.ToArray()); h.Quit(); if (Displays.Pretend != null) { n = 0; foreach (var f in h.Forms) using (var b = f.Picture()) b.Save(Path.Combine(home, "wall" + n++ + ".png")); }
            };
            t.Start(); using (new Mutex(false, Games.WallMutex)) Application.Run(h); return 0;
        }

        // Test without a window: one page in any size.
        public static int Shot(string size, string file, int page, Look look, string loop)
        {
            var p = size.Split('x'); int w = int.Parse(p[0]), h = int.Parse(p[1]); var f = FireLoop.Load(loop); using (var c = new Canvas()) { c.Size(look, w, h, new DateTime(2026, 12, 28, 12, 0, 0)); var s = Stopwatch.StartNew(); c.Fill(Reading.Demo(), page, f, 3); long a = s.ElapsedMilliseconds; s.Restart(); if (f != null) for (int i = 0; i < 20; i++) c.Burn(f, 3 + i * 0.033); double b = s.Elapsed.TotalMilliseconds / 20; using (var x = c.Picture()) x.Save(file); File.WriteAllText(file + ".txt", size + " page " + page + ": whole " + a + " ms, flames " + b.ToString("0.0") + " ms"); } return 0;
        }
    }
}
