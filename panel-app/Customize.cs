// The Customize part of the remote: moving and resizing boxes on the preview, and the settings beside it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PanelApp
{
    sealed partial class RemoteForm
    {
        readonly Look normal; Look saved, draft; bool editing, stale; string chosen; readonly Stack<string> before = new Stack<string>();
        Panel side, body; Push open, apply, undo, reset; Label state; readonly Push[] tabs = new Push[10]; int tab = 1; long sentAt = -100000; string readBox = "disk"; string trouble;
        static readonly string[] TabNames = { "Layout", "Style", "Flames", "Readings", "Screens", "Colors", "Movement", "Weather", "Picture", "More", "AI team" }, Symbols = { "\uF0E2", "\uE771", "\uECAD", "\uE9D9", "\uE7F4", "\uE790", "\uEC4A", "\uE753", "\uE706", "\uE712" };
        static readonly string[] About = { "Choose which boxes you see, where they are and how large.", "Choose moving flames or a plain look, and the shape of the boxes.", "Show or hide the flames, and pick their color and brightness.", "Choose what each box shows, and which drive.", "Choose which screens show Fire Panel, and what each one shows.", "Change all colors with one click, or pick your own.", "How fast and how smoothly the flames move.", "Your city, the units and the clock.", "Brightness, and which way up the picture is.", "Restart the USB screen, see its health, save your looks.", "Choose up to four programs. These choices stay on this PC, separate from saved looks." };
        static readonly int[] Order = { 1, 5, 2, 6, 0, 3, 7, 4, 8, 9 };      // two rows, from left to right
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
        int P(double v) { return (int)Math.Round(v * s); }

        sealed class Quiet : Panel { public Quiet() { DoubleBuffered = true; } protected override Point ScrollToControl(Control c) { return DisplayRectangle.Location; } }      // does not jump when something in it is clicked

        void BuildSide()
        {
            open = new Push { Text = "Settings", Strong = true, Font = new Font("Segoe UI Semibold", 10) }; open.Click += delegate { Edit(!editing); }; Controls.Add(open);
            side = new Quiet { BackColor = Skin.Side, Visible = false, Width = P(430) }; Controls.Add(side);
            side.Paint += (o, e) =>
            {
                var g = e.Graphics; if (Backing.Map != null) Backing.Under(g, side); g.SmoothingMode = SmoothingMode.AntiAlias; var r = new RectangleF(1, 1, side.Width - 3, side.Height - 3); using (var p = Skin.Round(r, 28 * s)) { using (var b = new SolidBrush(Skin.Side)) g.FillPath(b, p); using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 2, 2), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(170, Accent), 90f)) using (var pen = new Pen(b, 1.3f * s)) g.DrawPath(pen, p); }
                using (var pen = new Pen(Color.FromArgb(56, 54, 62))) g.DrawLine(pen, P(16), side.Height - P(90), side.Width - P(16), side.Height - P(90));
            };            foreach (int i in Order) { int n = i; tabs[i] = new Push { Text = TabNames[i], Symbol = Symbols[i] }; tabs[i].Click += delegate { tab = n; Rebuild(); }; side.Controls.Add(tabs[i]); }
            body = new Quiet { AutoScroll = false, BackColor = Skin.Side, Font = new Font("Segoe UI", 10) }; body.HandleCreated += delegate { try { SetWindowTheme(body.Handle, "DarkMode_Explorer", null); } catch (Exception) { } }; side.Controls.Add(body);
            state = new Label { ForeColor = Text2, TextAlign = ContentAlignment.MiddleLeft }; side.Controls.Add(state);
            apply = new Push { Text = "Apply to screen", Strong = true, Font = new Font("Segoe UI Semibold", 10.5f) }; apply.Click += delegate { Apply(); }; side.Controls.Add(apply);
            undo = new Push { Text = "Undo" }; undo.Click += delegate { Undo(); }; side.Controls.Add(undo);
            reset = new Push { Text = "Back to default" }; reset.Click += delegate { Default(); }; side.Controls.Add(reset);
        }

        void PlaceSide()
        {
            // A card of its own that keeps clear of every edge. In a large window it stays a comfortable size, in the middle of the height and nearer to the picture.
            int bar = P(56), w = P(430), m = P(14), gap = P(5), high = Math.Max(P(300), Math.Min(P(860), ClientSize.Height - bar - 2 * P(10))), far = Math.Max(P(24), Math.Min(P(200), (ClientSize.Width - P(1500)) / 2));
            side.SetBounds(ClientSize.Width - far - w, bar + Math.Max(P(8), (ClientSize.Height - bar - high) / 2), w, high); int tw = (w - 2 * m - 4 * gap) / 5;
            for (int i = 0; i < 10; i++) tabs[Order[i]].SetBounds(m + i % 5 * (tw + gap), P(12) + i / 5 * P(51), tw, P(46));
            int foot = high - P(90); body.SetBounds(P(6), P(120), w - P(12), Math.Max(P(50), foot - P(122))); state.SetBounds(m, foot + P(5), w - 2 * m, P(26)); apply.SetBounds(m, foot + P(34), P(186), P(42)); undo.SetBounds(m + P(193), foot + P(34), P(76), P(42)); reset.SetBounds(m + P(276), foot + P(34), w - 2 * m - P(276), P(42));
            if (editing && madeFor != body.ClientSize.Height && !fitting && IsHandleCreated) { fitting = true; BeginInvoke(new Action(delegate { fitting = false; if (madeFor != body.ClientSize.Height) Rebuild(); })); }      // another size of the window: everything has to fit again
        }
        void Edit(bool on)
        {
            if (!on && Dirty) { if (!AskFirst()) return; }
            editing = on; side.Visible = on; open.Text = on ? "Close" : "Settings"; if (on) tab = 1; chosen = null; stale = true; before.Clear();
            var least = Screen.FromControl(this).WorkingArea; if (!Testing) MinimumSize = on ? new Size(Math.Min(least.Width, P(1000)), Math.Min(least.Height, P(740))) : new Size(P(560), P(400));      // with the settings open there is always room for all of them
            if (WindowState == FormWindowState.Normal && !Testing)
            {
                var area = Screen.FromControl(this).WorkingArea; int extra = Width - ClientSize.Width, bar = Height - ClientSize.Height, w = Math.Min(area.Width, (int)((on ? 1420 : 960) * s) + extra), h = Math.Min(area.Height, (int)((on ? 840 : 680) * s) + bar);
                SetBounds(Math.Max(area.X, Math.Min(area.Right - w, Left - (w - Width) / 2)), Math.Max(area.Y, Math.Min(area.Bottom - h, Top - (h - Height) / 2)), w, h);
            }
            Place(); if (on) Rebuild(); Invalidate();
        }

        // Asks what to do with changes that are not on the screen yet. False: stay.
        bool AskFirst()
        {
            if (Testing) { Drop(); return true; }
            var a = MessageBox.Show(this, "Put your changes on the screen first?", "Fire Panel Remote", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (a == DialogResult.Cancel) return false; if (a == DialogResult.Yes) return Apply(); Drop(); return true;
        }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing && editing && Dirty && !AskFirst()) e.Cancel = true; if (!e.Cancel) Recollect(); base.OnFormClosing(e); }

        // There is one kind of flames, the best one (fire.loop). The owner wants no older kind to choose, so a look that still names a file is freed from it.
        static Look Best(Look l) { l["flame_file"] = ""; return l; }
        // ---- changing
        // Every setting waits for Apply, also the weather place and the monitors, which are kept in files of their own. (Owner, 28 December 2026.)
        string newPlace, newMode, newCount, pendingOwn; Screens wall;      // null: not changed
        bool Dirty { get { return teamDraft.Text() != savedTeam.Text() || pendingOwn != null || !draft.Same(saved) || newPlace != null || newMode != null || newCount != null || wall != null; } }
        void Drop() { teamDraft = savedTeam.Copy(); draft = saved.Copy(); pendingOwn = newPlace = newMode = newCount = null; wall = null; }
        string Snap() { return draft.Text() + "\u0001" + newPlace + "\u0001" + ((wall ?? wallFrom) == null ? "" : (wall ?? wallFrom).Text()) + "\u0001" + newMode + "\u0001" + newCount + "\u0001" + pendingOwn + "\u0001" + teamDraft.Text(); }
        void Remember() { string t = Snap(); if (before.Count == 0 || before.Peek() != t) before.Push(t); }
        // Somebody else changed the screens meanwhile, for example closed the window by hand. That goes into every remembered step, so an Undo never takes it back.
        void Rebase(Screens was, Screens now) { if (was == null || was.Same(now)) return; var all = before.ToArray(); before.Clear(); for (int i = all.Length - 1; i >= 0; i--) { var x = all[i].Split((char)1); if (x[2] != "") x[2] = Screens.Merge(was, now, Screens.Read(x[2])).Text(); before.Push(string.Join("\u0001", x)); } }
        void Change(Action what) { Remember(); what(); stale = true; Status(); }
        void Undo() { string now = Snap(); while (before.Count > 0) { string t = before.Pop(); if (t == now) continue; var x = t.Split((char)1); draft.Take(x[0]); teamDraft = x.Length > 6 ? TeamOptions.Read(x[6]) : savedTeam.Copy(); newPlace = x[1] == "" ? null : x[1]; if (x[2] != "") wall = Screens.Read(x[2]); /* else no screen had been changed yet, and it is as it was */ if (wall != null && wallFrom != null && wall.Same(wallFrom)) wall = null; newMode = x[3] == "" ? null : x[3]; newCount = x[4] == "" ? null : x[4]; pendingOwn = x.Length > 5 && x[5] != "" ? x[5] : null; chosen = null; townNote = null; break; } stale = true; if (tab == 10) ShowTeam(); Rebuild(); }
        bool Apply() { if (!SaveLook()) return false; SendPage(); if (editing && (tab == 10 || tab == 4)) Rebuild(); return true; }
        bool SaveLook()
        {
            try { if (newPlace != null) { Places.Save(PlaceFile, newPlace); newPlace = null; townNote = null; skyLast = null; } if (newMode != null || newCount != null) { if (!Updater.Choose(lookHome, "mode", newMode, "count", newCount)) throw new IOException("the choice for new versions could not be saved"); newMode = newCount = null; } SaveWall(); SaveOwn(); bool teamChanged = teamDraft.Text() != savedTeam.Text();
                if (teamChanged) { try { teamDraft.Save(lookHome); } catch (Exception) { throw new IOException("the AI team choices could not be saved"); } }
                try { draft.Save(lookFile); } catch (Exception) { if (teamChanged) try { savedTeam.Save(lookHome); } catch (Exception) { } throw; }
                if (teamChanged)
                {
                    bool leaving = savedTeam.On && !teamDraft.On; savedTeam = teamDraft.Copy();
                    if (teamPreview) { TeamFeed.Stop(); teamPreview = false; }
                    if (leaving && (page == TeamOptions.Page || onScreen == TeamOptions.Page)) { page = 0; chosen = null; if (onScreen == 0) RemoteLink.Save(pageFile, 0); }
                    stale = true; nextDraw = 0; Invalidate();
                } saved = draft.Copy(); pendingOwn = null; sentAt = clock.ElapsedMilliseconds; trouble = null; Status(); return true; }
            catch (Exception e) { trouble = "Could not save: " + e.Message; Status(); return false; }
        }
        string OwnFile { get { return Path.Combine(lookHome, "layout-own.ini"); } }
        void SaveOwn()
        {
            string text = pendingOwn;
            if (text == null && draft.ReadyIndex() != Look.OwnLayout && saved.ReadyIndex() == Look.OwnLayout) text = saved.MainText();
            if (text != null && Look.LayoutOf(text) == Look.OwnLayout) Look.Put(OwnFile, text);
        }
        void PickLayout(int n)
        {
            if (page != 0 || draft.Upright || n < 0 || n > Look.OwnLayout) { Later(); return; }
            string current = draft.MainText(); int was = Look.LayoutOf(current);
            if (n == was) return;
            string target;
            if (n == Look.OwnLayout)
            {
                try
                {
                    target = pendingOwn;
                    if (target == null && saved.ReadyIndex() == Look.OwnLayout) target = saved.MainText();
                    if (target == null)
                    {
                        if (!File.Exists(OwnFile)) { trouble = "Make your own layout first, then choose another one."; Status(); Later(); return; }
                        target = Look.Take_(OwnFile);
                    }
                    var test = new Look(); if (target.Length > 100000) throw new InvalidDataException(); test.Take(target);
                    if (test.MainText() != target || test.ReadyIndex() != Look.OwnLayout) throw new InvalidDataException();
                }
                catch (Exception) { trouble = "Your own layout could not be opened."; Status(); Later(); return; }
            }
            else target = Look.LayoutText(n);
            Change(delegate {
                if (was == Look.OwnLayout) pendingOwn = current;
                draft.UseMain(target); chosen = null; trouble = null;
            });
            Later();
        }

        // One press from any tab: everything as it was at the start. Like every other change it waits for Apply, and Undo takes it back. Saved looks stay.
        void Default() { Change(delegate { draft = draft.Fresh(); teamDraft = new TeamOptions(); }); chosen = null; Rebuild(); }

        void Status()
        {
            bool same = !Dirty; string t; Color c = Text2;
            if (trouble != null) { t = trouble; c = Skin.Red; } else if (live && link.Elsewhere(lookHome)) { t = "This is a second copy. It does not change your screen."; c = Skin.Red; }
            else if (!same) { t = Overlap() ? "Some boxes overlap. Not on the screen yet." : draft.LowestContrast() < 3 ? "Some text is hard to read with these colors." : "Changes are not on the screen yet."; c = Amber; }
            else if (Moved && wallOn && !live) { t = "This page is not chosen yet."; c = Amber; } else if (Moved) { t = "Your screen still shows the " + Names[onScreen] + " page."; c = Amber; }
            else if (!live && wallOn) t = "\u2713  Saved. Your window or monitor follows."; else if (!live) t = "Saved. It shows when Fire Panel runs."; else if (usbOff) t = "Saved. The USB screen is turned off."; else if (link.Mark == saved.Mark) t = "\u2713  This is what your screen shows.";
            else t = clock.ElapsedMilliseconds - sentAt < 8000 ? "Sending to the screen\u2026" : "The screen has not taken it over yet.";
            if (state.Text != t) state.Text = t; if (state.ForeColor != c) state.ForeColor = c; bool can = !same || Moved; if (apply.Enabled != can) apply.Enabled = can; bool any = before.Count > 0; if (undo.Enabled != any) undo.Enabled = any; bool own = !draft.Same(normal) || teamDraft.Text() != new TeamOptions().Text(); if (reset.Enabled != own) reset.Enabled = own;
        }
        bool Overlap() { var b = draft.BoxesShown(page); for (int i = 0; i < b.Length; i++) for (int j = 0; j < i; j++) if (b[i].IntersectsWith(b[j])) return true; return false; }

        // ---- the boxes on the preview
        Rectangle grabBox; Point grabAt; int grab = -1;      // 0 to 3 a corner, 4 the whole box
        float Zoom { get { return Screen0.Width / (float)Math.Max(1, PicW); } }
        RectangleF OnWindow(Rectangle b) { float k = Zoom; return new RectangleF(Screen0.X + b.X * k, Screen0.Y + b.Y * k, b.Width * k, b.Height * k); }
        static PointF Corner(RectangleF r, int n) { return new PointF(n % 2 == 0 ? r.Left : r.Right, n < 2 ? r.Top : r.Bottom); }

        void Handles(Graphics g)
        {
            if (shownTurn != draft.Turn) return; var ids = Look.Boxes(page).Where(id => draft.Shown(page, id)).ToArray();
            foreach (var id in ids)
            {
                var box = draft.Box(page, id); var r = OnWindow(box); bool me = id == chosen, bad = ids.Any(o => o != id && draft.Box(page, o).IntersectsWith(box)); if (tab != 0 && !me && !bad) continue;
                using (var pen = new Pen(bad ? Skin.Red : me ? Color.White : Color.FromArgb(150, 255, 255, 255), (me ? 2 : 1) * s) { DashStyle = me ? DashStyle.Solid : DashStyle.Dash }) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                if (me) for (int n = 0; n < 4; n++) { var c = Corner(r, n); float k = 5 * s; g.FillRectangle(Brushes.White, c.X - k, c.Y - k, 2 * k, 2 * k); using (var pen = new Pen(Amber, 1.5f * s)) g.DrawRectangle(pen, c.X - k, c.Y - k, 2 * k, 2 * k); }
            }
            Guides(g);
        }

        int Hit(Point p, out string id)
        {
            id = chosen; if (chosen != null && draft.Shown(page, chosen)) { var r = OnWindow(draft.Box(page, chosen)); for (int n = 3; n >= 0; n--) { var c = Corner(r, n); if (Math.Abs(c.X - p.X) < 11 * s && Math.Abs(c.Y - p.Y) < 11 * s) return n; } }
            foreach (var o in Look.Boxes(page).Reverse()) if (draft.Shown(page, o) && OnWindow(draft.Box(page, o)).Contains(p)) { id = o; return 4; } id = null; return -1;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (!editing || e.Button != MouseButtons.Left || !Screen0.Contains(e.Location) && chosen == null) return; ActiveControl = null; string id; grab = Hit(e.Location, out id);
            if (id != chosen) { chosen = id; if (tab == 3 && id != null) readBox = id; Rebuild(); } if (grab >= 0) { Remember(); grabAt = e.Location; grabBox = draft.Box(page, id); } Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (!editing) return; if (grab < 0) { string id; int h = Hit(e.Location, out id); Cursor = h == 4 ? Cursors.SizeAll : h == 0 || h == 3 ? Cursors.SizeNWSE : h > 0 ? Cursors.SizeNESW : Cursors.Default; return; }
            int dx = (int)Math.Round((e.X - grabAt.X) / Zoom), dy = (int)Math.Round((e.Y - grabAt.Y) / Zoom); if (Math.Abs(e.X - grabAt.X) + Math.Abs(e.Y - grabAt.Y) < 4 * s && draft.Box(page, chosen) == grabBox) return; var b = grabBox; bool free = !assist || (ModifierKeys & Keys.Alt) != 0; var others = Others(); var area = new Size(draft.W, draft.H); double reach = Math.Max(5, Math.Min(10, 13 * s / Zoom));      // so near on the monitor, however large the picture is
            if (grab == 4) { b.X += dx; b.Y += dy; if (!free) b = Align.Move(b, others, area, reach); }
            else
            {
                int l = b.Left, t = b.Top, r = b.Right, o = b.Bottom; if (grab % 2 == 0) l = Math.Min(l + dx, r - Look.LeastW); else r = Math.Max(r + dx, l + Look.LeastW); if (grab < 2) t = Math.Min(t + dy, o - Look.LeastH); else o = Math.Max(o + dy, t + Look.LeastH);
                if (!free) { var q = Align.Resize(Rectangle.FromLTRB(l, t, r, o), others, area, grab, reach); l = q.Left; t = q.Top; r = q.Right; o = q.Bottom; } l = Math.Max(0, l); t = Math.Max(0, t); r = Math.Min(draft.W, r); o = Math.Min(draft.H, o); b = Rectangle.FromLTRB(l, t, r, o);
            }
            draft.Put(page, chosen, b); stale = true; Status(); Invalidate(new Rectangle(0, 0, Room, ClientSize.Height));
        }
        bool assist = true; string kept; long guidesUntil = -1;      // placement help
        Rectangle[] Others() { return Look.Boxes(page).Where(id => id != chosen && draft.Shown(page, id)).Select(id => draft.Box(page, id)).ToArray(); }
        // Thin lines while a box is moved: what it is in line with, and the spaces that fit.
        void Guides(Graphics g)
        {
            if (!assist || chosen == null || !draft.Shown(page, chosen) || grab < 0 && clock.ElapsedMilliseconds > guidesUntil || grab >= 0 && draft.Box(page, chosen) == grabBox) return; float k = Zoom, more = 9 * s;
            using (var under = new Pen(Color.FromArgb(150, 0, 0, 0), 4 * s)) using (var pen = new Pen(Color.FromArgb(76, 217, 255), 1.8f * s)) foreach (var l in Align.Lines(draft.Box(page, chosen), Others(), new Size(draft.W, draft.H)))
            {
                float at = (l.Upright ? Screen0.X : Screen0.Y) + l.At * k, from = (l.Upright ? Screen0.Y : Screen0.X) + l.From * k, to = (l.Upright ? Screen0.Y : Screen0.X) + l.To * k; if (!l.Gap) { from -= more; to += more; }
                foreach (var one in new[] { under, pen }) { if (l.Upright) g.DrawLine(one, at, from, at, to); else g.DrawLine(one, from, at, to, at); if (l.Gap) foreach (float end in new[] { from, to }) if (l.Upright) g.DrawLine(one, at - 6 * s, end, at + 6 * s, end); else g.DrawLine(one, end, at - 6 * s, end, at + 6 * s); }
            }
        }
        void Straighten()
        {
            var ids = Look.Boxes(page).Where(id => draft.Shown(page, id)).ToArray(); var now = Align.Tidy(ids.Select(id => draft.Box(page, id)).ToArray(), new Size(draft.W, draft.H), 10); Change(delegate { for (int i = 0; i < ids.Length; i++) draft.Put(page, ids[i], now[i]); });
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (grab >= 0) { grab = -1; if (editing) { Rebuild(); Invalidate(); } } }

        bool Nudge(Keys k)
        {
            int dx = k == Keys.Left ? -1 : k == Keys.Right ? 1 : 0, dy = k == Keys.Up ? -1 : k == Keys.Down ? 1 : 0; if (k == Keys.Escape) { chosen = null; Rebuild(); return true; } if (k == Keys.Delete) { string id = chosen; chosen = null; Change(delegate { draft.Show(page, id, false); }); Rebuild(); return true; }
            if (dx == 0 && dy == 0) return false; Change(delegate { var b = draft.Box(page, chosen); b.Offset(dx, dy); draft.Put(page, chosen, b); }); guidesUntil = clock.ElapsedMilliseconds + 1500; if (tab == 0 && page == 0 && !draft.Upright) Later(); return true;
        }

        // ---- the settings
        // Every group of settings is a card with a title. Every setting has its name, and below it in small letters what it does.
        // Nothing may hide below the edge (the owner, 28 December 2026): when a tab is too tall for the window, its rows and letters get a little smaller until all of it fits.
        int at, top, madeFor = -1, madeTab = -1; bool filling, fitting; float fit = 1; Quiet group; readonly ToolTip tips = new ToolTip(); static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        Font Sized(string family, float size) { size = (float)Math.Round(size * fit * 10) / 10; string k = family + size; Font f; if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(family, size); return f; }
        Font SmallFont { get { return Sized("Segoe UI", 9); } } Font HeadFont { get { return Sized("Segoe UI Semibold", 12); } } int Q(double v) { return (int)Math.Round(v * s * fit); }
        T Add<T>(T c, int x, int w, int h) where T : Control
        {
            var typed = c as TextBox; Control outer = c; if (typed != null) outer = new Quiet { BackColor = Skin.Card, Name = "field" };
            if (group == null) outer.SetBounds(P(x + 15), Q(at), P(w), Q(h)); else outer.SetBounds(P(x + 7), Q(at) - Q(top), P(w), Q(h)); (group ?? body).Controls.Add(outer); if (typed != null) Seat(typed, outer); return c;
        }
        // A text field looks like the other controls, and its text sits in the middle of its height. Windows puts it at the top.
        void Seat(TextBox t, Control f)
        {
            t.BorderStyle = BorderStyle.None; f.Cursor = Cursors.IBeam; f.Controls.Add(t); int h = t.PreferredHeight; t.SetBounds(P(9), Math.Max(1, (f.Height - h) / 2), f.Width - P(18), h); f.MouseDown += delegate { t.Focus(); }; t.GotFocus += delegate { f.Invalidate(); }; t.LostFocus += delegate { f.Invalidate(); };
            f.Paint += (o, e) => { var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Skin.Round(new RectangleF(1, 1, f.Width - 3, f.Height - 3), 12 * s)) { using (var b = new SolidBrush(Skin.Field)) g.FillPath(b, p); using (var pen = new Pen(t.Focused ? Skin.Amber : Skin.Dim, s)) g.DrawPath(pen, p); } };
        }
        void Head(string t, string help = null)
        {
            Shut(); top = at; var q = group = new Quiet { BackColor = Skin.Card, Name = "group" }; body.Controls.Add(q); q.Paint += (o, e) => { var g = e.Graphics; g.Clear(Skin.Side); g.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Skin.Round(new RectangleF(0.5f, 0.5f, q.Width - 1.5f, q.Height - 1.5f), 20 * s)) { using (var b = new SolidBrush(Skin.Card)) g.FillPath(b, p); using (var pen = new Pen(Color.FromArgb(58, 55, 65), s)) g.DrawPath(pen, p); } };
            at += 9; Add(new Label { Text = t, ForeColor = Amber, Font = HeadFont }, 12, 360, 25); at += 28; if (help != null) Note(help);
        }
        void Shut() { if (group == null) return; at += 5; group.SetBounds(P(8), Q(top), P(402), Q(at) - Q(top)); group = null; at += 9; }
        void Note(string t)
        {
            int high = TextRenderer.MeasureText(t, SmallFont, new Size(P(361), 2000), TextFormatFlags.WordBreak).Height; int h = (int)Math.Ceiling(high / (s * fit)) + 1; Add(new Label { Text = t, ForeColor = Text2, Font = SmallFont }, 12, 362, h); at += h + 6;
        }
        void Button(string t, int x, int w, Action what) { var b = Add(new Push { Text = t }, x, w, 34); b.Click += delegate { what(); }; }
        void Switch(string t, string key, string help) { var f = Add(new Flip { Text = t, On = draft.Is(key), Name = key }, 14, 360, 30); f.Changed += delegate { Change(delegate { draft.Put(key, f.On); }); Later(); }; at += 31; if (help != null) Note(help); else at += 4; }
        Slide Slider(string t, string key, int min, int max, int step, Func<int, string> say, string help)
        {
            var c = Add(new Slide { Text = t, Min = min, Max = max, Step = step, Value = Math.Max(min, Math.Min(max, draft.Num(key))), Say = say, Name = key }, 14, 360, 50); c.Begin += delegate { Remember(); }; c.Moved += delegate { draft.Put(key, c.Value); stale = true; Status(); }; at += 53; if (help != null) Note(help); return c;
        }
        // Two colors in a row: name and color. What it colors is told when the mouse rests on it.
        void Colours(params string[][] list)
        {
            Action<Color> seen = null; for (int i = 0; i < list.Length; i++)
            {
                string key = list[i][1]; int y = at, x = i % 2 * 186; at = y + i / 2 * 36; var name = Add(new Label { Text = list[i][0], ForeColor = Text1, TextAlign = ContentAlignment.MiddleLeft }, 12 + x, 116, 30); var b = Add(new Push { Swatch = draft[key] == "" ? Color.FromArgb(243, 152, 44) : draft.Col(key), AccessibleName = list[i][0], Name = key, Lit = opened == key }, 130 + x, 54, 30); at = y;
                tips.SetToolTip(name, list[i][2]); tips.SetToolTip(b, list[i][2]); b.Click += delegate { Unfold(key); }; if (opened == key) seen = c => { b.Swatch = c; b.Invalidate(); };
            }
            at += (list.Length + 1) / 2 * 36 + 4; if (seen != null) Custom(opened, seen);
        }
        // The own color: a graph, a rainbow slider and the color code. It opens under the color that was clicked, one at a time.
        string opened; float lastTone; Graph graph;
        void Unfold(string key)
        {
            opened = opened == key ? null : key; Later();
        }
        void Custom(string key, Action<Color> seen)
        {
            // Flames always use the full color, and how dark they are is their own brightness setting. So up and down in the graph moves that one.
            bool fire = key == "flame_color"; float tone, sat, val; Hue.From(draft[key] == "" ? Color.FromArgb(243, 152, 44) : draft.Col(key), out tone, out sat, out val); if (fire) val = draft.Num("flame_light") / 100f; if (sat == 0 || val == 0) tone = lastTone;
            var field = graph = Add(new Graph { Tone = tone, Sat = sat, Val = val, Low = fire ? 0.3f : 0, Name = "graph", AccessibleName = "Color graph" }, 14, 360, 112); at += 118; var bar = Add(new Rainbow { Tone = tone, Name = "tone", AccessibleName = "Color slider" }, 14, 360, 24); at += 32;
            Add(new Label { Text = "Color code", ForeColor = Text2, TextAlign = ContentAlignment.MiddleLeft }, 14, 100, 26); var code = Add(new TextBox { MaxLength = 7, CharacterCasing = CharacterCasing.Upper, BackColor = Skin.Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle, Name = "code", AccessibleName = "Color code" }, 118, 90, 26); at += 32; bool busy = false;
            Func<Color> now = () => Hue.Of(field.Tone, field.Sat, field.Val); Action write = delegate { busy = true; code.Text = "#" + Look.Hex(now()); busy = false; }; write();
            Action put = delegate { lastTone = field.Tone; if (fire) { draft.Put(key, Hue.Of(field.Tone, field.Sat, 1)); draft.Put("flame_light", (int)Math.Round(field.Val * 100)); } else draft.Put(key, now()); seen(now()); stale = true; Status(); };
            field.Begin += delegate { Remember(); }; field.Moved += delegate { put(); write(); }; bar.Begin += delegate { Remember(); }; bar.Moved += delegate { field.Tone = bar.Tone; field.Invalidate(); put(); write(); };
            code.TextChanged += delegate
            {
                string v = code.Text.TrimStart('#'); int n; if (busy || filling || v.Length != 6 || !int.TryParse(v, System.Globalization.NumberStyles.AllowHexSpecifier, null, out n)) return; Remember();
                float a, b, d; Hue.From(Color.FromArgb(n >> 16 & 255, n >> 8 & 255, n & 255), out a, out b, out d); if (b > 0 && d > 0) field.Tone = bar.Tone = Math.Min(359, a); field.Sat = b; field.Val = Math.Max(field.Low, d); field.Invalidate(); bar.Invalidate();
                put(); if (!fire) { draft[key] = v; seen(draft.Col(key)); Status(); }
            };
        }
        Pick Choice(string t, IList<object> items, int pick, Action<int> picked)
        {
            if (t != null) { Add(new Label { Text = t, ForeColor = Text1, TextAlign = ContentAlignment.MiddleLeft }, 12, 124, 30); }
            var c = new Pick { Index = Math.Max(0, Math.Min(items.Count - 1, pick)), Name = "choice" + at, AccessibleName = t }; c.Items.AddRange(items); Add(c, t == null ? 14 : 138, t == null ? 360 : 236, 30); c.Picked += delegate { picked(c.Index); }; at += 37; return c;
        }
        // Built again a moment later, because the control that was just used is still busy.
        void Later() { if (IsHandleCreated) BeginInvoke(new Action(Rebuild)); }

        // On a short laptop screen, keep complete rows together on numbered sheets.
        // Changing sheets only changes visibility, so typing and choices survive.
        int sheet, sheetCount;
        void ShortSettings(int room)
        {
            var roots = body.Controls.Cast<Control>().ToArray();
            var rows = new List<Control>();
            foreach (var root in roots)
            {
                if (root.Name != "group") { rows.Add(root); continue; }
                foreach (Control child in root.Controls.Cast<Control>().ToArray())
                {
                    var location = new Point(root.Left + child.Left, root.Top + child.Top);
                    child.Parent = body; child.Location = location; rows.Add(child);
                }
                root.Dispose();
            }
            var sheets = new List<Quiet>(); int start = 0, bottom = 0, available = room - P(34);
            foreach (var row in rows.GroupBy(c => c.Top).OrderBy(g => g.Key).ToArray())
            {
                int height = row.Max(c => c.Height);
                if (sheets.Count == 0 || row.Key - start + height > available)
                {
                    start = row.Key; bottom = 0;
                    var panel = new Quiet { Name = "sheet", BackColor = Skin.Card, Visible = false };
                    panel.SetBounds(0, 0, body.ClientSize.Width, available); body.Controls.Add(panel); sheets.Add(panel);
                }
                int y = Math.Max(bottom, row.Key - start);
                foreach (var c in row) { int x = c.Left; c.Parent = sheets[sheets.Count - 1]; c.Location = new Point(x, y); }
                bottom = y + height;
            }
            sheetCount = sheets.Count; if (sheetCount == 0) return;
            sheet = Math.Min(Math.Max(0, sheet), sheetCount - 1);
            var previous = new Push { Text = "Previous", Name = "sheetPrevious" }; var next = new Push { Text = "Next", Name = "sheetNext" };
            var number = new Label { ForeColor = Text1, TextAlign = ContentAlignment.MiddleCenter, Name = "sheetNumber" };
            previous.SetBounds(P(12), room - P(30), P(124), P(28)); next.SetBounds(P(282), room - P(30), P(124), P(28)); number.SetBounds(P(142), room - P(30), P(134), P(28));
            body.Controls.AddRange(new Control[] { previous, number, next });
            Action show = delegate { for (int j = 0; j < sheets.Count; j++) sheets[j].Visible = j == sheet; previous.Enabled = sheet > 0; next.Enabled = sheet + 1 < sheets.Count; number.Text = (sheet + 1) + " of " + sheets.Count; };
            previous.Click += delegate { if (sheet > 0) { sheet--; show(); } }; next.Click += delegate { if (sheet + 1 < sheets.Count) { sheet++; show(); } }; show();
        }

        void Rebuild()
        {
            if (side == null || !editing) return; filling = true; body.SuspendLayout(); int room = madeFor = body.ClientSize.Height; if (madeTab != tab) sheet = 0; madeTab = tab; sheetCount = 1; if (body.AutoScroll) { body.AutoScrollPosition = Point.Empty; body.AutoScroll = false; body.AutoScrollMinSize = Size.Empty; } fit = 1;
            // All rows fit together at normal sizes. On a short screen retain readable letters.
            float least = ClientSize.Height < P(640) ? 0.75f : 0.5f; for (int go = 0; go < 8; go++) { Build(); int need = Q(at); if (need <= room || fit <= least) break; fit = Math.Max(least, fit * Math.Min(0.985f, (float)room / need)); }
            if (Q(at) > room) ShortSettings(room); else sheet = 0;
            for (int i = 0; i < tabs.Length; i++) { tabs[i].Lit = i == tab || i == 1 && tab == 10; if (i == 2) { tabs[i].Text = draft.Plain ? "Background" : TabNames[2]; tabs[i].Symbol = draft.Plain ? "\uEB9F" : Symbols[2]; } tabs[i].Invalidate(); } body.ResumeLayout(); filling = false; Status(); Invalidate();
        }
        void Build()
        {
            tips.RemoveAll(); skyNote = null; var old = body.Controls.Cast<Control>().ToArray(); body.Controls.Clear(); foreach (var c in old) c.Dispose(); body.Font = Sized("Segoe UI", 10); at = 2; group = null; Note(tab == 2 && draft.Plain ? "Choose a color or a picture for behind the boxes." : About[tab]);
            switch (tab) { case 0: LayoutTab(); break; case 1: StyleTab(); break; case 2: if (draft.Plain) BackTab(); else FlameTab(); break; case 3: ReadingTab(); break; case 4: ScreensTab(); break; case 5: ColourTab(); break; case 6: MoveTab(); break; case 7: WeatherTab(); break; case 8: PictureTab(); break; case 10: TeamTab(); break; default: MoreTab(); break; } Shut();
        }

        void LayoutTab()
        {
            if (page == TeamOptions.Page) { Head("AI team", "The cards make room for one to four programs by themselves."); Button("Choose the team", 14, 360, delegate { tab = 10; ShowTeam(); Rebuild(); }); at += 40; return; }
            if (page == 0 && !draft.Upright)
                Choice("Ready layout", Look.LayoutNames.Cast<object>().ToList(), draft.ReadyIndex(), PickLayout).Name = "layout";
            else Note("Ready layouts are for the wide Main page.");
            Head("Boxes on the " + Names[page] + " page", "Drag a box to move it or a white corner to resize it. Use the arrow keys for small moves.");
            var help = Add(new Flip { Text = "Help me line up the boxes", On = assist, Name = "assist" }, 14, 360, 30); help.Changed += delegate { assist = help.On; }; at += 31;
            Note("Blue lines help you line boxes up. Hold Alt to move freely.");
            int column = 0;
            foreach (var id in Look.Boxes(page))
            {
                string n = id, label = id == "gpu" ? "GPU" : id == "cpu" ? "CPU" : Look.NameOf(page, id);
                if (page == 0 && (id == "fps" || id == "lat")) { string stat = draft["slot." + id + "1"]; if (Stats.Exact(stat)) label = stat == "wxnext" ? "In 3 hours" : stat == "wxrain" ? "Rain chance" : "1% low FPS"; }
                var f = Add(new Flip { Text = (id == chosen ? "\u25B6 " : "") + label, On = draft.Shown(page, id), Name = "show" + id }, 14 + column * 184, 176, 30);
                f.Changed += delegate { chosen = f.On ? n : chosen == n ? null : chosen; Change(delegate { draft.Show(page, n, f.On); }); Later(); }; column = 1 - column; if (column == 0) at += 32;
            }
            if (column != 0) at += 32;
            at += 6; Button("Line up all boxes", 14, 360, delegate { Straighten(); Rebuild(); }); at += 38; Button("Put this page back", 14, 176, delegate { Change(delegate { draft.UsualPage(page); }); chosen = null; Rebuild(); });
            if (page == 0) Button("Swap CPU and GPU", 198, 176, delegate { Change(delegate { var a = draft.Box(0, "cpu"); var b = draft.Box(0, "gpu"); draft.Put(0, "cpu", b); draft.Put(0, "gpu", a); }); Rebuild(); }); at += 38;
            Note("\"Put this page back\" resets box positions and visibility. Press Apply to change the screen.");

        }

        // Small real pictures of both looks, made with the current colors.
        Bitmap miniFire, miniPlain; string miniOf; bool miniLit;
        Bitmap Mini(bool plain)
        {
            var l = draft.Copy(); l.Put("plain", plain); l["flames"] = "1"; l.Put("turn", 0); var f = fire;
            using (var x = new Face(l, 100))
            {
                var o = new ushort[Proto.W * Proto.H]; ushort[] pic = null; l.PaintFlames(100); if (!plain && f != null) { pic = new ushort[o.Length]; f.At(3, pic); } x.Draw(Reading.Demo(), 0, o); x.Release(0); x.Burn(pic, 0, o); if (pic != null) x.Glowing(21, 0, o); draft.PaintFlames(draft.BrightnessAt(DateTime.Now));
                using (var b = Face.FromPanel(o, 0)) { var m = new Bitmap(P(320), P(214)); using (var g = Graphics.FromImage(m)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(b, 0, 0, m.Width, m.Height); } return m; }
            }
        }
        void Minis()
        {
            string now = draft.Text(); if (miniFire != null && now == miniOf && (miniLit || fire == null)) return; if (miniFire != null) { miniFire.Dispose(); miniPlain.Dispose(); } miniOf = now; miniLit = fire != null; miniFire = Mini(false); miniPlain = Mini(true);
        }

        // The AI team sheet shows its page in the picture, so one press of Apply brings it to the screen. Before, the picture stayed on Main and the button
        // stayed grey when the page was switched on already. (Owner, 31 December 2026: "too confusing to apply".)
        int teamFrom = -1;
        void ShowTeam()
        {
            if (teamDraft.On) { if (page != TeamOptions.Page) { teamFrom = page; page = TeamOptions.Page; } }
            else if (page == TeamOptions.Page) page = onScreen == TeamOptions.Page ? 0 : teamFrom >= 0 ? teamFrom : savedTeam.Accept(onScreen);
            chosen = null; stale = true; nextDraw = 0; Invalidate(); Status();
        }
        // Whoever leaves the sheet without Apply sees the page from before again, so a later Apply for something else does not turn the page.
        void LeaveTeam()
        {
            int was = page; if (teamFrom >= 0 && (!editing || tab != 10)) { if (page == TeamOptions.Page && Moved) page = teamFrom; teamFrom = -1; }
            if (page == TeamOptions.Page && !savedTeam.On && !(editing && teamDraft.On)) page = savedTeam.Accept(onScreen);
            if (page != was) { chosen = null; stale = true; nextDraw = 0; Invalidate(); if (editing) Status(); }
        }

        void TeamTab()
        {
            Head("AI team");
            var enabled = Add(new Flip { Text = "AI team page", Name = "teamOn", On = teamDraft.On }, 14, 360, 32);
            enabled.Changed += delegate { bool filled = false; Change(delegate { teamDraft.On = enabled.On; if (enabled.On && !Testing && Array.TrueForAll(teamDraft.App, x => x == 0)) { teamDraft.Fill(); filled = true; } }); ShowTeam(); if (filled) Later(); }; at += 39;
            Add(new Label { Text = "Program", ForeColor = Text2, Font = SmallFont }, 14, 164, 22);
            Add(new Label { Text = "Your name (optional)", ForeColor = Text2, Font = SmallFont }, 186, 188, 22); at += 24;
            for (int i = 0; i < 4; i++)
            {
                int n = i; var pick = Add(new Pick { Name = "teamProgram" + n, AccessibleName = "Program " + (n + 1), Index = teamDraft.App[n] }, 14, 164, 35);
                pick.Items.AddRange(TeamOptions.Programs.Cast<object>());
                pick.Picked += delegate { Change(delegate { teamDraft.App[n] = pick.Index; }); };
                var name = Add(new TextBox { Text = teamDraft.Label[n], MaxLength = 16, Name = "teamName" + n, AccessibleName = "Name " + (n + 1), BackColor = Skin.Field, ForeColor = Text1 }, 186, 188, 35);
                name.TextChanged += delegate { if (filling) return; string value = TeamOptions.Clean(name.Text); if (teamDraft.Label[n] != value) Change(delegate { teamDraft.Label[n] = value; }); };
                at += 42;
            }
            Note("A blank name uses the program name. Choose None to leave a place empty. Claude includes Claude Code and the desktop app.");
            Note("The picture shows the page at once. Press Apply to screen and it is on your screen. To go back, choose Main with the arrows and apply that.");
            Head("What the fire means");
            Note("A flame means the program is open and a session file changed in the last three minutes. Embers mean an older change. Dark coals mean closed. Two dashes mean the time or activity is unknown.");
            Note("Every ten seconds Fire Panel checks running programs and file times only. It never opens chats or sends this information anywhere. A long quiet task can look like rest.");
            Button("Back to Style", 14, 360, delegate { tab = 1; Rebuild(); }); at += 40;
        }

        void StyleTab()
        {
            Minis(); bool plain = draft.Plain; Head("Overall style", "Each style remembers its own colors, so you can switch back at any time.");
            var a = Add(new Push { Text = "With flames", Shot = miniFire, Lit = !plain, Name = "With flames" }, 14, 176, 144); a.Click += delegate { Change(delegate { draft.Put("plain", false); draft.Put("flames", true); }); Rebuild(); };
            var c = Add(new Push { Text = "Plain", Shot = miniPlain, Lit = plain, Name = "Plain" }, 198, 176, 144); c.Click += delegate { Change(delegate { draft.Put("plain", true); }); opened = null; Rebuild(); }; at += 150;
            Note(plain ? "Plain: no flames and nothing that moves. Pick a color or a picture under Background." : "With flames: moving flames behind the boxes. Plain: a still color or picture that you choose.");
            Button("AI team", 14, 360, delegate { tab = 10; ShowTeam(); Rebuild(); }); at += 40;
            Head("Shape of the boxes"); Slider("Rounded corners", "corner", 0, 20, 1, v => v == 0 ? "Square" : v.ToString(), "How round the corners of every box are."); Switch("Show the borders of the boxes", "borders", null); Slider("Border thickness", "border", 0, 50, 2, v => v == 0 ? "No boxes" : (v / 10.0).ToString("0.0"), "How thick the colored line around every box is. At 0 the boxes disappear completely, and the whole background is seen behind the text.");
        }
        // What is behind the boxes of the plain style: a color, one of the painted scenes, or a picture of the owner.
        static Bitmap[] small; readonly Dictionary<string, Bitmap> smallOwn = new Dictionary<string, Bitmap>();
        Bitmap Thumb(string id)
        {
            const int w = 150, h = 60; if (small == null) { var l = new Bitmap[Scenes.Ids.Length]; for (int i = 0; i < l.Length; i++) l[i] = Scenes.Paint(Scenes.Ids[i], w, h); small = l; } int n = Array.IndexOf(Scenes.Ids, id); if (n >= 0) return small[n];
            Bitmap b; string key = id == "" ? "color" + draft["back"] : id; if (smallOwn.TryGetValue(key, out b)) return b; var p = id == "" ? null : Pictures.Get(id, w, h); if (p != null) b = Scenes.From(p, w, h); else { b = new Bitmap(w, h); using (var g = Graphics.FromImage(b)) g.Clear(id == "" ? draft.Col("back") : Skin.Field); } return smallOwn[key] = b;
        }
        void BackTab()
        {
            string now = draft["picture"]; var own = Pictures.Own(); bool mine = now != "" && now[0] != '@'; Head("Behind the boxes", "Click one. The picture on the left shows how it will look.");
            var all = new List<string[]> { new[] { "", "Color" } }; for (int i = 0; i < Scenes.Ids.Length; i++) all.Add(new[] { Scenes.Ids[i], Scenes.Titles[i] }); int top0 = at;
            for (int i = 0; i < all.Count; i++) { string id = all[i][0]; at = top0 + i / 3 * 83; var b = Add(new Push { Text = all[i][1], Shot = Thumb(id), Lit = now == id, Name = id == "" ? "picture-none" : id, Font = SmallFont }, 14 + i % 3 * 122, 116, 78); b.Click += delegate { opened = null; Change(delegate { draft["picture"] = id; }); Rebuild(); }; } at = top0 + 3 * 83 + 2;
            if (now == "") Colours(new[] { "Background color", "back", "Behind and between the boxes" });
            else { Slider("Picture brightness", "picture_light", 20, 100, 5, v => v + "%", null); Slider("See through the boxes", "picture_boxes", 0, 90, 5, v => v == 0 ? "Not at all" : v + "%", null); }
            Head("Your own picture", own.Length == 0 ? "Any photo or picture on this PC. It is copied, so the original can be moved or deleted." : null);
            if (own.Length > 0) { var names = new List<object> { "Choose\u2026" }; names.AddRange(own.Select(x => (object)Pictures.Title(x))); if (mine && !own.Contains(now)) names.Add(Pictures.Title(now) + "  (missing)"); Choice("Picture", names, mine ? own.Contains(now) ? 1 + Array.IndexOf(own, now) : names.Count - 1 : 0, i => { if (i < 1 || i > own.Length) return; opened = null; Change(delegate { draft["picture"] = own[i - 1]; }); Later(); }).Name = "ownpicture"; }
            Button("Add a picture\u2026", 14, 176, delegate { AskPicture(); }); if (mine && own.Contains(now)) Button("Delete this one", 198, 176, delegate { if (!Testing && MessageBox.Show(this, "Delete \"" + Pictures.Title(now) + "\" from Fire Panel? Your original picture stays where it is.", "Fire Panel Remote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return; Pictures.Remove(now); smallOwn.Remove(now); Change(delegate { draft["picture"] = ""; }); Rebuild(); }); at += 40;
            Head("Colors and flames"); Button("All colors", 14, 176, delegate { tab = 5; opened = null; Rebuild(); }); Button("Turn the flames on", 198, 176, delegate { Change(delegate { draft.Put("plain", false); draft.Put("flames", true); }); Rebuild(); }); at += 38;
        }
        void AskPicture()
        {
            using (var d = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) }) if (d.ShowDialog(this) == DialogResult.OK && !AddPicture(d.FileName)) MessageBox.Show(this, "This picture could not be opened. Pictures of the kinds JPG, PNG, BMP, GIF and TIFF work.", "Fire Panel Remote", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        bool AddPicture(string file) { string id = Pictures.Import(file); if (id == null) return false; opened = null; Change(delegate { draft["picture"] = id; }); Rebuild(); return true; }

        void ColourTab()
        {
            Head("Ready-made colors", "One click changes all colors together."); for (int i = 0; i < Look.Themes.Length; i++) { int n = i; int y = at; at = y + i / 3 * 40; var b = Add(new Push { Text = draft.ThemeName(i), Sample = draft.Shades(i), Name = "theme" + i }, 14 + i % 3 * 122, 116, 34); at = y; b.Click += delegate { Change(delegate { draft.Theme(n); }); Rebuild(); }; } at += 82;
            Head("Your own colors", "Click a color to change it. A color graph opens below."); var l = new List<string[]> { new[] { "Background", "back", "Behind and between the boxes" }, new[] { "Boxes", "box", "The inside of every box" }, new[] { "Box borders", "rim", "The line around every box" }, new[] { "Titles", "title", "GPU, CPU, RAM, Network" }, new[] { "Numbers", "text", "All values, like 58\u00B0 or 144" }, new[] { "Small words", "label", "Load, Clock, Fan and so on" }, new[] { "Bars", "bar", "The load bars and the thread graph" }, new[] { "Getting warm", "warm", "A temperature that is getting high" }, new[] { "Too hot", "hot", "A temperature that is too high" } };
            if (!draft.Plain) l.Add(new[] { "Flames", "flame_color", "The moving flames" }); Colours(l.ToArray());
        }
        static readonly string[] FlameColours = { "", "FF2A12", "FFC31E", "2CC850", "18C8C8", "2C7CFF", "8C3CFF", "FF2C6E", "E4ECFF" };
        bool NoFlames()
        {
            if (!draft.Plain) return false; Head("The plain style is on", "The plain style has no flames. Turn them on to change their color, brightness and movement."); Button("Turn the flames on", 14, 360, delegate { Change(delegate { draft.Put("plain", false); draft.Put("flames", true); }); Rebuild(); }); at += 40; return true;
        }
        void FlameTab()
        {
            if (NoFlames()) return;
            Head("Flames"); Switch("Show moving flames", "flames", "Off: the same colors, but without flames.");
            Head("Flame color", "The first one is natural fire. \"Custom color\" opens a color graph.");            var ready = new List<Push>(); for (int i = 0; i < FlameColours.Length; i++) { string c = FlameColours[i]; var b = Add(new Push { Swatch = c == "" ? Color.FromArgb(243, 152, 44) : ColorTranslator.FromHtml("#" + c), Lit = draft["flame_color"] == c, AccessibleName = c == "" ? "Natural" : c, Name = "ready" + i }, 14 + i * 40, 36, 32); ready.Add(b); b.Click += delegate { Change(delegate { draft["flame_color"] = c; }); Rebuild(); }; } at += 42;
            bool own = opened == "flame_color"; Slide light = null; graph = null; var more = Add(new Push { Text = "Custom color", Lit = own, Name = "Custom color" }, 14, 176, 34); more.Click += delegate { Unfold("flame_color"); }; at += 42;
            if (own) Custom("flame_color", x => { foreach (var b in ready) if (b.Lit) { b.Lit = false; b.Invalidate(); } if (light != null) { light.Value = draft.Num("flame_light"); light.Invalidate(); } });
            var field = graph; light = Slider("Flame brightness", "flame_light", 30, 100, 5, v => v + "%", "How bright the flames are. The boxes and numbers keep their brightness."); light.Moved += delegate { if (field != null) { field.Val = light.Value / 100f; field.Invalidate(); } };
        }
        void MoveTab()
        {
            if (NoFlames()) return; Head("Movement"); Slider("Speed on the desktop", "flame_speed", 50, 200, 5, v => v + "%", "How fast the flames move while no game is open."); Slider("Speed in games", "flame_speed_games", 50, 200, 5, v => v + "%", "How fast they move while you play.");
            Slider("Smoothness on the desktop", "flame_load", 30, 80, 5, v => v + "%", "Higher is smoother, lower is less work for the USB cable."); Slider("Smoothness in games", "flame_load_games", 30, 45, 5, v => v + "%", "Kept lower, so the screen stays steady while you play.");
            Head("Behind the boxes"); Slider("Flames behind the boxes", "flame_inside", 0, 100, 5, v => v == 0 ? "None" : v + "%", "How strongly the flames shine through the lower boxes. The numbers always stay clear.");
        }

        static readonly string[][] Slots = { new[] { "disk", "Drive box", "disk1", "disk2" }, new[] { "fps", "FPS / Hz box", "fps1" }, new[] { "lat", "LAT / PING box", "lat1" }, new[] { "gpu", "Graphics card box", "gpu1", "gpu2", "gpu3", "gpu4", "gpu0" }, new[] { "cpu", "Processor box", "cpu1", "cpu2", "cpu3", "cpu4", "cpu0" }, new[] { "ram", "RAM box", "ram1", "ram2" }, new[] { "net", "Network box", "net1", "net2" }, new[] { "drives", "Drives page", null } };
        static string Tells(string box)
        {
            switch (box)
            {
                case "disk": return "The box at the bottom right. It shows the drive you picked above."; case "fps": return "FPS is how many pictures per second your game shows. Outside a game this box shows your monitor's refresh rate in Hz.";
                case "lat": return "In a game, LAT is the delay from your click to the picture on the monitor. Outside a game, PING is the delay of your internet. Both are in milliseconds, and lower is better.";
                case "gpu": return "The large box with the temperature of your graphics card."; case "cpu": return "The large box with the temperature of your processor."; case "ram": return "The box at the bottom left, about the memory (RAM) of your PC."; case "net": return "The box at the bottom, about your internet use."; default: return "Which drives the Drives page shows, from top to bottom.";
            }
        }
        void ReadingTab()
        {
            Head("Drive on the Main page", "Which drive the box at the bottom right shows."); DriveChoice("Drive", "drive", 0); if (!draft.Shown(0, "disk")) Note("This box is hidden right now. Turn it on under Layout, on the Main page.");
            Head("What each box shows", "Pick a box first. Then pick what each of its lines shows."); Switch("Show hardware model names", "names", null); int now = Math.Max(0, Array.FindIndex(Slots, x => x[0] == readBox)); Choice("Box", Slots.Select(x => (object)x[1]).ToList(), now, i => { readBox = Slots[i][0]; Later(); }); var box = Slots[now]; Note(Tells(box[0]));            if (box[0] == "drives") for (int i = 1; i < 4; i++) DriveChoice("Place " + i, "drive" + i, i - 1);
            else
            {
                if (box[0] == "gpu") CardChoice(); string key = "name." + box[0]; if (box.Length > 3) { Add(new Label { Text = "Title", ForeColor = Text1, TextAlign = ContentAlignment.MiddleLeft }, 12, 124, 28); var t = Add(new TextBox { Text = draft[key], MaxLength = 16, BackColor = Skin.Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle, Name = key }, 138, 236, 28); if (box[0] == "disk") { at += 30; Note("Leave the title empty to show the drive letter."); at -= 34; } t.TextChanged += delegate { if (!filling) Change(delegate { draft[key] = t.Text; }); }; at += 34; }
                for (int i = 2; i < box.Length; i++) { string slot = "slot." + box[i]; var all = Stats.All; int pick = 0; for (int k = 0; k < all.Count; k++) if (all[k].Id == draft[slot]) pick = k; Choice(box[i].EndsWith("0") ? "Below the temp" : box.Length == 3 ? "Shows" : "Line " + (i - 1), all.Cast<object>().ToList(), pick, k => Change(delegate { draft[slot] = all[k].Id; })); }
            }
        }
        // Only a PC with more than one graphics card is asked which one it should be.
        string cardsSeen = ""; List<Card> CardsHere() { return feed == null || feed.Latest == null ? new List<Card>() : feed.Latest.Cards; }
        static string CardsOf(List<Card> l) { return string.Join("|", l.Select(c => c.Id)); }
        void CardsChanged() { if (editing && tab == 3 && readBox == "gpu" && CardsOf(CardsHere()) != cardsSeen && !filling) Later(); }
        void CardChoice()
        {
            var cards = CardsHere(); cardsSeen = CardsOf(cards); if (cards.Count < 2 && draft["card"] == "" && draft["gpupage"] == "") return;
            Func<Card, object> say = c => { int n = c.Id.LastIndexOf(" #"); return (c.Name == "" ? c.Id : c.Name) + (n > 0 && c.Name != "" ? c.Id.Substring(n) : "") + (c.Small ? "  (built in)" : ""); };
            Action<string, string, List<string>, List<object>> ask = (title, key, ids, names) =>
            {
                foreach (var c in cards) { ids.Add(c.Id); names.Add(say(c)); } if (draft[key] != "" && !ids.Contains(draft[key])) { ids.Add(draft[key]); names.Add(draft[key] + "  (not connected)"); }
                Choice(title, names, Math.Max(0, ids.IndexOf(draft[key])), i => Change(delegate { draft[key] = ids[i]; })).Name = key;
            };
            ask("Card in this box", "card", new List<string> { "" }, new List<object> { "Strongest card (automatic)" });
            var first = new List<string> { "" }; var words = new List<object> { cards.Any(c => c.Small) ? "All cards, not the built-in one" : "All cards" }; if (cards.Any(c => c.Small)) { first.Add("all"); words.Add("All cards, also the built-in one"); } ask("GPU page shows", "gpupage", first, words);
        }
        void WeatherTab()
        {
            WeatherPart(); Head("Units and clock"); Switch("PC temperatures in \u00B0F", "fahrenheit", "Off: they are shown in \u00B0C."); Switch("Weather in \u00B0C", "weather_celsius", "Off: it is shown in \u00B0F."); Switch("24-hour clock", "clock24", "On: 19:30. Off: 7:30 PM.");
        }
        // A drive that sleeps can take ten seconds to answer. The window does not wait for it: it shows what is known, and the rest a moment later.
        volatile List<KeyValuePair<string, string>> drivesHere = new List<KeyValuePair<string, string>>(); volatile bool drivesAsked; long drivesAt = -100000; internal static Func<List<KeyValuePair<string, string>>> AskDrives = Drives;
        static List<KeyValuePair<string, string>> Drives()
        {
            var l = new List<KeyValuePair<string, string>>(); foreach (var d in DriveInfo.GetDrives()) try { if (d.DriveType != DriveType.Fixed || !d.IsReady) continue; l.Add(new KeyValuePair<string, string>(d.Name.Substring(0, 1), d.Name.Substring(0, 2) + "  " + (d.VolumeLabel == "" ? "" : d.VolumeLabel + ", ") + (d.TotalSize / 1e9 >= 999 ? (d.TotalSize / 1e12).ToString("0.0") + " TB" : (d.TotalSize / 1e9).ToString("0") + " GB"))); } catch (Exception) { } return l;
        }
        List<KeyValuePair<string, string>> DrivesHere()
        {
            if (!drivesAsked && clock.ElapsedMilliseconds - drivesAt > 5000)
            {
                drivesAsked = true; drivesAt = clock.ElapsedMilliseconds; var ready = new ManualResetEventSlim(); bool late = false; object gate = new object();
                ThreadPool.QueueUserWorkItem(delegate { List<KeyValuePair<string, string>> l; try { l = AskDrives(); } catch (Exception) { l = drivesHere; } bool news, was; lock (gate) { news = !l.SequenceEqual(drivesHere); drivesHere = l; drivesAsked = false; was = late; ready.Set(); } if (was && news) try { BeginInvoke(new Action(delegate { if (editing && tab == 3) Rebuild(); })); } catch (Exception) { } });
                ready.Wait(200); lock (gate) late = !ready.IsSet;
            }
            return drivesHere;
        }
        void DriveChoice(string t, string key, int place)
        {
            var ids = new List<string> { "" }; var names = new List<object> { place == 0 ? "First drive" : place == 1 ? "Second drive" : "Third drive" };
            foreach (var d in DrivesHere()) { ids.Add(d.Key); names.Add(d.Value); }
            if (draft[key] != "" && !ids.Contains(draft[key])) { ids.Add(draft[key]); names.Add(draft[key] + ":  (not connected)"); }
            Choice(t, names, Math.Max(0, ids.IndexOf(draft[key])), i => Change(delegate { draft[key] = ids[i]; })).Name = key;
        }

        void PictureTab()
        {
            Head("Brightness"); Slider("Screen brightness", "brightness", 20, 100, 5, v => v + "%", "The picture here shows how it will look. Your screen follows when you press Apply.");
            Switch("Dimmer at night", "night", "Makes the screen darker by itself between the hours you choose."); if (draft.Is("night")) { Slider("Brightness at night", "night_brightness", 20, 100, 5, v => v + "%", null); var hours = Enumerable.Range(0, 24).Select(h => (object)DateTime.Today.AddHours(h).ToString("h tt", System.Globalization.CultureInfo.InvariantCulture)).ToList(); Choice("From", hours, draft.Num("night_from"), i => Change(delegate { draft.Put("night_from", i); })); Choice("Until", hours, draft.Num("night_to"), i => Change(delegate { draft.Put("night_to", i); })); }
            Head("Orientation", "Pick the one that looks the right way up on your screen. Wide and tall each keep their own box places."); for (int i = 0; i < 4; i++) { int n = i, y = at; at = y + i / 2 * 40; var o = Add(new Push { Text = Look.Turns[i], Lit = draft.Turn == i, Name = "turn" + i }, 14 + i % 2 * 184, 176, 34); at = y; o.Click += delegate { chosen = null; Change(delegate { draft.Put("turn", n); }); Rebuild(); }; } at += 82;
        }
        void MoreTab()
        {
            if (Testing || live || SerialLink.Plugged() == 0) { Head("If the USB screen freezes or looks wrong", "This does the same as unplugging the screen and plugging it back in. Your settings stay as they are."); Button("Restart the USB screen", 14, 360, RestartScreen); at += 40; }
            HealthCard(); UpdateCard();
            Head("Saved looks", "Keep a copy of everything you set here under a name, and load it again later."); string folder = Path.Combine(lookHome, "looks"); var names = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ini").Select(f => Path.GetFileNameWithoutExtension(f)).OrderBy(x => x).ToList() : new List<string>();
            Add(new Label { Text = "Name for this look", ForeColor = Text1 }, 12, 200, 20); at += 22; var name = Add(new TextBox { MaxLength = 30, BackColor = Skin.Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle, Name = "lookname", AccessibleName = "Name for this look" }, 14, 216, 34); Button("Save this look", 240, 134, delegate { SaveLook(folder, name.Text); }); at += 38;
            if (names.Count > 0) { var c = Choice("Your looks", names.Cast<object>().ToList(), 0, i => { }); Button("Load", 14, 176, delegate { try { string t = File.ReadAllText(Path.Combine(folder, names[c.Index] + ".ini")); Change(delegate { draft.Take(t); Best(draft); }); chosen = null; Rebuild(); } catch (Exception e) { trouble = "Could not load: " + e.Message; Status(); } });
                Button("Delete", 198, 176, delegate { string n = names[c.Index]; if (MessageBox.Show(this, "Delete the saved look \"" + n + "\"? This cannot be undone.", "Fire Panel Remote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return; try { File.Delete(Path.Combine(folder, n + ".ini")); } catch (Exception e) { trouble = "Could not delete: " + e.Message; } Rebuild(); }); at += 40; }
        }
        // Every screen there is: the USB screen and every monitor Windows knows. Each has its own switch and its own page. The list follows by itself when a screen is plugged in or pulled out.
        string listed; long listedAt;
        static SmallScreen SmallPretend(string serial) { var s = SmallScreens.Judge("VID_1A86&PID_5722", serial) ?? new SmallScreen { Name = "Turing screen, unknown model" }; if (s.Id == null) s.Id = @"USB\VID_1A86&PID_5722\" + serial; s.Port = s.Path = "COM7"; return s; }      // for the tour
        string Listed() { return string.Join("|", Displays.All().Select(d => d.Id + d.Name + d.Area + d.Main)) + "|" + (SerialLink.Plugged() == 0) + "|" + string.Join("|", SmallScreens.All().Select(s => s.Id + s.Port)); }
        void ScreensTab()
        {
            var on = wall ?? Screens.Load(lookHome); var all = Displays.All(); bool usb = SerialLink.Plugged() == 0; listed = Listed(); listedAt = clock.ElapsedMilliseconds; var names = Names.Take(PageCount).Select(x => (object)(x + " page")).ToList(); var own = new List<object> { "Same as the remote" }; own.AddRange(names);
            var little = SmallScreens.All(); bool full = all.Count + little.Count > 5;      // with this many the long words make room for the switches
            Head("Your screens", full ? null : "Turn on every screen that should show Fire Panel, and pick a page for each. New screens appear here by themselves.");
            var u = Add(new Flip { Text = "Fire Panel Screen, USB" + (usb ? "" : " (not plugged in)"), On = !on.UsbOff, Name = "usb" }, 14, 360, 30); at += 32; u.Changed += delegate { Shows(z => { z.UsbOff = !u.On; }); Later(); };
            if (!on.UsbOff) { Choice("Shows", names, page, i => { page = i; nextDraw = 0; chosen = null; Status(); Later(); }).Name = "usbpage"; at += 2; }
            // Small USB screens of other makers. They are only spoken to after somebody turned them on here and pressed Apply.
            foreach (var s in little.Where(x => x.Make != null))
            {
                string id = s.Id; int turn; bool lit = on.Small.TryGetValue(id, out turn); if (!lit && s.Path == null) { Note(SmallScreens.NameOf(id) + ": Windows gives it no port of its own, so it cannot be used right now."); continue; }
                One(SmallScreens.NameOf(id) + (s.Port == null ? ", no port" : ", " + s.Port) + " (experimental)", "small", lit, on.PageOf(id), own, (z, yes) => { if (yes) z.Small[id] = 0; else z.Small.Remove(id); }, id);
                if (lit) { Choice("Turned", new List<object> { "Not turned", "To the right", "Upside down", "To the left" }, turn / 90, i => Shows(z => { if (z.Small.ContainsKey(id)) z.Small[id] = i * 90; })).Name = "smallturn"; at += 2; }
            }
            foreach (string id in on.Small.Keys.Where(x => little.All(s => s.Make == null || !string.Equals(s.Id, x, StringComparison.OrdinalIgnoreCase))).OrderBy(x => x, StringComparer.Ordinal).ToList()) { string gone = id; int turned = on.Small[id]; var f = Add(new Flip { Text = SmallScreens.NameOf(id) + " (not connected)", On = true, Name = "smallgone" }, 14, 360, 30); at += 32; f.Changed += delegate { Shows(z => { if (f.On) z.Small[gone] = turned; else z.Small.Remove(gone); }); Later(); }; }
            var strange = little.Where(x => x.Make == null).Select(x => x.Name).ToList(); bool known = little.Any(x => x.Make != null); if (full && little.Count > 0) Note((strange.Count > 0 ? "Not supported yet: " + strange[0] + (strange.Count > 1 ? " and " + (strange.Count - 1) + " more" : "") + ". " : "") + (known ? "Experimental: not yet tried." : ""));
            if (!full) foreach (string s in strange) Note(s + ": Fire Panel does not support this screen yet, and leaves it alone.");
            if (!full && known) Note("Experimental means: made for this screen, but not yet tried on a real one. The program that came with it has to be closed.");
            int n = 0; foreach (var d in all)
            {
                string id = d.Id; n++; One((all.Count > 1 ? n + ". " : "") + d.Name + (d.Main && all.Count > 1 ? " (main)" : "") + ", " + d.Area.Width + " x " + d.Area.Height, "monitor", on.On.Contains(id), on.PageOf(id), own, (z, yes) => { if (yes) z.On.Add(id); else z.On.Remove(id); }, id);
            }
            // One that is unplugged right now is remembered, and can be switched off here all the same.
            foreach (string id in on.On.Where(x => all.All(d => d.Id != x)).OrderBy(x => x, StringComparer.Ordinal).ToList()) { string gone = id; var f = Add(new Flip { Text = Gone(id) + " (not connected)", On = true, Name = "gone" }, 14, 360, 30); at += 32; f.Changed += delegate { Shows(z => { if (f.On) z.On.Add(gone); else z.On.Remove(gone); }); Later(); }; }
            One("In its own window", "window", on.Window, on.PageOf(Screens.WindowId), own, (z, yes) => { z.Window = yes; }, Screens.WindowId);
            if (all.Count > 1) { at += 2; Button("Which is which? Show the numbers", 14, 360, delegate { if (!Testing && !Number.Show(all)) { trouble = "Not while a game is running."; Status(); trouble = null; } }); at += 40; }
            if (!full) Note((on.UsbOff && !on.Any ? "Right now no screen is turned on. " : "") + "Your screens change when you press Apply. " + (all.Count == 1 ? "On your only monitor it covers the desktop, so the window is the better choice there. " : "") + "To close it on a monitor, right-click it there. It never lies over a game.");
        }
        // Windows calls a monitor something like \\?\DISPLAY#DEL40A1#5&... In the middle is its model.
        static string Gone(string id) { var p = id.Split((char)35); return p.Length > 2 && p[1].Length > 0 && p[1].Length < 20 ? "Monitor " + p[1] : "Monitor"; }
        void One(string text, string name, bool lit, int shows, List<object> own, Action<Screens, bool> turn, string id)
        {
            var f = Add(new Flip { Text = text, On = lit, Name = name }, 14, 360, 30); at += 32; f.Changed += delegate { Shows(z => turn(z, f.On)); Later(); }; if (!lit) return;
            Choice("Shows", own, shows == TeamOptions.Page && !savedTeam.On ? 1 : shows + 1, i => Shows(z => z.Page(id, i - 1))).Name = name + "page"; at += 2;
        }
        Screens wallFrom;      // what the file said when the draft was begun, or after the last Apply, so an Undo changes back only what was changed here
        void Shows(Action<Screens> what)
        {
            var had = Screens.TryLoad(lookHome); if (had == null) { trouble = "Another program holds the list of screens. Try again in a moment."; Status(); trouble = null; return; } if (wall == null) { Rebase(wallFrom, had); wallFrom = had; } Remember(); var z = (wall ?? had).Copy(); what(z); wall = z.Same(wallFrom ?? had) ? null : z; Status();
        }
        void SaveWall()
        {
            bool removingTeam = savedTeam.On && !teamDraft.On; if (wall == null && !removingTeam) return; var disk = Screens.TryLoad(lookHome); if (disk == null) throw new IOException("another program holds the list of screens. Try again in a moment."); var z = wall == null ? disk.Copy() : wallFrom == null ? wall.Copy() : Screens.Merge(wallFrom, wall, disk); if (!teamDraft.On) z.WithoutTeam(); if (wall == null && z.Same(disk)) return; z.Place = disk.Place; z.Save(lookHome); Rebase(wallFrom, disk); wallFrom = z; wall = null;
            if (string.Equals(Path.GetFullPath(lookHome).TrimEnd((char)92), Path.GetFullPath(Home).TrimEnd((char)92), StringComparison.OrdinalIgnoreCase)) Screens.Run(z.Any);
        }
        void SaveLook(string folder, string name)
        {
            name = new string(name.Trim().Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).TrimEnd('.'); if (name == "") name = "My look " + DateTime.Now.ToString("MMM d h.mm tt", System.Globalization.CultureInfo.InvariantCulture);
            string f = Path.Combine(folder, name + ".ini"); if (File.Exists(f) && !Testing && MessageBox.Show(this, "Replace the saved look \"" + name + "\"?", "Fire Panel Remote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { Directory.CreateDirectory(folder); draft.Save(f); trouble = null; } catch (Exception e) { trouble = "Could not save: " + e.Message; } Rebuild();
        }

        // ---- a test that uses it all like a person would, off the desktop
        static IEnumerable<Control> Everything(Control c) { foreach (Control k in c.Controls) { yield return k; foreach (var n in Everything(k)) yield return n; } }
        T Find<T>(string name) where T : Control { return Everything(this).OfType<T>().First(c => c.Name == name || c.Text == name); }
        void Press(string name) { InvokeOnClick(Find<Push>(name), EventArgs.Empty); }
        void Drag(string id, int fx, int fy, int dx, int dy)
        {
            var r = OnWindow(draft.Box(page, id)); int x = (int)(r.X + r.Width * fx / 2), y = (int)(r.Y + r.Height * fy / 2); OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)); for (int n = 1; n <= 5; n++) OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, x + (int)(dx * Zoom * n / 5), y + (int)(dy * Zoom * n / 5), 0)); OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        }
        public static int Tour(string link, string folder, string part = "")      // "fit": only whether every tab fits, "rest": everything else, "": all
        {
            Directory.CreateDirectory(folder); var form = new RemoteForm(link, folder) { Testing = true, StartPosition = FormStartPosition.Manual, Location = new Point(-9000, 100), ShowInTaskbar = false }; form.ClientSize = new Size(form.P(1420), form.P(840)); var notes = new List<string>(); int bad = 0;
            Action<bool, string> check = delegate (bool ok, string what) { notes.Add((ok ? "PASS  " : "FAIL  ") + what); if (!ok) bad++; };
            Action<string> photo = delegate (string n) { using (var b = new Bitmap(form.ClientSize.Width, form.ClientSize.Height)) { using (var all = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(all, new Rectangle(0, 0, all.Width, all.Height)); var o = form.PointToScreen(Point.Empty); using (var g = Graphics.FromImage(b)) g.DrawImageUnscaled(all, form.Left - o.X, form.Top - o.Y); } b.Save(Path.Combine(folder, n + ".png")); } };
            Func<bool> on = () => form.live && form.link.Mark == form.saved.Mark; Look was = null;
            Action fits = delegate {
                    int originalPage = form.page; form.page = 0; bool teamFits = true; int teamSizes = 0; bool readyFits = true; int readySizes = 0;
                    var had = form.ClientSize; string keep = form.draft.Text(); form.draft.Put("turn", 0); float small = 1; int seenTabs = 0; string bad1 = null; var many = Displays.Pretend; SmallScreens.Pretend = () => new[] { SmallPretend("2017-2-25"), SmallPretend("20080411") }.ToList(); form.draft.Put("night", true); foreach (int count in new[] { 1, 3, 6 }) { Displays.Pretend = Enumerable.Range(0, count).Select(i => new Display { Id = "q" + i, Gdi = "q" + i, Name = "A monitor with a long name " + i, Area = new Rectangle(i * 1920, 0, 1920, 1080), Main = i == 0 }).ToList(); form.wall = new Screens(); foreach (var d in Displays.Pretend) form.wall.On.Add(d.Id); form.wall.Small[SmallPretend("2017-2-25").Id] = 90; form.wall.Window = true;
                        foreach (var size in new[] { new Size(1420, 840), new Size(1920, 1001), new Size(1000, 700) }) { form.ClientSize = new Size(form.P(size.Width), form.P(size.Height)); form.Place(); for (int k = 0; k < TabNames.Length; k++) for (int graph = 0; graph < (k == 2 || k == 5 ? 2 : 1); graph++) foreach (string rb in (k == 3 ? "gpu disk drives" : k == 2 && graph == 0 && count == 1 ? "disk plain scene" : "disk").Split((char)32)) { form.draft.Put("plain", rb == "plain" || rb == "scene"); if (form.draft.Plain) form.draft["picture"] = rb == "scene" ? "@sea" : ""; Sensors.PretendCards = 4; if (count > 1 && k != 4) continue; form.tab = k; form.readBox = rb; form.opened = graph == 0 ? null : k == 2 ? "flame_color" : "back"; form.Rebuild(); seenTabs++; if (form.sheetCount != 1) bad1 = bad1 ?? TabNames[k] + " needs another sheet";
                            if (k == 0)
                            {
                                readySizes++; var picker = Everything(form.body).OfType<Pick>().FirstOrDefault(x => x.Name == "layout"); var title = Everything(form.body).OfType<Label>().FirstOrDefault(x => x.Text == "Ready layout");
                                readyFits &= picker != null && picker.Items.Count == 5 && title != null && TextRenderer.MeasureText(title.Text, title.Font).Width <= title.Width && TextRenderer.MeasureText(title.Text, title.Font).Height <= title.Height;
                                foreach (var toggle in Everything(form.body).OfType<Flip>().Where(x => x.Name.StartsWith("show"))) readyFits &= TextRenderer.MeasureText(toggle.Text, toggle.Font).Width <= toggle.Width - form.P(44);
                            }
                            if (k == 10) { teamSizes++; teamFits &= Everything(form.body).OfType<Pick>().Count(x => x.Name.StartsWith("teamProgram") && x.Items.Count == 5) == 4 && Everything(form.body).OfType<TextBox>().Count(x => x.Name.StartsWith("teamName") && x.MaxLength == 16) == 4 && Everything(form.body).OfType<Flip>().Any(x => x.Name == "teamOn") && form.sheetCount == 1; }
                            float now = form.fit; small = Math.Min(small, now);
                            foreach (var c in Everything(form.body)) if (c.Bottom > c.Parent.ClientSize.Height + 1 || c.Right > c.Parent.ClientSize.Width + 1) bad1 = bad1 ?? TabNames[k] + " in " + size + " with " + count + " screens: " + c.GetType().Name + " \"" + c.Text + "\" " + c.Bounds + " in " + c.Parent.ClientSize;
                            foreach (var g in Everything(form.body).Where(x => x.Name == "group").Concat(new Control[] { form.body })) { var kids = g.Controls.Cast<Control>().ToArray(); for (int i = 0; i < kids.Length; i++) for (int j = 0; j < i; j++) { var o = Rectangle.Intersect(kids[i].Bounds, kids[j].Bounds); if (o.Width > 1 && o.Height > 3) bad1 = bad1 ?? TabNames[k] + ": \"" + kids[i].Text + "\" lies on \"" + kids[j].Text + "\" " + o; } }
                            if (form.body.VerticalScroll.Visible || form.body.HorizontalScroll.Visible) bad1 = bad1 ?? TabNames[k] + " has a scroll bar"; if (size.Width == 1420 && (count == 1 || k == 4) || size.Width == 1000 && k != 0) photo("fit-" + size.Width + "-" + TabNames[k] + (graph == 1 ? "-graph" : "") + (k == 3 || rb != "disk" ? "-" + rb : "") + (k == 4 ? "-" + count : "")); notes.Add("  " + TabNames[k] + (graph == 1 ? " with the graph" : "") + (k == 4 ? " with " + count : "") + " in " + size.Width + "x" + size.Height + ": size " + now.ToString("0.00")); } } }
                    check(teamFits && teamSizes == 3, "the AI team switch and all four program and name choices fit at the three usual sizes");
                    check(readyFits && readySizes == 3, "Ready layout, its five choices and every box label fit at all three usual sizes");
                    check(bad1 == null, "every setting, including the AI team choices, is visible at once, without a scroll bar, in " + seenTabs + " cases, smallest size " + small.ToString("0.00") + (bad1 == null ? "" : ": " + bad1)); form.draft.Take(keep);
                    // A laptop with 1366 x 768 points at 150 percent has room for 910 x 450 of our units.
                    string bad2 = null; int sheetsSeen = 0; form.MinimumSize = Size.Empty; form.ClientSize = new Size(form.P(910), form.P(450)); form.Place(); for (int k = 0; k < TabNames.Length; k++) { form.tab = k; form.readBox = "disk"; form.opened = null; form.Rebuild(); if (form.fit < 0.75f || form.body.HorizontalScroll.Visible || form.body.VerticalScroll.Visible) bad2 = bad2 ?? TabNames[k] + " scrolls or has tiny letters";
                        for (int j = 0; j < form.sheetCount; j++)
                        {
                            if (j > 0) form.Press("sheetNext"); sheetsSeen++;
                            if (form.sheet != j) bad2 = bad2 ?? TabNames[k] + " cannot reach sheet " + j;
                            foreach (var c in Everything(form.body).Where(x => x.Visible)) if (c.Left < 0 || c.Top < 0 || c.Bottom > c.Parent.ClientSize.Height + 1 || c.Right > c.Parent.ClientSize.Width + 1) bad2 = bad2 ?? TabNames[k] + " cuts off " + c.Text;
                        }
                        for (int j = form.sheetCount - 1; j > 0; j--) form.Press("sheetPrevious"); if (form.sheet != 0) bad2 = bad2 ?? TabNames[k] + " cannot go back"; if (k == 3 || k == 4 || k == 10) photo("fit-small-" + TabNames[k]); if (k == 0 && !Everything(form.body).OfType<Pick>().Any(x => x.Name == "layout" && x.Visible)) bad2 = bad2 ?? "Ready layout is missing from the first sheet"; if (form.apply.Bottom > form.side.Height || form.side.Bottom > form.ClientSize.Height) bad2 = bad2 ?? "Apply is not visible"; }
                    check(bad2 == null && sheetsSeen >= 10, "on a small laptop every row is reachable without scrolling, across " + sheetsSeen + " sheets" + (bad2 == null ? "" : ": " + bad2)); form.page = originalPage;
                    form.wall = null; form.opened = null; Displays.Pretend = null; SmallScreens.Pretend = null; form.ClientSize = had; form.Place(); form.tab = 3; form.readBox = "disk"; form.Rebuild(); if (form.body.VerticalScroll.Visible) check(false, "the scroll bar goes away again");
                    using (var hold = new ManualResetEvent(false)) { var real = AskDrives; try { AskDrives = () => { hold.WaitOne(8000); return new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Q", "Q:  sleepy") }; }; form.drivesAt = -100000; var took = System.Diagnostics.Stopwatch.StartNew(); form.Rebuild(); long ms = took.ElapsedMilliseconds; hold.Set(); for (int i = 0; i < 100 && !Everything(form.body).OfType<Pick>().Any(x => x.Items.Any(y => (y + "").Contains("sleepy"))); i++) { Application.DoEvents(); Thread.Sleep(20); } check(ms < 1500 && Everything(form.body).OfType<Pick>().Any(x => x.Items.Any(y => (y + "").Contains("sleepy"))), "a drive that sleeps does not hold up the window (" + ms + " ms) and appears when it is awake"); } finally { AskDrives = real; form.drivesAt = -100000; form.Rebuild(); } }
                    string there = Path.Combine(folder, "held"); Directory.CreateDirectory(there); var two = new Screens(); two.On.Add("a"); two.Save(there); bool held, free, none; using (new FileStream(Path.Combine(there, Screens.FileName), FileMode.Open, FileAccess.Read, FileShare.None)) held = Screens.TryLoad(there) == null; free = Screens.TryLoad(there).On.Contains("a"); { var s0 = new Screens { Window = true }; s0.On.Add("a"); s0.Page("a", 2); var s1 = s0.Copy(); s1.On.Add("b"); s1.Page("a", 3); var s2 = s0.Copy(); s2.Window = false; s2.UsbOff = true; s2.Page("c", 1); var s3 = Screens.Merge(s0, s1, s2); held &= !s3.Window && s3.UsbOff && s3.On.Contains("a") && s3.On.Contains("b") && s3.PageOf("a") == 3 && s3.PageOf("c") == 1 && !s3.AllOwn; s3.Page("b", 0); held &= s3.AllOwn; }
                form.wall = new Screens(); form.wall.On.Add("b"); string list = Path.Combine(form.lookHome, Screens.FileName); two.Save(form.lookHome); bool refused = false; using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None)) { try { form.SaveWall(); } catch (IOException) { refused = true; } form.wall = null; form.Shows(z => z.Window = true); refused &= form.wall == null; } held &= refused && Screens.Load(form.lookHome).On.Contains("a");
                // Two changes, Apply, the window is closed by hand, Undo, Apply: only the last change is taken back.
                { var s4 = new Screens { Window = true }; s4.Save(form.lookHome); form.wall = null; form.Shows(z => z.On.Add("a")); form.Shows(z => z.On.Add("b")); form.SaveWall(); s4 = Screens.Load(form.lookHome); held &= s4.On.Count == 2 && s4.Window; s4.Window = false; s4.Save(form.lookHome); form.Undo(); form.SaveWall(); s4 = Screens.Load(form.lookHome); held &= s4.On.Count == 1 && s4.On.Contains("a") && !s4.Window && form.wall == null;
                    form.Shows(z => z.On.Add("c")); form.SaveWall(); held &= Screens.Load(form.lookHome).On.Contains("c"); form.Undo(); held &= form.wall != null; form.SaveWall(); s4 = Screens.Load(form.lookHome); held &= !s4.On.Contains("c") && s4.On.Contains("a") && !s4.Window; form.Shows(z => z.On.Add("d")); form.Undo(); held &= form.wall == null; }
                // The same, but the window is closed by hand before Apply.
                { var s5 = new Screens { Window = true }; s5.Save(form.lookHome); form.wall = null; form.Shows(z => z.On.Add("a")); s5.Window = false; s5.Save(form.lookHome); form.SaveWall(); s5 = Screens.Load(form.lookHome); held &= s5.On.Contains("a") && !s5.Window; form.Undo(); form.SaveWall(); s5 = Screens.Load(form.lookHome); held &= s5.On.Count == 0 && !s5.Window; }
                // A color, then a screen, Apply, Undo twice: the screen goes back too.
                { form.wall = null; form.wallFrom = null; string corner = form.draft["corner"]; form.Change(delegate { form.draft["corner"] = corner == "3" ? "4" : "3"; }); form.Shows(z => z.On.Add("e")); form.SaveWall(); held &= Screens.Load(form.lookHome).On.Contains("e"); form.Undo(); form.Undo(); held &= form.draft["corner"] == corner && form.wall != null; form.SaveWall(); held &= !Screens.Load(form.lookHome).On.Contains("e"); } File.Delete(list); File.Delete(Path.Combine(there, Screens.FileName)); none = Screens.TryLoad(there) != null && !Screens.TryLoad(there).Any; check(held && free && none, "settings that are held for a moment do not close the monitors");
                    { var l = form.draft.Copy(); l.Put("plain", false); l.Put("flames", true); using (var c = new Canvas()) { c.Size(l, 64, 48, DateTime.Now); bool there2 = c.W == 64 && c.Moves, thrown = false; try { c.Size(l, 40000, 40000, DateTime.Now); } catch (OutOfMemoryException) { thrown = true; } there2 &= thrown && c.W == 0 && c.H == 0 && !c.Moves; c.Size(l, 80, 60, DateTime.Now); check(there2 && c.W == 80 && c.Out.Length == 4800 && c.Moves, "a picture too large for the memory leaves nothing half made"); } }
                    check(WallHost.Rest(33, 8) == 25 && WallHost.Rest(33, 33) == 22 && WallHost.Rest(33, 120) == 80 && WallHost.Rest(200, 1) == 199 && WallHost.Rest(33, 9000) == 1000, "a slow PC with a large screen gets a rest between two pictures"); };
            var steps = new List<Action> {
                delegate { CheckComforts(check); photo("0-start"); form.Edit(true); check(form.editing && !form.apply.Enabled && !form.reset.Enabled, "Settings open with nothing to apply and nothing to put back"); check(form.side.Top > form.P(56) + 7 && form.side.Bottom < form.ClientSize.Height - 7 && form.side.Right < form.ClientSize.Width - 7, "the settings card keeps clear of every edge: " + form.side.Bounds); },
                delegate { photo("0b-style"); string had = form.draft.Text(); form.Press("Plain"); check(form.draft.Plain && !form.draft.Is("flames") && form.draft["box"] == "15171B", "the plain style has no flames and its own colors"); form.Press("Colors"); form.Press("theme1"); },
                delegate { photo("0c-plain"); check(form.draft["box"] == "030A12", "the plain style can be colored too"); form.Press("Style"); form.Press("With flames"); check(form.draft.Is("flames") && form.draft["box"] == "000000" && form.draft["flame_color"] == "", "the style with flames comes back unchanged"); form.Press("Plain"); check(form.Apply(), "the plain style is applied"); }, delegate { }, delegate { check(on() && form.live, "the display shows the plain style"); form.Press("Background"); form.Press("@aurora"); check(form.draft["picture"] == "@aurora" && form.apply.Enabled, "a scene is picked and waits for Apply"); }, delegate { photo("0d-plain-aurora"); string pic = Path.Combine(folder, "My photo.png"); using (var b = new Bitmap(900, 500)) { using (var g = Graphics.FromImage(b)) { g.Clear(Color.SteelBlue); g.FillEllipse(Brushes.Gold, 300, 100, 300, 300); } b.Save(pic); } check(form.AddPicture(pic) && form.draft["picture"] == "My photo.jpg" && !form.AddPicture(Path.Combine(folder, "tour.txt")), "an own picture is taken, a text file is not"); }, delegate { photo("0e-plain-own"); check(form.Apply(), "it is applied"); }, delegate { }, delegate { }, delegate { check(on(), "the display shows the own picture"); form.Press("Delete this one"); check(form.draft["picture"] == "" && !File.Exists(Path.Combine(Path.Combine(folder, "backgrounds"), "My photo.jpg")), "an own picture can be deleted again"); form.Press("Turn the flames on"); check(form.draft.Is("flames"), "one press turns the flames on again"); form.Press("Back to default"); form.before.Clear(); form.Press("Layout"); },
                delegate { form.Apply(); }, delegate { }, delegate { },
                delegate {
                    form.Rebuild(); var c = form.Find<Pick>("layout"); check(c.Index == 0 && c.Items.Select(x => x.ToString()).SequenceEqual(Look.LayoutNames), "Layout offers Current, Gaming, Simple, Weather and My own");
                    string disk = File.ReadAllText(form.lookFile); int screen = form.link.Mark;
                    form.Change(delegate { form.draft.Show(0, "disk", false); form.draft["slot.lat1"] = "up"; form.draft["name.net"] = "My network"; }); form.Rebuild();
                    form.kept = form.draft.MainText(); bool own = form.Find<Pick>("layout").Index == Look.OwnLayout;
                    form.Find<Pick>("layout").Choose(1);
                    check(own && form.draft.ReadyIndex() == 1 && form.pendingOwn == form.kept && !File.Exists(form.OwnFile) && File.ReadAllText(form.lookFile) == disk && form.link.Mark == screen && form.apply.Enabled, "Gaming changes only the preview and remembers the custom draft until Apply");
                    form.Undo(); check(form.draft.MainText() == form.kept && form.pendingOwn == null && !File.Exists(form.OwnFile) && File.ReadAllText(form.lookFile) == disk, "Undo restores my boxes, readings and title without writing either file");
                    form.Find<Pick>("layout").Choose(1); check(form.Apply() && form.saved.ReadyIndex() == 1 && Look.Load(folder, form.normal).ReadyIndex() == 1 && File.ReadAllText(form.OwnFile) == form.kept, "Apply saves Gaming and keeps my own arrangement separately");
                }, delegate { }, delegate { },
                delegate {
                    check(on() && form.link.Page == 0, "the screen takes Gaming after Apply"); photo("0f-gaming");
                    form.Find<Pick>("layout").Choose(2); bool simple = form.draft.ReadyIndex() == 2 && form.draft.BoxesShown(0).Length == 4; form.Rebuild(); form.Find<Pick>("layout").Choose(3);
                    check(simple && form.draft.ReadyIndex() == 3 && form.draft["slot.fps1"] == "wxnext" && form.draft["slot.lat1"] == "wxrain" && Look.Load(folder, form.normal).ReadyIndex() == 1 && on(), "Simple and Weather can be tried without sending either to the screen");
                    check(form.Apply() && File.ReadAllText(form.OwnFile) == form.kept, "applying another ready layout leaves My own unchanged");
                }, delegate { }, delegate { },
                delegate {
                    photo("0g-weather"); bool weather = on(); form.Find<Pick>("layout").Choose(4);
                    check(weather && form.draft.MainText() == form.kept && form.draft["name.net"] == "My network" && form.draft["slot.lat1"] == "up" && !form.draft.Shown(0, "disk") && Look.Load(folder, form.normal).ReadyIndex() == 3 && on(), "My own comes back from the file and waits for Apply");
                    form.Undo(); check(form.draft.ReadyIndex() == 3 && File.ReadAllText(form.OwnFile) == form.kept, "Undo after picking My own returns to Weather");
                    form.Find<Pick>("layout").Choose(4); check(form.Apply() && Look.Load(folder, form.normal).MainText() == form.kept, "Apply restores my own on disk");
                }, delegate { }, delegate { },
                delegate {
                    bool restored = on(); form.Find<Pick>("layout").Choose(0); bool normalPage = form.draft.Same(form.normal); form.Apply();
                    form.draft.Put("turn", 2); form.Rebuild(); bool hidden = !Everything(form.body).OfType<Pick>().Any(x => x.Name == "layout"); form.draft = form.saved.Copy(); form.page = 1; form.Rebuild(); hidden &= !Everything(form.body).OfType<Pick>().Any(x => x.Name == "layout"); form.page = 0; form.before.Clear(); form.chosen = null; form.stale = true; form.Rebuild();
                    check(restored && normalPage && hidden && File.ReadAllText(form.OwnFile) == form.kept, "Current restores the original Main page, My own stays safe, and other pages and tall screens have no layout choice");
                }, delegate { },
                delegate { form.Drag("disk", 1, 1, 0, -60); check(form.chosen == "disk" && form.draft.Box(0, "disk").Y < 160 && form.apply.Enabled, "a box is moved by dragging it: " + form.draft.Box(0, "disk")); form.Drag("disk", 0, 0, -30, -20); check(form.draft.Box(0, "disk").Width > 160 && form.draft.Box(0, "disk").Right == 476, "a corner changes its size: " + form.draft.Box(0, "disk")); },
                delegate { photo("1-layout"); form.Undo(); form.Undo(); check(form.draft.Same(form.normal), "Undo goes back step by step"); form.InvokeOnClick(form.Find<Flip>("shownet"), EventArgs.Empty); check(!form.draft.Shown(0, "net"), "a box is hidden"); },
                // Placement help: boxes that are a little off come back in line, and nothing that is right is ever moved.
                delegate {
                    var dice = new Random(7); int tries = 0, close = 0, right = 0, laps = 0, kept = 0, pages = 0, straight = 0, crooked = 0, worse = 0; string miss = "";
                    foreach (int turn in new[] { 0, 2 }) for (int pg = 0; pg < Face.Pages; pg++)
                    {
                        var l = new Look(); l.Put("turn", turn); var area = new Size(l.W, l.H); var all = l.BoxesShown(pg); if (all.Length < 2) continue; pages++; if (Align.Tidy(all, area, 10).SequenceEqual(all)) kept++; else miss += " page " + pg + " turn " + turn;
                        for (int n = 0; n < 40; n++) for (int i = 0; i < all.Length; i++) { var off = all[i]; off.Offset(dice.Next(-4, 5), dice.Next(-4, 5)); var others = all.Where((r, q) => q != i).ToArray(); var got = Align.Move(off, others, area, 8); tries++; if (got == all[i]) right++; if (Math.Abs(got.X - all[i].X) <= 1 && Math.Abs(got.Y - all[i].Y) <= 1) close++; if (others.Any(o => o.IntersectsWith(got))) laps++; }
                        for (int n = 0; n < 40; n++) { var off = all.Select(r => { var x = r; x.Offset(dice.Next(-2, 3), dice.Next(-2, 3)); return Look.Inside(x, area.Width, area.Height); }).ToArray(); var got = Align.Tidy(off, area, 10); crooked++; Func<Rectangle[], int> clash = set => { int c = 0; for (int i = 0; i < set.Length; i++) for (int j = 0; j < i; j++) if (set[i].IntersectsWith(set[j])) c++; return c; }; Func<Rectangle[], int> levels = set => set.Select(r => r.Top).Distinct().Count() + set.Select(r => r.Bottom).Distinct().Count(); if (levels(got) <= levels(all)) straight++; if (clash(got) > 0) worse++; }
                    }
                    check(right > tries * 0.93 && close == tries && laps == 0, "a box put down up to 4 points off lands in its place: exactly " + right + " of " + tries + ", within one point " + close + ", overlapping " + laps); check(kept == pages, "lining up leaves a page that is already straight as it is: " + kept + " of " + pages + miss); check(straight > crooked * 0.95 && worse == 0, "crooked pages become straight with one press: " + straight + " of " + crooked + ", with overlaps " + worse);
                },
                delegate {
                    form.kept = form.draft.Text(); form.Change(delegate { form.draft.Show(0, "net", true); form.draft.Put(0, "disk", new Rectangle(300, 180, 153, 112)); }); form.Rebuild(); form.page = 0;
                    var r = form.OnWindow(form.draft.Box(0, "disk")); int x = (int)(r.X + r.Width / 2), y = (int)(r.Y + r.Height / 2); form.OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)); for (int n = 1; n <= 5; n++) form.OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, x + (int)Math.Round(27 * form.Zoom * n / 5), y + (int)Math.Round(28 * form.Zoom * n / 5), 0));
                },
                delegate {
                    photo("1b-guides"); var at = form.draft.Box(0, "disk"); var lines = Align.Lines(at, form.Others(), new Size(form.draft.W, form.draft.H)); form.OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0)); check(at == new Rectangle(323, 204, 153, 112), "a dragged box snaps into its place beside the others: " + at); check(lines.Count(l => !l.Gap) >= 3 && lines.Count(l => l.Gap) >= 1, "guide lines show what it is in line with: " + lines.Count(l => !l.Gap) + " lines, " + lines.Count(l => l.Gap) + " gaps");
                    form.Drag("disk", 0, 0, 0, 23); int top = form.draft.Box(0, "disk").Top; form.Drag("disk", 0, 0, 3, -19); check(top > 220 && form.draft.Box(0, "disk") == new Rectangle(323, 204, 153, 112), "a corner snaps too: " + form.draft.Box(0, "disk"));
                    form.InvokeOnClick(form.Find<Flip>("assist"), EventArgs.Empty); form.Drag("disk", 1, 1, -3, 3); var free = form.draft.Box(0, "disk"); check(!form.assist && free.X != 323 && free.Y != 204, "without the help a box stays where it is put: " + free); form.InvokeOnClick(form.Find<Flip>("assist"), EventArgs.Empty); form.chosen = "disk"; form.Rebuild();
                    form.Press("Line up all boxes"); check(form.assist && form.draft.Box(0, "disk") == new Rectangle(323, 204, 153, 112), "one press lines up all boxes: " + form.draft.Box(0, "disk"));
                },
                delegate { photo("1c-boxes-tab"); for (int n = 0; n < 12 && form.draft.Text() != form.kept; n++) form.Undo(); check(form.draft.Text() == form.kept, "Undo takes all of that back"); form.chosen = null; form.Rebuild(); },
                delegate { form.Undo(); form.Press("Colors"); form.Press("theme1"); check(form.draft["flame_color"] == "2C7CFF", "ready-made colors change boxes and flames"); },
                delegate { photo("2-colors"); form.Undo(); form.Press("Flames"); }, delegate { photo("3-flames"); check(!Everything(form.body).OfType<Pick>().Any(), "no other kind of flames is offered"); check(form.saved["flame_file"] == "" && (form.stale || form.fireName == "fire.loop") && !File.ReadAllText(form.lookFile).Contains("flame_file="), "a look that named an older kind now has the best one: " + form.fireName); form.Press("Movement"); form.Find<Slide>("flame_speed").Drive(120); check(form.draft.Num("flame_speed") == 120, "a slider changes its value"); form.Undo(); form.Press("Flames"); form.Press("Custom color"); },
                delegate { form.Find<Rainbow>("tone").Drive(280); form.Find<Graph>("graph").Drive(0.8f, 0.7f); var want = Hue.Of(280, 0.8f, 1); check(form.draft["flame_color"] == Look.Hex(want) && form.draft.Num("flame_light") == 70 && form.Find<Slide>("flame_light").Value == 70 && !form.Find<Push>("ready0").Lit, "slider and graph give the flames their own color: " + form.draft["flame_color"] + " at " + form.draft.Num("flame_light") + "%"); },
                delegate { photo("3b-flames-custom"); string had = form.draft.Text(); form.Find<TextBox>("code").Text = "#00FF80"; check(form.draft["flame_color"] == "00FF80" && form.draft.Num("flame_light") == 100, "a typed code colors the flames"); form.Find<TextBox>("code").Text = "#00FFZZ"; check(form.draft["flame_color"] == "00FF80", "a wrong code changes nothing"); form.Undo(); check(form.draft.Text() == had, "Undo goes back to the color before"); form.Press("ready5"); check(form.draft["flame_color"] == "2C7CFF" && form.draft.Num("flame_light") == 70, "the ready-made colors still work"); form.Press("Colors"); form.Press("back"); },
                delegate { form.Find<Rainbow>("tone").Drive(230); check(form.draft["back"] == "000000", "black stays black until a spot in the graph is picked"); form.Find<Graph>("graph").Drive(0.6f, 0.2f); check(form.draft["back"] == Look.Hex(Hue.Of(230, 0.6f, 0.2f)), "the graph gives the background its own color: " + form.draft["back"]); },
                delegate { photo("3c-background-custom"); form.Find<TextBox>("code").Text = "123456"; check(form.draft["back"] == "123456", "a typed code is taken over exactly"); form.Undo(); int off = 0; for (int i = 0; i < 4096; i++) { var x = Color.FromArgb(i >> 8 << 4, (i >> 4 & 15) * 17, (i & 15) * 17); float a, b, d; Hue.From(x, out a, out b, out d); var y = Hue.Of(a, b, d); if (Math.Abs(x.R - y.R) + Math.Abs(x.G - y.G) + Math.Abs(x.B - y.B) > 1) off++; } check(off == 0, "4096 colors survive the way through the graph, wrong: " + off); form.Press("Readings"); },
                delegate { var c = form.Find<Pick>("drive"); notes.Add("drives offered: " + (c.Items.Count - 1)); check(c.Items.Count > 1, "the drives of this PC are offered"); c.Choose(c.Items.Count - 1); check(form.draft["drive"].Length == 1, "another drive is picked for the box at the bottom right"); form.Undo(); Sensors.PretendCards = 4; form.readBox = "gpu"; form.Rebuild(); }, delegate { }, delegate { },
                delegate { var c = form.Find<Pick>("card"); check(c != null && c.Items.Count == 5 && form.Find<Pick>("gpupage").Items.Count == 5, "a PC with four graphics cards is asked which one to show"); photo("4d-four-cards"); c.Choose(4); check(form.draft["card"].StartsWith("RTX PRO 6000") && form.apply.Enabled, "the picked card waits for Apply: " + form.draft["card"]); form.Undo(); check(form.draft["card"] == "", "and can be undone"); form.readBox = "disk"; form.Rebuild(); },
                delegate { photo("4-readings"); form.Press("Weather"); }, delegate { photo("4a-weather"); form.InvokeOnClick(form.Find<Flip>("skyon"), EventArgs.Empty); check(form.newPlace == Places.Off && !File.Exists(form.PlaceFile) && form.apply.Enabled, "switching the weather off waits for Apply"); }, delegate { photo("4a-weather-off"); form.InvokeOnClick(form.Find<Flip>("skyon"), EventArgs.Empty); check(form.newPlace == null, "and can be taken back"); }, delegate { form.InvokeOnClick(form.Find<Flip>("skyon"), EventArgs.Empty); check(form.Apply() && File.ReadAllText(form.PlaceFile) == Places.Off, "Apply switches it off"); }, delegate { form.InvokeOnClick(form.Find<Flip>("skyon"), EventArgs.Empty); check(form.newPlace == Places.Auto && form.Apply(), "and on again"); File.Delete(form.PlaceFile); }, delegate { Lookup = u => u.Contains("name=Reykjav") ? "{\"results\":[{\"id\":1,\"name\":\"Reykjavik\",\"latitude\":64.14,\"longitude\":-21.9,\"country\":\"Iceland\"},{\"id\":2,\"name\":\"Reykjavik Two\",\"latitude\":10,\"longitude\":10}]}" : "{}"; form.Find<TextBox>("city").Text = "Reykjavik"; form.Press("Find city"); }, delegate { photo("4b-city"); form.Find<Pick>("towns").Choose(1); check(form.newPlace != null && form.newPlace.StartsWith("64.14,-21.90|Reykjavik, Iceland") && !File.Exists(form.PlaceFile) && form.apply.Enabled, "a city is searched and picked, and waits for Apply"); },
                delegate { check(form.SkyText != "", "the remote says where the weather is for: " + form.SkyText); photo("4c-city-picked"); check(form.Apply() && File.ReadAllText(form.PlaceFile).StartsWith("64.14,-21.90|Reykjavik, Iceland") && form.newPlace == null, "Apply saves the city"); form.Press("Use this PC's location"); check(form.newPlace == Places.Auto && File.ReadAllText(form.PlaceFile).StartsWith("64.14"), "this PC's location waits for Apply too"); check(form.Apply() && File.ReadAllText(form.PlaceFile) == Places.Auto && !form.Dirty, "Apply saves the settings"); File.Delete(form.PlaceFile); }, delegate { }, delegate { check(on(), "the display has taken them over"); form.Press("Picture"); form.Find<Slide>("brightness").Drive(60); },
                delegate { }, delegate { photo("5-screen"); check(on() && form.saved.Num("brightness") != 60 && !File.ReadAllText(form.lookFile).Contains("brightness=60") && form.apply.Enabled, "brightness waits for Apply"); check(form.Apply() && form.saved.Num("brightness") == 60 && File.ReadAllText(form.lookFile).Contains("brightness=60"), "and Apply sends it"); form.Press("More"); form.Find<TextBox>("lookname").Text = "Test: look?"; form.Press("Save this look"); was = form.draft.Copy(); form.Press("Restart the USB screen"); check(form.restart.Busy, "the restart button asks the display"); },
                delegate { form.Press("Make a problem report"); var rep = Directory.Exists(Path.Combine(folder, "reports")) ? Directory.GetFiles(Path.Combine(folder, "reports")) : new string[0]; check(rep.Length == 1 && File.ReadAllText(rep[0]).Contains("--- this PC") && File.ReadAllText(rep[0]).IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0 && File.ReadAllText(rep[0]).IndexOf("Reykjav", StringComparison.OrdinalIgnoreCase) < 0, "a problem report is made, without the name of the user or the town"); check(form.link.RestartTaken && form.restartNote != null, "the display heard it: " + form.restartNote); photo("5b-restart"); form.Press("More"); check(!Everything(form.body).OfType<Label>().Any(x => x.Text == "New versions"), "nothing is said about updates as long as there is no website"); Updates(form, check, photo); form.Press("Picture"); form.Press("turn2"); },
                delegate { photo("6-tall"); check(form.Apply(), "the tall orientation is applied"); }, delegate { }, delegate { check(on() && form.link.Turn == 2, "the display shows the tall picture"); form.Edit(false); }, delegate { photo("7-tall-live"); form.Edit(true); form.Press("More"); form.Press("Load"); check(form.draft.Same(was), "a saved look is loaded again"); form.Turn(1); },
                delegate { form.tab = 4; form.Rebuild(); check(Everything(form.body).OfType<Flip>().Count(x => x.Name == "monitor") == Displays.All().Count, "every monitor has its own switch"); form.InvokeOnClick(form.Find<Flip>("window"), EventArgs.Empty); form.InvokeOnClick(form.Find<Flip>("monitor"), EventArgs.Empty); check(form.wall != null && !Screens.Load(folder).Any && form.apply.Enabled, "the window and a monitor wait for Apply"); form.SaveWall(); check(Screens.Load(folder).Window && Screens.Load(folder).On.Count == 1 && form.wall == null, "and are switched on by it"); form.InvokeOnClick(form.Find<Flip>("monitor"), EventArgs.Empty); form.InvokeOnClick(form.Find<Flip>("window"), EventArgs.Empty); form.SaveWall(); check(!Screens.Load(folder).Any, "and both are switched off again"); }, delegate { photo("5c-monitors"); Displays.Pretend = Enumerable.Range(0, 3).Select(i => new Display { Id = "p" + i, Gdi = "p" + i, Name = "Test " + i, Area = new Rectangle(i * 1920, 0, i == 2 ? 1080 : 1920, i == 2 ? 1920 : 1080), Main = i == 0 }).ToList(); form.listedAt = -9999; }, delegate { }, 
                delegate { var f = Everything(form.body).OfType<Flip>().Where(x => x.Name == "monitor").ToArray(); check(f.Length == 3, "newly connected screens appear by themselves: " + f.Length); if (f.Length == 3) { form.InvokeOnClick(f[1], EventArgs.Empty); form.InvokeOnClick(f[2], EventArgs.Empty); } },
                delegate { var p = Everything(form.body).OfType<Pick>().Where(x => x.Name == "monitorpage").ToArray(); check(p.Length == 2 && p[0].Index == 0, "each screen that is on has its own page choice"); string far = "\\\\?\\DISPLAY#DEL40A1#5&1&0"; form.Shows(z => z.On.Add(far)); form.Rebuild(); var gone = Everything(form.body).OfType<Flip>().Where(x => x.Name == "gone").ToArray(); check(gone.Length == 1 && gone[0].Text == "Monitor DEL40A1 (not connected)", "a monitor that is unplugged can still be switched off"); if (gone.Length == 1) form.InvokeOnClick(gone[0], EventArgs.Empty); check(!form.wall.On.Contains(far) && form.wall.On.Count == 2, "and is forgotten then"); form.Rebuild(); p = Everything(form.body).OfType<Pick>().Where(x => x.Name == "monitorpage").ToArray(); p[0].Choose(3); p[1].Choose(2); check(form.wall != null && !Screens.Load(folder).Any && form.apply.Enabled, "the pages wait for Apply"); },
                delegate { photo("5d-three-screens"); check(form.Apply(), "they are applied"); var z = Screens.Load(folder); check(z.On.Count == 2 && z.PageOf("p1") == 2 && z.PageOf("p2") == 1 && z.PageOf("p0") == -1 && form.link.Page == 0 && !form.Dirty, "two screens have two different pages, and the USB screen kept its own"); form.Find<Pick>("usbpage").Choose(4); check(form.page == 4 && form.link.Page == 0 && form.apply.Enabled, "the page of the USB screen waits for Apply too"); check(form.Apply(), "and is applied"); }, delegate { },
                delegate { check(form.link.Page == 4 && Screens.Load(folder).PageOf("p1") == 2, "the USB screen turned its page, the others did not"); form.Find<Pick>("usbpage").Choose(0); form.Apply(); form.InvokeOnClick(form.Find<Flip>("usb"), EventArgs.Empty); check(!UsbRest.Off(folder), "turning the USB screen off waits for Apply"); check(form.Apply() && UsbRest.Off(folder), "and is applied"); }, delegate { }, delegate { },
                delegate { photo("5e-usb-off"); var x = new ushort[Proto.W * Proto.H]; form.link.Picture(x); check(x.All(v => v == 0), "the USB screen is black, wrong points: " + x.Count(v => v != 0)); form.InvokeOnClick(form.Find<Flip>("usb"), EventArgs.Empty); form.Apply(); }, delegate { }, delegate { },
                delegate { var x = new ushort[Proto.W * Proto.H]; form.link.Picture(x); check(x.Any(v => v != 0) && !UsbRest.Off(folder), "and shows its picture again when it is turned on"); File.Delete(Path.Combine(folder, Screens.FileName)); var z = Screens.Read("monitor=a|b\npage=9|a|b\npage=-3|c\npage=|\npage=2|\npage=x|d\npage=4|a|b\nusb=0\nusb=7\npage=1|window\n"); check(z.PageOf("a|b") == 4 && z.PageOf("c") == -1 && z.PageOf("d") == -1 && z.PageOf("window") == 1 && z.UsbOff && z.Same(z.Copy()), "damaged lines about screens are ignored"); SmallScreens.Open = p => { throw new IOException("only pretended"); }; SmallScreens.Pretend = () => new[] { SmallPretend("2017-2-25"), SmallPretend("20080411") }.ToList(); form.tab = 4; form.Rebuild(); }, delegate { },
                delegate { photo("5g-small-new"); var f = Everything(form.body).OfType<Flip>().Where(x => x.Name == "small").ToArray(); check(f.Length == 1 && !f[0].On, "a small USB screen that is supported gets one switch, and it is off"); if (f.Length == 1) form.InvokeOnClick(f[0], EventArgs.Empty); }, delegate { },
                delegate { var p = Everything(form.body).OfType<Pick>().Where(x => x.Name == "smallturn").ToArray(); check(p.Length == 1 && form.apply.Enabled && Screens.Load(folder).Small.Count == 0, "turning it on waits for Apply"); if (p.Length == 1) p[0].Choose(1); check(form.Apply() && Screens.Load(folder).Small.Values.SequenceEqual(new[] { 90 }), "and is applied, turned to the right"); form.Rebuild(); }, delegate { },
                delegate { photo("5h-small-on"); SmallScreens.Pretend = () => new List<SmallScreen>(); form.Rebuild(); var g = Everything(form.body).OfType<Flip>().Where(x => x.Name == "smallgone").ToArray(); check(g.Length == 1, "one that is unplugged can still be switched off"); if (g.Length == 1) form.InvokeOnClick(g[0], EventArgs.Empty); check(form.Apply() && Screens.Load(folder).Small.Count == 0, "and is forgotten then"); SmallScreens.Pretend = null; File.Delete(Path.Combine(folder, Screens.FileName)); form.wall = null; form.Rebuild(); },
                delegate { if (part == "") fits(); form.tab = 4; form.Rebuild(); form.Turn(1); },
                delegate { form.tab = 0; form.Rebuild(); }, delegate { check(form.page == 1 && form.link.Page == 0 && form.apply.Enabled, "an arrow only shows the page here, the screen waits for Apply"); photo("8-page2"); form.Turn(-1); form.tab = 4; form.Rebuild(); var mine = form.draft.Copy(); bool other = !mine.Same(form.normal) && form.reset.Enabled; form.Press("Back to default"); check(other && form.draft.Same(form.normal) && !form.saved.Same(form.normal) && form.apply.Enabled && !form.reset.Enabled, "one press puts everything back to default here, and it waits for Apply");
                    form.Undo(); check(form.draft.Same(mine) && form.apply.Enabled == !mine.Same(form.saved) && form.reset.Enabled, "Undo brings the own look back after that"); form.Press("Back to default"); check(form.Apply() && form.draft.Same(form.normal) && form.saved.Same(form.normal), "and Apply puts the default on the screen"); check(File.Exists(Path.Combine(folder, "looks", "Test look.ini")) || Directory.GetFiles(Path.Combine(folder, "looks")).Length > 0, "saved looks are kept"); }, delegate { }, delegate { check(on() && form.link.Turn == form.normal.Turn, "the display shows the default look"); photo("9-normal"); check(form.Strays == 0, "no key was taken"); },
                delegate {
                    form.Press("Style"); form.Press("AI team"); form.before.Clear();
                    string file = Path.Combine(folder, TeamOptions.FileName); string beforeTeam = File.Exists(file) ? File.ReadAllText(file) : null; int pageWas = form.page;
                    check(form.PageCount == 6 && !form.Find<Flip>("teamOn").On && form.savedTeam.Accept(6) == 0, "the AI page starts off and the remote has six pages");
                    form.InvokeOnClick(form.Find<Flip>("teamOn"), EventArgs.Empty); form.Find<Pick>("teamProgram0").Choose(1); form.Find<TextBox>("teamName0").Text = "My helper";
                    check(form.teamDraft.On && form.teamDraft.App[0] == 1 && form.teamDraft.Label[0] == "My helper" && form.PageCount == 6 && form.apply.Enabled && (File.Exists(file) ? File.ReadAllText(file) : null) == beforeTeam && form.link.Page == 0 && form.page == TeamOptions.Page, "the switch, program and name show the page in the picture and wait for Apply");
                    form.Undo(); form.Undo(); form.Undo();
                    check(!form.teamDraft.On && form.teamDraft.App[0] == 0 && form.teamDraft.Label[0] == "" && !form.Dirty && form.page == pageWas && (File.Exists(file) ? File.ReadAllText(file) : null) == beforeTeam, "Undo takes the three choices back without saving them");
                    form.InvokeOnClick(form.Find<Flip>("teamOn"), EventArgs.Empty); form.Find<TextBox>("teamName0").Text = "My helper";
                    check(form.Apply() && form.PageCount == 7 && TeamOptions.Load(folder).Label[0] == "My helper" && !File.ReadAllText(form.lookFile).Contains("My helper") && form.onScreen == TeamOptions.Page, "one press of Apply adds the page, sends it to the screen and keeps the name out of the look");
                    form.Turn(1); bool gone = form.page == 0; form.Turn(-1); check(gone && form.page == TeamOptions.Page && !form.Moved, "the arrows go past the AI page and back to it");
                }, delegate { }, delegate { },
                delegate {
                    bool shown = form.link.Page == TeamOptions.Page; form.InvokeOnClick(form.Find<Flip>("teamOn"), EventArgs.Empty); form.Undo();
                    check(shown && form.teamDraft.On && form.savedTeam.On && form.PageCount == 7 && form.link.Page == TeamOptions.Page, "Undo keeps the AI page on the screen");
                    form.InvokeOnClick(form.Find<Flip>("teamOn"), EventArgs.Empty); form.Find<TextBox>("teamName0").Text = ""; form.Apply();
                }, delegate { }, delegate { },
                delegate { check(form.PageCount == 6 && form.page == 0 && form.link.Page == 0 && !TeamOptions.Load(folder).On && RemoteLink.Load(form.pageFile) == 0, "switching off the page while it shows brings Main back"); form.before.Clear(); form.Press("Style"); },
                delegate { form.ClientSize = new Size(1920, 1001); form.Place(); form.Invalidate(); }, delegate { photo("10-full-customize"); form.Edit(false); form.Place(); }, delegate { int rows = form.names.Count(x => x.Visible); form.InvokeOnClick(form.names[2], EventArgs.Empty); bool two = form.page == 2 && form.onScreen == 0 && form.link.Page == 0; form.InvokeOnClick(form.names[0], EventArgs.Empty); check(rows == 6 && two && form.page == 0, "every page has a button on the front, and it only shows the page here"); var b = form.Screen0; photo("11-full"); check(b.Width <= form.ClientSize.Width * 0.42 && Math.Abs(b.X + b.Width / 2 - form.ClientSize.Width / 2) < 3, "full screen keeps the picture small and in the middle: " + b + " in " + form.ClientSize);
                    var seen = new HashSet<int>(); for (int y = 60; y < 1000; y += 9) for (int x = 3; x < 1900; x += 9) seen.Add(form.Backing.Map.GetPixel(x, y).ToArgb()); check(seen.Count > 200, "the background has depth: " + seen.Count + " shades"); var arrow = form.left; using (var bit = new Bitmap(arrow.Width, arrow.Height)) { arrow.DrawToBitmap(bit, new Rectangle(0, 0, bit.Width, bit.Height)); check(bit.GetPixel(0, 0) == form.Backing.Map.GetPixel(arrow.Left, arrow.Top) && bit.GetPixel(bit.Width - 1, bit.Height - 1) == form.Backing.Map.GetPixel(arrow.Right - 1, arrow.Bottom - 1), "the arrows lie on the background without a square around them"); }
                    notes.Add("full screen: background made in " + form.Backing.BuildMs + " ms, one picture takes " + (form.paintTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, form.paints)).ToString("0.0") + " ms on average"); } };
            if (part == "fit") steps = new List<Action> { delegate { form.Edit(true); }, fits }; int n0 = 0; bool waited = false; var t = new System.Windows.Forms.Timer { Interval = 1100 };
            t.Tick += delegate { if (n0 >= steps.Count) { t.Stop(); form.draft = form.saved.Copy(); notes.Add(bad == 0 ? "TOUR ALL PASSED" : "TOUR FAILED " + bad); File.WriteAllLines(Path.Combine(folder, "tour.txt"), notes.ToArray()); form.Close(); return; } try { steps[n0](); } catch (Exception e) { bad++; notes.Add("FAIL  step " + n0 + " " + e); } n0++; bool waits = n0 < steps.Count && steps[n0].Method.GetMethodBody().GetILAsByteArray().Length <= 2; t.Interval = waits || waited ? 1100 : 750; waited = waits; };
            t.Start(); Application.Run(form); return bad == 0 ? 0 : 4;
        }
    }
}
