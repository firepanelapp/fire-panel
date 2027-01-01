// The dark buttons, sliders and switches of the remote.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PanelApp
{
    static class Skin
    {
        public static readonly Color Back = Color.FromArgb(15, 14, 18), Side = Color.FromArgb(24, 23, 28), Card = Color.FromArgb(34, 32, 39), Field = Color.FromArgb(50, 47, 56), Text1 = Color.FromArgb(255, 243, 224), Text2 = Color.FromArgb(214, 196, 178), Amber = Color.FromArgb(255, 176, 64), Dim = Color.FromArgb(86, 82, 92), Red = Color.FromArgb(255, 98, 78);
        // What is behind a control: a piece of the backdrop, or the plain color of a panel.
        public static void Under(Graphics g, Control c) { var f = c.Parent as RemoteForm; if (f != null && f.Backing.Map != null) f.Backing.Under(g, c); else g.Clear(c.Parent == null ? Side : c.Parent.BackColor); }
        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); d = Math.Min(d, Math.Min(r.Width, r.Height)); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
    }

    abstract class Part : Control
    {
        protected bool Over, Down;
        protected Part() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true); TabStop = true; Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { Over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Press(); e.Handled = true; } base.OnKeyDown(e); }
        protected virtual void Press() { OnClick(EventArgs.Empty); }
    }

    // A button. Main ones are filled, a picked one (a tab, a choice) is lit.
    sealed class Push : Part
    {
        public bool Strong, Lit; public Color[] Sample; public Color? Swatch; public Image Shot; public string Symbol;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float s = g.DpiX / 96f; var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color fill = Strong && Enabled ? (Down ? Color.FromArgb(214, 122, 24) : Over ? Color.FromArgb(255, 172, 70) : Color.FromArgb(240, 146, 40)) : Lit ? Color.FromArgb(82, 50, 24) : Down ? Color.FromArgb(90, 52, 24) : Over && Enabled ? Color.FromArgb(62, 56, 62) : Skin.Field;
            if (Swatch.HasValue) fill = Swatch.Value;
            using (var p = Skin.Round(r, 12 * s)) { using (var b = new SolidBrush(fill)) g.FillPath(b, p); using (var pen = new Pen(Focused || Lit || (Over && Enabled) ? Skin.Amber : Skin.Dim, (Lit ? 2 : 1) * s)) g.DrawPath(pen, p); }
            var box = r; if (Shot != null) { float m = 7 * s, h = Math.Max(10, Math.Min((r.Width - 2 * m) * Shot.Height / Shot.Width, r.Height - m - 23 * s)), wide = h * Shot.Width / Shot.Height; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(Shot, r.X + (r.Width - wide) / 2, r.Y + m, wide, h); box = RectangleF.FromLTRB(r.X, r.Y + m + h, r.Right, r.Bottom); }
            if (Symbol != null) { using (var f = new Font("Segoe MDL2 Assets", 13)) using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var b = new SolidBrush(Lit || Over ? Skin.Amber : Skin.Text2)) { g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.DrawString(Symbol, f, b, new RectangleF(r.X, r.Y + 5 * s, r.Width, r.Height * 0.5f), mid); } box = RectangleF.FromLTRB(r.X, r.Y + r.Height * 0.52f, r.Right, r.Bottom - 2 * s); }
            if (Sample != null) { float d = 11 * s, x = r.X + 9 * s; foreach (var c in Sample) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x, r.Y + (r.Height - d) / 2, d, d); using (var pen = new Pen(Skin.Dim, 1)) g.DrawEllipse(pen, x, r.Y + (r.Height - d) / 2, d, d); x += d * 0.72f; } box = RectangleF.FromLTRB(x + 2 * s, r.Y, r.Right, r.Bottom); }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap }) using (var b = new SolidBrush(!Enabled ? Color.FromArgb(142, 136, 146) : Strong ? Color.FromArgb(30, 16, 6) : Skin.Text1)) { float need = g.MeasureString(Text, Font, 5000, sf).Width, room = box.Width - 8 * s, k = room > 10 && need > room ? Math.Max(0.7f, room / need) : 1; var f = k < 1 ? new Font(Font.FontFamily, Font.Size * k, Font.Style, Font.Unit) : Font; try { g.DrawString(Text, f, b, box, sf); } finally { if (f != Font) f.Dispose(); } }
        }
    }

    sealed class Flip : Part      // a switch with its text
    {
        public bool On; public event EventHandler Changed;
        protected override void OnClick(EventArgs e) { On = !On; Invalidate(); if (Changed != null) Changed(this, e); base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float s = g.DpiX / 96f, h = 20 * s, w = 38 * s, y = (Height - h) / 2, x = Width - w - 2;
            using (var p = Skin.Round(new RectangleF(x, y, w, h), h)) { using (var b = new SolidBrush(On ? Color.FromArgb(240, 146, 40) : Skin.Field)) g.FillPath(b, p); using (var pen = new Pen(Focused || Over ? Skin.Amber : Skin.Dim, s)) g.DrawPath(pen, p); }
            float k = h - 6 * s; using (var b = new SolidBrush(On ? Color.White : Skin.Text2)) g.FillEllipse(b, On ? x + w - k - 3 * s : x + 3 * s, y + 3 * s, k, k);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter }) using (var b = new SolidBrush(Skin.Text1)) { float room = x - 4 * s, need = g.MeasureString(Text, Font, 5000, sf).Width; var f = need > room && room > 0 ? new Font(Font.FontFamily, Math.Max(1f, Font.Size * room / need * 0.97f), Font.Style, Font.Unit) : Font; try { g.DrawString(Text, f, b, new RectangleF(0, 0, room, Height), sf); } finally { if (f != Font) f.Dispose(); } }
        }
    }

    // A slider with its name above on the left and the value on the right.
    sealed class Slide : Part
    {
        public int Min, Max = 100, Value, Step = 1; public Func<int, string> Say = v => v.ToString(); public event EventHandler Begin, Moved, Done; bool held;
        float S { get { return DeviceDpi0 / 96f; } } static float dpi; static float DeviceDpi0 { get { if (dpi == 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX; return dpi; } }
        void To(int x) { float a = 10 * S, w = Width - 2 * a; int v = Min + (int)Math.Round(Math.Max(0, Math.Min(1, (x - a) / w)) * (Max - Min) / Step) * Step; Set(v); }
        void Set(int v) { v = Math.Max(Min, Math.Min(Max, v)); if (v == Value) return; Value = v; Invalidate(); if (Moved != null) Moved(this, EventArgs.Empty); }
        void Tell(EventHandler h) { if (h != null) h(this, EventArgs.Empty); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; held = true; Tell(Begin); To(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (held) To(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (held) { held = false; Tell(Done); } }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) { Tell(Begin); Set(Value + (e.KeyCode == Keys.Left ? -Step : Step)); Tell(Done); e.Handled = true; } else base.OnKeyDown(e); }
        public void Drive(int v) { Tell(Begin); Set(v); Tell(Done); }      // for the tests
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float a = 10 * S, w = Width - 2 * a, y = Height - 14 * S, x = a + w * (Value - Min) / Math.Max(1, Max - Min);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; using (var far = new StringFormat { Alignment = StringAlignment.Far }) using (var b = new SolidBrush(Skin.Text1)) using (var b2 = new SolidBrush(Skin.Amber)) { g.DrawString(Text, Font, b, 0, 1); g.DrawString(Say(Value), Font, b2, new RectangleF(0, 1, Width, 24 * S), far); }
            using (var pen = new Pen(Skin.Field, 6 * S) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, 4 * S, y, Width - 4 * S, y); using (var pen = new Pen(Color.FromArgb(240, 146, 40), 6 * S) { StartCap = LineCap.Round, EndCap = LineCap.Round }) if (Value > Min) g.DrawLine(pen, 4 * S, y, x, y);
            float r = (held || Over ? 9 : 8) * S; using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r); using (var pen = new Pen(Focused ? Skin.Amber : Skin.Dim, 2 * S)) g.DrawEllipse(pen, x - r, y - r, 2 * r, 2 * r);
        }
    }

    static class Hue      // hue 0 to 360, the other two 0 to 1
    {
        public static Color Of(float h, float s, float v)
        {
            h = (h % 360 + 360) % 360 / 60; Func<int, int> f = n => { float k = (n + h) % 6; return (int)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); }; return Color.FromArgb(f(5), f(3), f(1));
        }
        public static void From(Color c, out float h, out float s, out float v)
        {
            float a = Math.Max(c.R, Math.Max(c.G, c.B)), b = Math.Min(c.R, Math.Min(c.G, c.B)), d = a - b; v = a / 255; s = a == 0 ? 0 : d / a; h = d == 0 ? 0 : a == c.R ? (c.G - c.B) / d : a == c.G ? 2 + (c.B - c.R) / d : 4 + (c.R - c.G) / d; h *= 60; if (h < 0) h += 360;
        }
    }

    // The color graph: left to right from pale to strong, top to bottom from bright to dark (down to Low).
    sealed class Graph : Part
    {
        public float Tone, Sat, Val, Low; public event EventHandler Begin, Moved; bool held;
        public Graph() { Cursor = Cursors.Cross; }
        void Tell(EventHandler h) { if (h != null) h(this, EventArgs.Empty); }
        void Set(float a, float b) { a = Math.Max(0, Math.Min(1, a)); b = Math.Max(Low, Math.Min(1, b)); if (a == Sat && b == Val) return; Sat = a; Val = b; Invalidate(); Tell(Moved); }
        void To(Point p) { Set(p.X / (float)Math.Max(1, Width - 1), 1 - p.Y / (float)Math.Max(1, Height - 1) * (1 - Low)); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; held = true; Tell(Begin); To(e.Location); }
        protected override void OnMouseMove(MouseEventArgs e) { if (held) To(e.Location); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); held = false; }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int x = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0, y = e.KeyCode == Keys.Down ? -1 : e.KeyCode == Keys.Up ? 1 : 0; if (x == 0 && y == 0) { base.OnKeyDown(e); return; } Tell(Begin); Set(Sat + x * 0.01f, Val + y * 0.01f); e.Handled = true;
        }
        public void Drive(float a, float b) { Tell(Begin); Set(a, b); }      // for the tests
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var r = new Rectangle(0, 0, Width, Height); var big = Rectangle.Inflate(r, 1, 1); float s = g.DpiX / 96f;
            using (var b = new LinearGradientBrush(big, Color.White, Hue.Of(Tone, 1, 1), 0f)) g.FillRectangle(b, r); using (var b = new LinearGradientBrush(big, Color.FromArgb(0, 0, 0, 0), Color.FromArgb((int)(255 * (1 - Low)), 0, 0, 0), 90f)) g.FillRectangle(b, r);
            using (var pen = new Pen(Focused ? Skin.Amber : Skin.Dim, s)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); g.SmoothingMode = SmoothingMode.AntiAlias; float k = 7 * s, x = Math.Max(k + 1, Math.Min(Width - k - 2, Sat * Width)), y = Math.Max(k + 1, Math.Min(Height - k - 2, (1 - Val) / (1 - Low) * Height));
            using (var b = new SolidBrush(Hue.Of(Tone, Sat, Val))) g.FillEllipse(b, x - k, y - k, 2 * k, 2 * k); using (var pen = new Pen(Color.Black, 4 * s)) g.DrawEllipse(pen, x - k, y - k, 2 * k, 2 * k); using (var pen = new Pen(Color.White, 2 * s)) g.DrawEllipse(pen, x - k, y - k, 2 * k, 2 * k);
        }
    }

    // The rainbow slider: which color the graph shows.
    sealed class Rainbow : Part
    {
        public float Tone; public event EventHandler Begin, Moved; bool held;
        void Tell(EventHandler h) { if (h != null) h(this, EventArgs.Empty); }
        void Set(float v) { v = Math.Max(0, Math.Min(359, v)); if (v == Tone) return; Tone = v; Invalidate(); Tell(Moved); }
        float Edge { get { return Height / 2f; } }
        void To(int x) { Set((x - Edge) / Math.Max(1, Width - 2 * Edge) * 359); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; held = true; Tell(Begin); To(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (held) To(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); held = false; }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) { Tell(Begin); Set(Tone + (e.KeyCode == Keys.Left ? -1 : 1)); e.Handled = true; } else base.OnKeyDown(e); }
        public void Drive(float v) { Tell(Begin); Set(v); }      // for the tests
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float s = g.DpiX / 96f, a = Edge, w = Width - 2 * a, y = Height / 2f; var r = new RectangleF(1, y - 6 * s, Width - 3, 12 * s);
            using (var b = new LinearGradientBrush(new RectangleF(a - 1, 0, w + 2, Height), Color.Red, Color.Red, 0f) { WrapMode = WrapMode.TileFlipX, InterpolationColors = new ColorBlend { Positions = new[] { 0, 1 / 6f, 2 / 6f, 3 / 6f, 4 / 6f, 5 / 6f, 1 }, Colors = new[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red } } }) using (var p = Skin.Round(r, 12 * s)) g.FillPath(b, p);
            float k = 8 * s, x = a + w * Tone / 359; using (var b = new SolidBrush(Hue.Of(Tone, 1, 1))) g.FillEllipse(b, x - k, y - k, 2 * k, 2 * k); using (var pen = new Pen(Focused || Over ? Skin.Amber : Color.White, 2.5f * s)) g.DrawEllipse(pen, x - k, y - k, 2 * k, 2 * k);
        }
    }

    // A dark drop-down list: a button that opens a menu.
    sealed class Pick : Part
    {
        public readonly System.Collections.Generic.List<object> Items = new System.Collections.Generic.List<object>(); int index; public event EventHandler Picked; ContextMenuStrip menu;
        public int Index { get { return index; } set { index = value; Invalidate(); } }
        public void Choose(int n) { Index = n; if (Picked != null) Picked(this, EventArgs.Empty); }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e); if (menu != null) menu.Dispose(); menu = new ContextMenuStrip { Renderer = new Dark(), ShowImageMargin = false, BackColor = Skin.Field, ForeColor = Skin.Text1, Font = Font, MinimumSize = new Size(Width, 0) };
            for (int i = 0; i < Items.Count; i++) { int n = i; var one = new ToolStripMenuItem(Items[i].ToString().Replace("&", "&&")) { ForeColor = i == index ? Skin.Amber : Skin.Text1 }; one.Click += delegate { Choose(n); }; menu.Items.Add(one); }
            menu.Show(this, new Point(0, Height));
        }
        protected override void Dispose(bool all) { if (all && menu != null) { var m = menu; menu = null; if (!m.Visible) m.Dispose(); } base.Dispose(all); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Skin.Under(g, this); g.SmoothingMode = SmoothingMode.AntiAlias; float s = g.DpiX / 96f; var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Skin.Round(r, 10 * s)) { using (var b = new SolidBrush(Over ? Color.FromArgb(62, 56, 62) : Skin.Field)) g.FillPath(b, p); using (var pen = new Pen(Focused || Over ? Skin.Amber : Skin.Dim, s)) g.DrawPath(pen, p); }
            float x = r.Right - 16 * s, y = r.Y + r.Height / 2, a = 4 * s; using (var pen = new Pen(Skin.Amber, 2 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, new[] { new PointF(x - a, y - a / 2), new PointF(x, y + a / 2), new PointF(x + a, y - a / 2) });
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter }) using (var b = new SolidBrush(Skin.Text1)) { string say = index >= 0 && index < Items.Count ? Items[index].ToString() : ""; float room = r.Width - 34 * s, need = g.MeasureString(say, Font, 5000, sf).Width; var f = need > room ? new Font(Font.FontFamily, Font.Size * Math.Max(0.1f, room / need * 0.97f), Font.Style, Font.Unit) : Font; try { g.DrawString(say, f, b, new RectangleF(r.X + 8 * s, r.Y, room, r.Height), sf); } finally { if (f != Font) f.Dispose(); } }
        }
        sealed class Dark : ToolStripProfessionalRenderer
        {
            public Dark() : base(new Tints()) { RoundedEdges = false; }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { using (var b = new SolidBrush(e.Item.Selected ? Color.FromArgb(96, 58, 28) : Skin.Field)) e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size)); }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Skin.Field); }
            sealed class Tints : ProfessionalColorTable { public override Color MenuBorder { get { return Skin.Dim; } } }
        }
    }
}