// The remote: a window with a left and a right arrow and the same picture as the USB screen, and under "Customize" everything that can be changed.
// It never opens the USB screen itself. While something is being changed it draws its own preview, so nothing is sent before "Apply to screen".
// The arrows only look through the pages. The screen goes to a page when "Apply to screen" is pressed, so quick clicking never makes it repaint again and again. (Owner, 28 December 2026.)
//   "Fire Panel Remote.exe"                              the remote
//   "Fire Panel Remote.exe" --check LINK FILE.png RRL    test: presses right, right, left (A applies, F is seven quick presses), saves the window as a picture
//   "Fire Panel Remote.exe" --tour LINK FOLDER           test: uses every part of Customize, saves pictures and notes. Settings go to FOLDER.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Fire Panel Remote")]
[assembly: System.Reflection.AssemblyVersion("0.25.1.0")]

namespace PanelApp
{
    sealed partial class RemoteForm : Form
    {
        static readonly string[] Names = { "Main", "CPU", "GPU", "Drives", "Memory", "This PC", "AI team" };
        static readonly Color Back = Skin.Back, Text1 = Skin.Text1, Text2 = Skin.Text2, Amber = Skin.Amber, Dim = Skin.Dim;
        static readonly string Home = AppDomain.CurrentDomain.BaseDirectory; readonly string pageFile, lookFile, lookHome;
        bool usbOff; readonly RemoteLink link; readonly string adapter; readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 };
        readonly ushort[] picture = new ushort[Proto.W * Proto.H], flames = new ushort[Proto.W * Proto.H], lively = new ushort[Proto.W * Proto.H]; Embers ember; int emberW; readonly Dot[] dots = new Dot[60]; readonly Spark[] sparks; readonly Arrow left, right; readonly float s;
        Bitmap shot; int page, onScreen; Push send; long frontAt = -100000, wallAt = -100000; bool live, wallOn, ownPages;      // the page looked at here, and the one the screen has or was asked for
        long pickedAt = -10000; readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        Face face; SensorFeed feed; volatile FireLoop fire; volatile string fireName; long nextDraw, fedAt;
        // During a test the window never takes the keyboard, and any key that still arrives is only counted.
        public bool Testing; public int Strays;
        protected override bool ShowWithoutActivation { get { return Testing; } }
        protected override CreateParams CreateParams { get { var c = base.CreateParams; if (Testing) c.ExStyle |= 0x08000000; return c; } }
        TeamOptions savedTeam, teamDraft; bool teamPreview;
        public int PageCount { get { return savedTeam.Pages; } }
        public int PageNow { get { return page; } } public int ScreenNow { get { return link.Page; } } public bool Offers { get { return send.Visible; } } public void ApplyPage() { InvokeOnClick(send, EventArgs.Empty); } bool Moved { get { return page != onScreen; } } public bool Live { get { return live; } }
        sealed class Arrow : Button
        {
            readonly bool toRight; bool over, down;
            public Arrow(bool toRight) { this.toRight = toRight; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Hand; AccessibleName = toRight ? "Next page" : "Previous page"; }
            protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
            protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float w = Width - 3, h = Height - 3, r = Math.Min(w, h) * 0.22f;
                using (var p = new GraphicsPath())
                {
                    p.AddArc(1, 1, 2 * r, 2 * r, 180, 90); p.AddArc(1 + w - 2 * r, 1, 2 * r, 2 * r, 270, 90); p.AddArc(1 + w - 2 * r, 1 + h - 2 * r, 2 * r, 2 * r, 0, 90); p.AddArc(1, 1 + h - 2 * r, 2 * r, 2 * r, 90, 90); p.CloseFigure();
                    using (var b = new SolidBrush(down ? Color.FromArgb(110, 58, 18) : over ? Color.FromArgb(70, 50, 40) : Color.FromArgb(34, 32, 38))) g.FillPath(b, p);
                    using (var pen = new Pen(Focused || over ? Amber : Dim, w * 0.02f)) g.DrawPath(pen, p);
                }
                float cx = Width / 2f, cy = Height / 2f, a = w * 0.16f, d = toRight ? 1 : -1;
                using (var pen = new Pen(Amber, w * 0.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(pen, new[] { new PointF(cx - d * a * 0.6f, cy - a * 1.35f), new PointF(cx + d * a * 0.75f, cy), new PointF(cx - d * a * 0.6f, cy + a * 1.35f) });
            }
        }

        static string[] Read(string ini) { try { return Stamina.Lines(ini); } catch (Exception) { return new string[0]; } }
        // settings.ini is optional: on a new PC there is none, and everything is found by itself.
        public static Dictionary<string, string> Settings()
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string ini = Path.Combine(Home, "settings.ini");
            if (Stamina.There(ini)) foreach (var l in Read(ini)) { int i = l.IndexOf('='); if (i > 0 && !l.StartsWith("#")) set[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
            string v; Sensors.CpuFanName = set.TryGetValue("cpu_fan", out v) ? v : ""; Sensors.PingHost = set.TryGetValue("ping_host", out v) ? v : "1.1.1.1"; Sensors.WeatherPlace = set.TryGetValue("weather_place", out v) ? v : ""; Sensors.WeatherStation = set.TryGetValue("weather_station", out v) ? v : ""; return set;
        }
        public RemoteForm(string linkName, string looks)
        {
            var set = Settings(); string v; adapter = set.TryGetValue("network", out v) ? v : ""; int many; sparks = new Spark[set.TryGetValue("embers", out v) && int.TryParse(v, out many) ? Math.Max(0, Math.Min(60, many)) : 35]; for (int i = 0; i < sparks.Length; i++) sparks[i] = new Spark();
            lookHome = Pictures.Home = looks; Looking(); Sensors.PlaceFile = Path.Combine(looks, Places.FileName); pageFile = Path.Combine(looks, "page.txt"); lookFile = Path.Combine(looks, Look.FileName); normal = new Look(set); try { saved = Look.Load(looks, normal); } catch (Exception) { saved = normal.Fresh(); } if (saved["flame_file"] != "") { Best(saved); try { saved.Save(lookFile); } catch (Exception) { } } draft = saved.Copy();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
            link = new RemoteLink(linkName); savedTeam = TeamOptions.Load(looks); teamDraft = savedTeam.Copy(); page = onScreen = savedTeam.Accept(RemoteLink.Load(pageFile));
            Text = "Fire Panel Remote"; BackColor = Back; DoubleBuffered = true; KeyPreview = true; StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size((int)(960 * s), (int)(680 * s)); MinimumSize = new Size((int)(560 * s), (int)(400 * s));
            Recall();
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            left = new Arrow(false); right = new Arrow(true); left.Click += delegate { Turn(-1); }; right.Click += delegate { Turn(1); }; Controls.Add(left); Controls.Add(right);
            send = new Push { Text = "Apply to screen", Strong = true, Font = new Font("Segoe UI Semibold", 10.5f), Visible = false }; send.Click += delegate { SendPage(); }; Controls.Add(send); BuildSide(); for (int i = 0; i < names.Length; i++) { int n = i; names[i] = new Push { Text = Names[i], Visible = false }; names[i].Click += delegate { Turn(n - page); }; Controls.Add(names[i]); }
            Resize += delegate { Place(); Invalidate(); }; Place(); timer.Tick += delegate { Beat(); }; timer.Start(); Beat();
        }

        protected override void WndProc(ref Message m) { Games.Unmark(ref m); base.WndProc(ref m); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Games.Mark(Handle); int on = 1; try { DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch (Exception) { } }   // dark title bar
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);

        Rectangle Screen0; int shownTurn = -1; int PicW { get { return shownTurn > 1 ? 320 : 480; } } int PicH { get { return shownTurn > 1 ? 480 : 320; } }
        int Room { get { return editing ? Math.Max(1, side.Left) : ClientSize.Width; } }
        // Every page has a button with its name under the picture. Where there is no room for them, and beside the settings, the name and the dots are shown.
        readonly Push[] names = new Push[Names.Length]; bool row; int rowFor = -1;
        void PlaceNames()
        {
            if (names[names.Length - 1] == null) return; int w = (int)(92 * s), gap = (int)(6 * s), all = PageCount * (w + gap) - gap; row = !editing && all < Room - (int)(20 * s); rowFor = PageCount * 2 + (editing ? 1 : 0);
            for (int i = 0; i < names.Length; i++) { bool on = row && i < PageCount; if (on) names[i].SetBounds((Room - all) / 2 + i * (w + gap), Screen0.Bottom + (int)(26 * s), w, (int)(34 * s)); if (names[i].Visible != on) names[i].Visible = on; }
        }
        void Place()
        {
            if (ClientSize.Width < 10) return; if (side != null) PlaceSide();
            float edge = 124 * s, top = 86 * s, foot = 122 * s; float w = Room - 2 * edge, h = ClientSize.Height - top - foot, k = Math.Max(0.2f, Math.Min(w / PicW, h / PicH));
            k = Math.Min(k, (shownTurn > 1 ? 1.3f : 1.6f) * s);      // in a full-screen window the picture stays a comfortable size in the middle (the owner found it overwhelming)
            int pw = (int)(PicW * k), ph = (int)(PicH * k); Screen0 = new Rectangle((Room - pw) / 2, (int)(top + (h - ph) / 2), pw, ph);
            int bw = (int)(72 * s), bh = (int)(150 * s), y = Screen0.Y + Screen0.Height / 2 - bh / 2; left.SetBounds(Screen0.Left - bw - (int)(34 * s), y, bw, bh); right.SetBounds(Screen0.Right + (int)(34 * s), y, bw, bh);
            if (send != null) send.SetBounds((Room - (int)(200 * s)) / 2, Screen0.Bottom + (int)(75 * s), (int)(200 * s), (int)(38 * s));
            PlaceNames(); if (open != null) open.SetBounds(ClientSize.Width - (int)(134 * s), (int)(11 * s), (int)(120 * s), (int)(34 * s));
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (Testing) { Strays++; return true; }
            var on = ActiveControl; if (on is Slide || on is Graph || on is Rainbow || on is TextBox) return base.ProcessCmdKey(ref m, k);
            if (editing && k == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (editing && chosen != null && Nudge(k)) return true;
            if (k == Keys.Left) { Turn(-1); return true; } if (k == Keys.Right) { Turn(1); return true; } return base.ProcessCmdKey(ref m, k);
        }

        public void Turn(int by)
        {
            page = savedTeam.Turn(page, by); nextDraw = 0; chosen = null; if (editing) Rebuild(); Beat();
        }
        // The page looked at goes to the screen, and is kept for the next start.
        void SendPage()
        {
            if (!Moved) return; onScreen = page; pickedAt = clock.ElapsedMilliseconds; RemoteLink.Save(pageFile, page); link.Pick(page); Beat();
        }
        // Readings and flames for a preview. They are made ready while this window is in front, so the first press of an arrow already shows real numbers.
        void Ready()
        {
            if (feed == null) { feed = new SensorFeed(delegate { return new Sensors(adapter); }, 1000, 30000); nextDraw = 0; fedAt = clock.ElapsedMilliseconds; }
            string want = draft["flame_file"] == "" ? "fire.loop" : draft["flame_file"]; if (want != fireName) { fireName = want; ThreadPool.QueueUserWorkItem(delegate { try { var l = FireLoop.Load(Path.Combine(Home, want)); if (l != null && fireName == want) fire = l; } catch (Exception) { } }); }
        }
        // Closing the readings can take a second and a half, so the window does not wait for it.
        void Unready() { if (feed != null) { var old = feed; feed = null; ThreadPool.QueueUserWorkItem(delegate { try { old.Dispose(); } catch (Exception) { } }); } if (fireName != null) { fire = null; fireName = null; } }

        void Beat()
        {
            // In the background, for example behind a game, the remote does next to nothing.
            bool small = WindowState == FormWindowState.Minimized; bool front = Testing || ActiveForm == this; if (front) frontAt = clock.ElapsedMilliseconds; int pause = small ? 1000 : front ? 50 : 500; if (timer.Interval != pause) timer.Interval = pause;
            if (small) { if (!editing) Unready(); return; }
            link.Here(); live = link.DisplayRunning; usbOff = UsbRest.Off(lookHome); if (!Testing && clock.ElapsedMilliseconds - wallAt > 1000) { wallAt = clock.ElapsedMilliseconds; Mutex m; try { wallOn = Mutex.TryOpenExisting(Games.WallMutex, out m); if (wallOn) m.Dispose(); } catch (Exception) { wallOn = false; } var z = wallOn && !live ? Screens.TryLoad(lookHome) : null; ownPages = z != null && z.AllOwn;
                // Without a USB display the page can still be turned in the window itself.
                if (wallOn && !live && clock.ElapsedMilliseconds - pickedAt > 1500) { int p = RemoteLink.Load(pageFile); p = savedTeam.Accept(p); if (p != onScreen) { bool follow = !Moved; onScreen = p; if (follow) { page = p; chosen = null; stale = true; if (editing) Rebuild(); } } } } Watch(); int turn;
            // The page was changed from elsewhere. Whoever is looking at another page here stays there. Just after a press the display may still be on its way.
            if (live && clock.ElapsedMilliseconds - pickedAt > 1500 && savedTeam.Accept(link.Page) != onScreen) { bool follow = !Moved; onScreen = savedTeam.Accept(link.Page); if (follow) { page = onScreen; chosen = null; stale = true; if (editing) Rebuild(); } }
            LeaveTeam(); if (rowFor != PageCount * 2 + (editing ? 1 : 0)) { PlaceNames(); Invalidate(); } for (int i = 0; i < names.Length; i++) if (names[i].Lit != (i == page)) { names[i].Lit = i == page; names[i].Invalidate(); } var shownTeam = editing ? teamDraft : savedTeam; bool needTeam = !Testing && shownTeam.On && page == TeamOptions.Page && !(live && !usbOff && !editing && !Moved && link.Page == page);
            if (needTeam) TeamFeed.Use(shownTeam); if (needTeam != teamPreview) { teamPreview = needTeam; if (!needTeam) TeamFeed.Stop(); nextDraw = 0; }
            var seen = picture; bool offer = !editing && Moved; if (send.Visible != offer) { send.Visible = offer; Invalidate(); }
            if (live && !usbOff && !editing && !Moved && link.Page == page)
            {
                if (clock.ElapsedMilliseconds - frontAt < 10000) Ready(); else Unready();
                link.Picture(picture); turn = link.Turn;
            }
            else
            {
                if (face == null || stale) { stale = false; if (face != null) face.Dispose(); int lit = draft.BrightnessAt(DateTime.Now); face = new Face(draft, lit); draft.PaintFlames(lit); nextDraw = 0; }
                Ready();
                if (page != TeamOptions.Page && live && editing && !Moved && shownTurn == draft.Turn && !feed.Latest.CpuLoad.HasValue && clock.ElapsedMilliseconds - fedAt < 4000) { Status(); return; }
                if (clock.ElapsedMilliseconds >= nextDraw) { nextDraw = clock.ElapsedMilliseconds + 1000; var latest = feed.Latest; CardsChanged(); if (page == TeamOptions.Page) face.CampPreview = Testing ? new TeamView(shownTeam) : TeamFeed.View; face.Draw(latest, page, picture); face.Release(page); SkySays(latest.SkyNote); }
                var f = draft.Is("flames") ? fire : null; if (page == TeamOptions.Page) face.Campfires(fire, f == null ? 3 : clock.ElapsedMilliseconds / 1000.0 * draft.Num("flame_speed") / 107.0, picture, null);
                else if (f != null) { double at = clock.ElapsedMilliseconds / 1000.0 * draft.Num("flame_speed") / 107.0; f.At(at, flames); }
                face.Burn(f == null ? null : flames, page, picture); turn = draft.Turn;
                // The same floating embers as on the screen.
                if (page != TeamOptions.Page && f != null && sparks.Length > 0) { int wide = draft.Upright ? 320 : 480; if (emberW != wide) { emberW = wide; ember = new Embers(wide, 800 - wide, sparks.Length, 7); } face.Sparks(dots, ember.Fill(clock.ElapsedMilliseconds / 1000.0 * draft.Num("flame_speed") / 107.0, dots), page, picture, sparks); Face.With(sparks, picture, seen = lively); }
            }
            var old = shot; shot = Face.FromPanel(seen, turn); if (old != null) old.Dispose(); if (turn != shownTurn) { shownTurn = turn; Place(); Invalidate(); } else Invalidate(new Rectangle(0, 0, Room, ClientSize.Height));
            if (editing) Status(); if (editing && tab == 4 && clock.ElapsedMilliseconds - listedAt > 2000 && MouseButtons == MouseButtons.None) { listedAt = clock.ElapsedMilliseconds; if (Listed() != listed) Rebuild(); } if (editing && tab == 1 && !miniLit && fire != null && grab < 0) Rebuild();      // the flames are loaded now, so the small picture gets them too
        }

        public readonly Backdrop Backing = new Backdrop(); long paintTicks; int paints;
        Color Accent { get { if (draft.Plain) return Color.FromArgb(112, 146, 214); if (draft["flame_color"] == "") return Color.FromArgb(255, 92, 26); float a, b, d; Hue.From(draft.Col("flame_color"), out a, out b, out d); return Hue.Of(a, b, 1); } }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Backing.Ensure(ClientSize, Room, Screen0, s, Accent, Icon, editing ? side.Bounds : Rectangle.Empty, draft.Plain)) { side.Invalidate(); left.Invalidate(); right.Invalidate(); open.Invalidate(); send.Invalidate(); } if (Backing.Map == null) { base.OnPaintBackground(e); return; }
            long t = System.Diagnostics.Stopwatch.GetTimestamp(); var r = Rectangle.Intersect(e.ClipRectangle, ClientRectangle); e.Graphics.CompositingMode = CompositingMode.SourceCopy; e.Graphics.DrawImage(Backing.Map, r, r, GraphicsUnit.Pixel); e.Graphics.CompositingMode = CompositingMode.SourceOver; paintTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp(); Picture(e.Graphics); paintTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; paints++;
        }
        void Picture(Graphics g)
        {
            Backing.Embers(g, clock.Elapsed.TotalSeconds); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            if (shot != null) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(shot, Screen0); }
            g.SmoothingMode = SmoothingMode.AntiAlias; if (editing) Handles(g); float cx = Room / 2f, y = Screen0.Bottom + 24 * s;
            using (var big = new Font("Segoe UI Semibold", 17)) using (var small = new Font("Segoe UI", 10.5f)) using (var mid = new StringFormat { Alignment = StringAlignment.Center }) using (var b1 = new SolidBrush(Text1)) using (var b2 = new SolidBrush(Text2))
            {
                if (!row) g.DrawString(Names[page], big, b1, cx, y, mid); float dy = y + 38 * s, gap = 20 * s;
                if (!row) for (int i = 0; i < PageCount; i++) { float r = (i == page ? 5.5f : 4) * s, x = cx + (i - (PageCount - 1) / 2f) * gap; using (var b = new SolidBrush(i == page ? Amber : Dim)) g.FillEllipse(b, x - r, dy - r, 2 * r, 2 * r); }
                string note = restartNote != null ? restartNote : editing ? "Preview. Your screen changes when you press Apply." : !live && wallOn ? Moved ? ownPages ? "Your window or monitor has a page of its own: Settings, Screens." : "Preview. Press Apply to choose this page." : "Fire Panel is running for your window or monitor." : !live ? "Preview only: Fire Panel is not running on your screen." : usbOff ? "Preview. The USB screen is turned off under Settings, Screens." : Moved ? "Preview. Your screen still shows the " + Names[onScreen] + " page." : link.Page != page ? "Sending to your screen\u2026" : link.Connected ? "Live: this is the page on your screen." : Worry() ?? Silent;
                g.DrawString(note, small, b2, cx, send.Visible ? Screen0.Top - 32 * s : dy + 13 * s, mid);      // the button takes its place under the picture
            }
        }

        protected override void Dispose(bool all)
        {
            if (all) { timer.Dispose(); if (teamPreview) TeamFeed.Stop(); if (feed != null) feed.Dispose(); if (face != null) face.Dispose(); if (shot != null) shot.Dispose(); Backing.Dispose(); link.Dispose(); }
            base.Dispose(all);
        }
    }
    static class RemoteProgram
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr kind);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        [STAThread]
        static int Main(string[] a)
        {
            bool metric = Look.Metric; Plainly.Write();
            if (a.Length == 1 && a[0] == "--window-on") { Screens z = null; for (int i = 0; i < 20 && (z = Screens.TryLoad(AppDomain.CurrentDomain.BaseDirectory)) == null; i++) Thread.Sleep(250); if (z == null) return 1; z.Window = true; z.Save(AppDomain.CurrentDomain.BaseDirectory); Screens.Run(true); return 0; }
            if (a.Length == 1 && a[0] == "--offer") { SetProcessDPIAware(); Application.EnableVisualStyles(); return RemoteForm.Offering(AppDomain.CurrentDomain.BaseDirectory); }
            bool sharp = false; if (a.Length > 0 && (a[0] == "--wall" || a[0] == "--walltry")) try { sharp = SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { } if (!sharp) SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (a.Length >= 2 && a[0] == "--smalltest") return SmallTest.Run(a[1], a.Length > 2 ? a[2] : ""); if (a.Length == 4 && a[0] == "--check") return Check(a[1], a[2], a[3]); if (a.Length >= 3 && a[0] == "--tour") return RemoteForm.Tour(a[1], a[2], a.Length > 3 ? a[3] : "");
            string home = AppDomain.CurrentDomain.BaseDirectory; if (a.Length >= 1 && a[0].StartsWith("--wall"))
            {
                var set = RemoteForm.Settings(); string where = a.Length > 1 ? a[1] : home; Pictures.Home = a[0] == "--wallshot" && a.Length > 4 ? a[4] : where; Sensors.PlaceFile = Path.Combine(where, Places.FileName); var usual = new Look(set); string v; string net = set.TryGetValue("network", out v) ? v : "";
                if (a[0] == "--wallshot") return WallHost.Shot(a[1], a[2], int.Parse(a[3]), Look.Load(a[4], usual), a[5]); if (a[0] == "--walltry" && a.Length > 3) Displays.Pretend = a.Skip(3).Select((x, n) => { var q = x.Split((char)120); return new Display { Id = "pretend" + n, Gdi = "pretend" + n, Name = "Screen " + (n + 1), Area = new Rectangle(-9000 + n * 2000, 0, int.Parse(q[0]), int.Parse(q[1])), Main = n == 0 }; }).ToList(); if (a[0] == "--walltry") return WallHost.Try(where, net, usual, int.Parse(a[2]));
                using (var only = new Mutex(false, @"Local\FirePanelWall")) { bool mine; try { mine = only.WaitOne(5000); } catch (AbandonedMutexException) { mine = true; } if (mine) try { Stamina.On(System.Diagnostics.ProcessPriorityClass.AboveNormal, 60); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); Sitter.QuickCrash(delegate (string s) { File.AppendAllText(Path.Combine(home, "panel.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + "\r\n"); }); Sensors.Helpers(); using (new Mutex(false, Games.WallMutex)) { var host = new WallHost(where, net, usual); if (!host.Over) Application.Run(host); } } finally { only.ReleaseMutex(); } } return 0;
            }
            if (a.Length == 0 && Updater.On) Updater.Heal(home);      // an update that was cut off
            bool first;
            using (new Mutex(true, @"Local\FirePanelRemoteWindow", out first))
            {
                if (!first)      // already open: bring that window forward
                {
                    int me = System.Diagnostics.Process.GetCurrentProcess().Id;
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName))
                        if (p.Id != me && p.MainWindowHandle != IntPtr.Zero) { if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
                    return 0;
                }
                Application.Run(new RemoteForm(RemoteLink.Name, AppDomain.CurrentDomain.BaseDirectory));
            }
            return 0;
        }

        // Presses the arrows like a person would and writes down what the display did.
        static int Check(string link, string file, string keys)
        {
            var form = new RemoteForm(link, AppDomain.CurrentDomain.BaseDirectory) { Testing = true, StartPosition = FormStartPosition.Manual, Location = new Point(-6000, 100), ShowInTaskbar = false }; var notes = new List<string>(); int at = -1, bad = 0, want = 0, screen = 0; var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += delegate
            {
                if (at >= 0) { if (form.PageNow != want || form.Live && form.ScreenNow != screen || form.Offers != (want != screen)) bad++; notes.Add((at == 0 ? "start" : keys[at - 1].ToString()) + " page " + form.PageNow + (form.PageNow == want ? "" : " WRONG, expected " + want) + ", screen " + form.ScreenNow + (form.ScreenNow == screen ? "" : " WRONG, expected " + screen) + (form.Offers ? ", button" : ", no button") + (form.Live ? " live" : " preview")); }
                else screen = want = form.PageNow;
                if (++at > keys.Length) { using (var b = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(file); } notes.Add("stray keys: " + form.Strays); File.WriteAllLines(file + ".txt", notes.ToArray()); t.Stop(); form.Close(); return; }
                if (at > 0) { int by = keys[at - 1] == 'L' ? -1 : 1, times = keys[at - 1] == 'F' ? 7 : keys[at - 1] == 'A' ? 0 : 1; for (int i = 0; i < times; i++) { want = (want + by + form.PageCount) % form.PageCount; form.Turn(by); } if (times == 0) { screen = want; form.ApplyPage(); } }
            };
            t.Start(); Application.Run(form); return bad == 0 ? 0 : 4;
        }
    }
}


