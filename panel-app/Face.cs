// Draws the pages: dark cards with large readings that fill the whole screen. The gaps between them belong to the fire.
// In the lower part the cards are like dark glass: the flames are seen through them everywhere but at the letters, which keep a dark edge.
// Where the cards are, their colours and their readings come from the look (Look.cs). The normal look is the one the owner approved.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PanelApp
{
    public sealed partial class Face : IDisposable
    {
        public const int W = 480, H = 320, Pages = 6, StripH = 112;   // the size of the fire pictures, and how high the part with moving flames is
        static readonly Color CardMark = Color.FromArgb(16, 7, 3), RimMark = Color.FromArgb(104, 59, 0), RimLowMark = Color.FromArgb(255, 145, 0), TrackMark = Color.FromArgb(84, 48, 8);
        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        readonly Color Cream, Soft, Orange, Fill, Track, Card, Rim, RimLow, Amber, Hot, Ground;
        readonly Look look; readonly int turn, cw, ch; readonly bool none, halo;      // none: there are no boxes. Halo: letters straight on a picture get a soft edge, so they can be read on every one.
        bool See { get { return look.Is("flames") && (none || look.Num("flame_inside") > 0); } }

        readonly Bitmap canvas; readonly Bitmap[] back = new Bitmap[Pages]; readonly bool[][] gap = new bool[Pages][], glass = new bool[Pages][], fire = new bool[Pages][], low = new bool[Pages][]; readonly int[][] lowAt = new int[Pages][], plain = new int[Pages][]; readonly byte[][] near = new byte[Pages][]; readonly ushort[][] weak = new ushort[Pages][]; byte[] freed; int freedPage = -1;
        readonly int[] from = new int[W * H];                     // for each panel pixel the fire pixel behind it, or -1
        readonly Graphics g;
        internal static string MissingFont = "";      // for tests: pretend a font is missing on a stripped Windows
        static string PickFont(params string[] names) { foreach (string n in names) if (MissingFont == "" || !n.StartsWith(MissingFont, StringComparison.OrdinalIgnoreCase)) using (var f = F(n, 20)) if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) return n; return names[names.Length - 1]; }
        static readonly string boldName = PickFont("Bahnschrift SemiBold", "Segoe UI Semibold", "Arial"), thinName = PickFont("Bahnschrift", "Segoe UI", "Arial");
        static string BoldName { get { return MissingFont == "" ? boldName : PickFont("Bahnschrift SemiBold", "Segoe UI Semibold", "Arial"); } }
        static string ThinName { get { return MissingFont == "" ? thinName : PickFont("Bahnschrift", "Segoe UI", "Arial"); } }
        readonly float capTop, capBottom;                         // where a capital letter starts and ends, for a font of size 1
        readonly StringFormat left = new StringFormat(StringFormat.GenericTypographic), right = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far }, mid = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center };

        static Font F(string name, float px) { try { return new Font(name, px, FontStyle.Regular, GraphicsUnit.Pixel); } catch (ArgumentException) { var d = SystemFonts.DefaultFont; return new Font(d.FontFamily, px, d.Style, GraphicsUnit.Pixel); } }
        static Color Dark(Color c, double k) { return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k)); }

        public Face(bool flip) : this(Turned(flip)) { }
        static Look Turned(bool flip) { var l = new Look(); if (flip) l.Put("turn", 1); return l; }
        public static Color Dimmed(Color c, int light) { return light >= 100 ? c : Color.FromArgb(c.R * light / 100, c.G * light / 100, c.B * light / 100); }
        readonly int light, readyLayout;
        public Face(Look l) : this(l, 100) { }
        // Light below 100 dims the picture itself. The backlight of the panel is left alone.
        public Face(Look l, int percent) : this(l, percent, Size.Empty) { }
        Face(Look l, int percent, Size any)
        {
            light = Math.Max(5, Math.Min(100, percent));
            look = l.Copy(); readyLayout = look.Upright || look.Box(0, "fps").Width != 233 ? -1 : look.ReadyIndex(); turn = look.Turn; cw = look.W; ch = look.H; if (!any.IsEmpty) { pw = any.Width; ph = any.Height; var u = Units(pw, ph); sx = u.Width / (float)cw; sy = u.Height / (float)ch; cw = u.Width; ch = u.Height; big = Math.Min(pw / (float)cw, ph / (float)ch); }
            Cream = look.Col("text"); Soft = look.Col("label"); Orange = look.Col("title"); Fill = look.Col("bar"); Card = look.Behind; none = look.NoBoxes; halo = none && look.Plain && look["picture"] != ""; RimLow = look.Col("rim"); Amber = look.Col("warm"); Hot = look.Col("hot"); Ground = look.Col("back");
            Rim = RimLow == RimLowMark ? RimMark : Dark(RimLow, 0.36); Track = Fill == Color.FromArgb(255, 172, 70) ? TrackMark : Dark(Fill, 0.3);
            var fam = Bold(20).FontFamily; int style = fam.IsStyleAvailable(FontStyle.Regular) ? (int)FontStyle.Regular : fam.IsStyleAvailable(FontStyle.Bold) ? (int)FontStyle.Bold : (int)FontStyle.Italic;
            using (var p = new GraphicsPath()) { p.AddString("H", fam, style, 100, new PointF(0, 0), StringFormat.GenericTypographic); var r = p.GetBounds(); capTop = r.Top / 100; capBottom = r.Bottom / 100; }
            canvas = new Bitmap(pw > 0 ? pw : cw, pw > 0 ? ph : ch, PixelFormat.Format32bppRgb);
            g = Graphics.FromImage(canvas); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            if (pw > 0) { g.ScaleTransform(big, big); return; }
            // Upright, the middle of the flames is shown, along the bottom.
            for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int fx = look.Upright ? x + (W - cw) / 2 : x, fy = look.Upright ? y - (ch - H) : y; from[At(x, y, turn)] = fy < 0 ? -1 : fy * W + fx; }
        }

        public static Rectangle[] BoxesOf(int page) { return new Look().BoxesShown(page); }

        // The cards of a page, and which pixels are left to the fire. Made when a page is shown for the first time.
        void Ready(int n)
        {
            if (back[n] != null) return; var boxes = look.BoxesShown(n);
            var bmp = new Bitmap(cw, ch, PixelFormat.Format32bppRgb); bool still = Cards(bmp, boxes, Ground, Card, Rim, RimLow, true); if (still) Fine(bmp); var mask = new bool[W * H]; var rim = new bool[W * H]; var inside = new bool[W * H]; var line = new int[cw]; int top = ch - StripH; bool see = See, lines = look.Line > 0;
            // Anything still pure black in this second drawing is outside every card, and what has exactly the color of a card is inside, whatever the real colors are.
            using (var mark = new Bitmap(cw, ch, PixelFormat.Format32bppRgb))
            {
                Cards(mark, boxes, Color.Black, CardMark, RimMark, RimLowMark); var d = mark.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); int card = CardMark.ToArgb() & 0xFFFFFF;
                try { for (int y = 0; y < ch; y++) { Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), line, 0, cw); for (int x = 0; x < cw; x++) { int c = line[x] & 0xFFFFFF, i = At(x, y, turn); if (none) { inside[i] = see && y >= top; continue; } mask[i] = c == 0 && !still; rim[i] = lines && c != 0 && c != card && !still; inside[i] = see && (c == card || !lines && c != 0) && y >= top; } } } finally { mark.UnlockBits(d); }
            }
            back[n] = bmp; rims[n] = rim; gap[n] = mask; glass[n] = inside; plain[n] = Pixels(bmp); near[n] = new byte[cw * ch]; Share(n, null);
        }
        int[] Pixels(Bitmap b)
        {
            var o = new int[cw * ch]; var d = b.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < ch; y++) Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), o, y * cw, cw); } finally { b.UnlockBits(d); } return o;
        }

        // How dark it is around a letter, 0 to 100. 100 is on it or right beside it, where no flame goes. From there the shadow fades out softly in all directions, so it has the shape of the letter.
        // Until v0.20.3 it was grown sideways and up and down, which made a box around every number. (Asked for by the owner on 29 December 2026.)
        const int Reach = 5; static readonly byte[][] shadow = Shadows();
        static byte[][] Shadows()
        {
            var all = new byte[4][]; for (int soft = 0; soft < 4; soft++) { all[soft] = new byte[(2 * Reach + 1) * (2 * Reach + 1)]; for (int b = -Reach; b <= Reach; b++) for (int a = -Reach; a <= Reach; a++) all[soft][(b + Reach) * (2 * Reach + 1) + a + Reach] = Dark(Math.Sqrt(a * a + b * b) + soft * 0.3); all[soft][(2 * Reach + 1) * Reach + Reach] = 100; } return all;
        }
        static byte Dark(double far) { if (far <= 1.9) return 100; double t = Math.Min(1, (far - 1.9) / 3.3); return (byte)(94 * (1 - t * t * (3 - 2 * t))); }
        byte[] Near(int n, int[] now)
        {
            var was = plain[n]; var o = new byte[cw * ch]; int top = ch - StripH, side = 2 * Reach + 1;
            for (int y = top; y < ch; y++) for (int x = 0; x < cw; x++)
                {
                    int i = y * cw + x, c = now[i], p = was[i]; if (((c ^ p) & 0xFFFFFF) == 0 || !glass[n][At(x, y, turn)]) continue;
                    // The soft rim of a letter counts less than its middle.
                    int much = Math.Max(Math.Abs((c >> 16 & 255) - (p >> 16 & 255)), Math.Max(Math.Abs((c >> 8 & 255) - (p >> 8 & 255)), Math.Abs((c & 255) - (p & 255)))); var s = shadow[much > 130 ? 0 : much > 80 ? 1 : much > 40 ? 2 : 3];
                    for (int b = Math.Max(-Reach, top - y); b <= Reach && y + b < ch; b++) for (int a = Math.Max(-Reach, -x); a <= Reach && x + a < cw; a++) { byte v = s[(b + Reach) * side + a + Reach]; int k = i + b * cw + a; if (v > o[k]) o[k] = v; }
                }
            return o;
        }
        // Shares the picture between text and flames. Old: where text was a moment ago. It stays free of flames until the old number has faded.
        void Share(int n, byte[] old)
        {
            var area = (bool[])gap[n].Clone(); var edge = Edge(n); var strip = new bool[W * H]; var at = new List<int>(); var w = new ushort[W * H]; int top = ch - StripH, most = none ? 256 : look.Num("flame_inside") * 256 / 100;
            for (int i = 0; i < w.Length; i++) w[i] = 256;
            for (int y = top; y < ch; y++) for (int x = 0; x < cw; x++)
                {
                    int i = At(x, y, turn), k = y * cw + x; if (glass[n][i]) { int t = Math.Max(near[n][k], edge[k]); if (t < 100 && (old == null || old[k] < 100)) { area[i] = true; float up = Math.Min(1, (y - top) / 34f); w[i] = (ushort)(most * up * up * (3 - 2 * up) * (1 - t / 100f)); } } else if (area[i] && edge[k] == 100) w[i] = 150;
                    strip[i] = area[i]; if (strip[i]) at.Add(i);
                }
            fire[n] = area; low[n] = strip; lowAt[n] = at.ToArray(); weak[n] = w;
        }
        // The old numbers have faded by now, so the flames may go there again.
        public bool HoldText;
        public void Release(int page) { if (HoldText || freed == null || freedPage != page) return; freed = null; Share(page, null); }
        public bool[] Glass(int page) { if (page == TeamOptions.Page) return campGlass ?? (campGlass = new bool[W * H]); Ready(page); return glass[page]; }

        // The page without letters as the panel has it, so a number that changes knows what is behind it.
        readonly ushort[][] grounds = new ushort[Pages][];
        public ushort[] GroundOf(int page)
        {
            if (page == TeamOptions.Page) return campGround ?? (campGround = new ushort[W * H]); Ready(page); if (grounds[page] != null) return grounds[page]; var o = new ushort[W * H]; var p = plain[page]; for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int c = p[y * cw + x]; o[At(x, y, turn)] = Rgb565(light == 100 ? c : ((c >> 16 & 255) * light / 100 << 16) | ((c >> 8 & 255) * light / 100 << 8) | (c & 255) * light / 100); } return grounds[page] = o;
        }
        // The panel knows only 32 steps of a color. A fine, fixed pattern between two steps keeps the sky of a picture free of stripes.
        void Fine(Bitmap b)
        {
            var o = Pixels(b); Func<double, int, double, int> one = (v, steps, at) => { double size = 256.0 / steps; int code = Math.Max(0, Math.Min(steps - 1, (int)(v * light / 100 / size + at))); return Math.Min(255, (int)Math.Ceiling(code * size * 100 / light - 1e-6)); };
            var table = new int[2, 64, 256]; for (int k = 0; k < 64; k++) { int x = k & 7, y = k >> 3, n = 0; for (int q = 0; q < 3; q++) n |= ((x ^ y) >> q & 1) << 5 - 2 * q | (y >> q & 1) << 4 - 2 * q; double at = (n + 0.5) / 64; for (int v = 0; v < 256; v++) { table[0, k, v] = one(v, 32, at); table[1, k, v] = one(v, 64, at); } }
            for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int c = o[y * cw + x], k = (y & 7) << 3 | x & 7; o[y * cw + x] = table[0, k, c >> 16 & 255] << 16 | table[1, k, c >> 8 & 255] << 8 | table[0, k, c & 255]; }
            var d = b.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < ch; y++) Marshal.Copy(o, y * cw, IntPtr.Add(d.Scan0, y * d.Stride), cw); } finally { b.UnlockBits(d); }
        }
        // The picture behind the boxes, and how it is seen through them. There it never gets so bright (or, with dark letters, so dark) that a letter is hard to read.
        Bitmap[] Behind(int w, int h, Color card)
        {
            var p = look.Plain ? Pictures.Get(look["picture"], w, h) : null; if (p == null) return null; double lit = look.Num("picture_light") / 100.0, k = look.Num("picture_boxes") / 100.0, box = Light(card), word = Math.Min(Light(Soft), Light(Cream)); bool dark = DarkText; if (dark) word = Math.Max(Light(Soft), Light(Cream));
            double most = dark ? Math.Min(box, (word + 0.05) * 4.5 - 0.05) : Math.Max(box, (word + 0.05) / 4.5 - 0.05); var inside = new int[p.Length]; var lin = new double[256]; for (int i = 0; i < 256; i++) lin[i] = Light(Color.FromArgb(i, i, i));
            for (int i = 0; i < p.Length; i++)
            {
                double r = (p[i] >> 16 & 255) * lit, g = (p[i] >> 8 & 255) * lit, b = (p[i] & 255) * lit; p[i] = (int)r << 16 | (int)g << 8 | (int)b; r = card.R + (r - card.R) * k; g = card.G + (g - card.G) * k; b = card.B + (b - card.B) * k; double l = 0.2126 * lin[(int)r] + 0.7152 * lin[(int)g] + 0.0722 * lin[(int)b];
                if (!dark && l > most * 0.5) { double f = Math.Pow(most * (1 - 0.5 * Math.Exp(1 - 2 * l / most)) / l, 1 / 2.2); r *= f; g *= f; b *= f; } else if (dark && l < most) { double lo = 0, hi = 1; for (int n = 0; n < 7; n++) { double f = (lo + hi) / 2; if (0.2126 * lin[(int)(r + (255 - r) * f)] + 0.7152 * lin[(int)(g + (255 - g) * f)] + 0.0722 * lin[(int)(b + (255 - b) * f)] < most) lo = f; else hi = f; } r += (255 - r) * hi; g += (255 - g) * hi; b += (255 - b) * hi; } inside[i] = (int)r << 16 | (int)g << 8 | (int)b;
            }
            return new[] { Scenes.From(p, w, h), Scenes.From(inside, w, h) };
        }
        // True when there is a picture behind the boxes.
        bool Cards(Bitmap bmp, Rectangle[] boxes, Color ground, Color card, Color rim, Color rimLow, bool real = false)
        {
            float wide = look.Line / 10f; int round = look.Num("corner"); var still = real ? Behind(bmp.Width, bmp.Height, card) : null;
            using (var b = Graphics.FromImage(bmp))
            {
                b.Clear(ground); if (still != null) b.DrawImage(still[0], new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel); b.SmoothingMode = SmoothingMode.AntiAlias; if (pw > 0) b.ScaleTransform(big, big);
                if (!none) foreach (var r in boxes) using (var p = Round(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), Math.Min(round, Math.Min(r.Width, r.Height) / 2 - 1))) using (var s = still == null ? (Brush)new SolidBrush(card) : Through(still[1])) using (var lit = new LinearGradientBrush(new Rectangle(0, -1, cw, ch + 2), rim, rimLow, 90f)) using (var pen = new Pen(lit, wide)) { b.FillPath(s, p); if (wide > 0) b.DrawPath(pen, p); }
            }
            if (still != null) { still[0].Dispose(); still[1].Dispose(); } return still != null;
        }

        Brush Through(Bitmap b) { var t = new TextureBrush(b, WrapMode.Clamp); if (pw > 0) t.ScaleTransform(1 / big, 1 / big); return t; }
        static double Light(Color c) { Func<int, double> f = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B); }
        public bool DarkText { get { return Light(Cream) < Light(Card); } }
        public static double LowestContrast() { var l = new Look(); double low = 99; foreach (var k in new[] { "text", "label", "title", "warm", "hot" }) low = Math.Min(low, (Light(l.Col(k)) + 0.05) / (Light(l.Col("box")) + 0.05)); return low; }

        static GraphicsPath Round(Rectangle r, int d)
        {
            var p = new GraphicsPath(); if (d < 1) { p.AddRectangle(r); return p; } d *= 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
            return p;
        }

        // A box draws its content for a size it was made for. In a smaller or larger box all of it is scaled, so nothing is ever cut off.
        float scale = 1, offX, offY;
        void In(int page, string id, float w0, float h0, Action<Rectangle> draw)
        {
            if (!look.Shown(page, id)) return; var b = B(page, id); float s = Math.Max(0.2f, Math.Min(3, Math.Min(b.Width / w0, b.Height / h0)));
            if (Math.Abs(s - 1) < 0.015f) { draw(b); return; }
            scale = s; offX = b.X; offY = b.Y; g.TranslateTransform(b.X, b.Y); g.ScaleTransform(s, s);
            try { draw(new Rectangle(0, 0, (int)Math.Round(b.Width / s), (int)Math.Round(b.Height / s))); } finally { g.ResetTransform(); if (pw > 0) g.ScaleTransform(big, big); scale = 1; offX = offY = 0; }
        }

        // Writes text so that its capitals are centred on the line at mid. Placed is filled only for the tests.
        public List<RectangleF> Placed;
        void T(string s, Font f, Color c, float x, float mid, StringFormat sf)
        {
            if (s.Length == 0) return; float y = mid - (capTop + capBottom) / 2 * f.Size; if (pw == 0) y = (float)Math.Round(y); if (edging) { Soften(s, f, c, x, y, sf); return; }
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, sf); Marked(s, f, c, x, y, sf);
            if (Placed == null) return;
            float w = WidthOf(s, f), l = sf.Alignment == StringAlignment.Near ? x : sf.Alignment == StringAlignment.Far ? x - w : x - w / 2; Placed.Add(RectangleF.FromLTRB(offX + scale * l, offY + scale * (y + capTop * f.Size), offX + scale * (l + w), offY + scale * (y + capBottom * f.Size)));
        }
        // Without boxes the letters stand straight on the picture. First the soft edge of all of them is drawn, then the letters, so no edge ever lies on a letter.
        bool edging;
        void Edge(Reading r, int page) { if (!halo) return; marks = null; var a = Placed; var b = UnitsAt; Placed = null; UnitsAt = null; edging = true; try { Page(r, page); } finally { edging = false; Placed = a; UnitsAt = b; } }
        void Soften(string s, Font f, Color c, float x, float y, StringFormat sf)
        {
            int dark = Light(c) > 0.18 ? 0 : 255; for (int ring = 0; ring < 2; ring++) using (var b = new SolidBrush(Color.FromArgb(ring == 0 ? 44 : 104, dark, dark, dark))) for (int k = 0; k < 8; k++) { double a = Math.PI * k / 4, far = ring == 0 ? 2.8 : 1.5; g.DrawString(s, f, b, x + (float)(Math.Cos(a) * far), y + (float)(Math.Sin(a) * far), sf); }
        }
        readonly Dictionary<int, Font> sizes = new Dictionary<int, Font>(), thin = new Dictionary<int, Font>();
        Font Bold(int p) { Font f; if (!sizes.TryGetValue(p, out f)) sizes[p] = f = F(BoldName, p); return f; }
        Font Thin(int p) { Font f; if (!thin.TryGetValue(p, out f)) thin[p] = f = F(ThinName, p); return f; }
        float WidthOf(string s, Font f) { return g.MeasureString(s, f, 2048, left).Width; }
        // Values: every digit gets a place of the same width, on whole pixels. So a new value changes only the digits that differ, and % or a degree sign never moves.
        // (Before 28 December 2026 each new value nudged its unit by a pixel or two, and for a moment both could be seen.)
        readonly Dictionary<Font, Dictionary<string, float>> runs = new Dictionary<Font, Dictionary<string, float>>(); public List<RectangleF> UnitsAt;
        float Run(string s, Font f)
        {
            Dictionary<string, float> d; if (!runs.TryGetValue(f, out d)) runs[f] = d = new Dictionary<string, float>(); float v;
            if (!d.TryGetValue(s, out v)) { if (d.Count > 400) d.Clear(); d[s] = v = WidthOf("|" + s + "|", f) - WidthOf("||", f); } return v;
        }
        static int Piece(string s, int at) { if (char.IsDigit(s[at])) return 1; int n = at; while (n < s.Length && !char.IsDigit(s[n])) n++; return n - at; }
        float Wide(string s, Font f) { float w = 0; for (int i = 0; i < s.Length; ) { int n = Piece(s, i); w += Run(char.IsDigit(s[i]) ? "0" : s.Substring(i, n), f); i += n; } return w; }
        float Snap(float x) { return pw > 0 ? x : ((float)Math.Round(offX + scale * x) - offX) / scale; }
        void Num(string s, Font f, Color c, float x, float mid, bool toRight)
        {
            if (s.Length == 0) return; float w = Wide(s, f), at = toRight ? x - w : x; var keep = Placed; Placed = null; float y = mid - (capTop + capBottom) / 2 * f.Size, first = at;
            for (int i = 0; i < s.Length; )
            {
                int n = Piece(s, i); string p = s.Substring(i, n); bool digit = char.IsDigit(p[0]); float room = Run(digit ? "0" : p, f); T(p, f, c, Snap(digit ? at + (room - Run(p, f)) / 2 : at), mid, left);
                if (UnitsAt != null && !digit && p.Trim().Length > 0) UnitsAt.Add(new RectangleF(offX + scale * at, offY + scale * (y + capTop * f.Size), scale * room, scale * (capBottom - capTop) * f.Size)); at += room; i += n;
            }
            Placed = keep; if (keep != null) keep.Add(new RectangleF(offX + scale * first, offY + scale * (y + capTop * f.Size), scale * w, scale * (capBottom - capTop) * f.Size));
        }
        Font FitNum(string s, Font f, Color c, float x, float y, float width) { Font use = f; for (int p = (int)f.Size - 1; p >= 12 && Wide(s, use) > width; p--) use = Bold(p); Num(s, use, c, x, y, false); return use; }
        // For the self-test: values with the same number of digits leave every unit exactly where it was.
        public static bool UnitsStay()
        {
            using (var f = new Face(new Look(), 100))
            {
                List<RectangleF> was = null; ushort[] old = null; var o = new ushort[W * H];
                foreach (int v in new[] { 44, 11, 40, 17, 71, 99 })
                {
                    var r = new Reading { CpuTemp = v, GpuTemp = v, CpuLoad = v, GpuLoad = v, CpuWatts = v, CpuBusiest = v, CpuHot = v, GpuWatts = v }; f.UnitsAt = new List<RectangleF>(); f.Draw(r, 0, o);
                    if (was != null) { if (was.Count != f.UnitsAt.Count || was.Count < 6) return false; for (int k = 0; k < was.Count; k++) { var a = was[k]; if (a != f.UnitsAt[k]) return false; for (int y = (int)a.Top + 1; y < a.Bottom - 1 && y < f.ch - StripH; y++) for (int x = (int)a.Left + 2; x < a.Right - 2; x++) { int i = At(x, y, f.turn); if (o[i] != old[i]) return false; } } }
                    was = f.UnitsAt; old = (ushort[])o.Clone();
                }
            }
            return true;
        }
        // Fitting and spacing by Codex: values shrink a little when they are too wide for their space.
        Font Fit(string s, Font f, Color c, float x, float y, StringFormat sf, float width)
        {
            Font use = f; for (int p = (int)f.Size - 1; p >= 12 && WidthOf(s, use) > width; p--) use = Bold(p);
            T(s, use, c, x, y, sf); return use;
        }
        // The same for quiet lines, which stay in the thin letters when they shrink.
        void FitThin(string s, Font f, Color c, float x, float y, float width)
        {
            Font use = f; for (int p = (int)f.Size - 1; p >= 11 && Wide(s, use) > width; p--) use = Thin(p);
            Num(s, use, c, x, y, false);
        }
        // A label, a number, and the unit after it in small letters on the same line as the number. All as large as the space allows:
        // the number shrinks first, then the label with it, so the number always stays the larger one.
        static string Like(string main, string tail)
        {
            var b = new System.Text.StringBuilder(); foreach (char c in main) b.Append(char.IsDigit(c) ? '0' : c); string s = b.ToString(); bool one = s.Length > 0 && s[0] == '0' && (s.Length == 1 || s[1] != '0');
            return one && (tail == "MB/s" || tail == "GB" || tail == "W" || s.EndsWith("%")) ? "0" + s : s;      // room for a second digit, so 9.9 and 10.1 have the same size
        }
        void Pair(string key, string value, Color color, float x, float y, float edge, int k, int v, int u)
        {
            if (value.Length == 0 && key.Length == 0) return; int cut = value.LastIndexOf(' '); string tail = value.Substring(cut + 1); bool split = cut > 0 && char.IsLetter(tail[0]) && tail.IndexOfAny("0123456789".ToCharArray()) < 0; string main = split ? value.Substring(0, cut) : value, like = Like(main, split ? tail : "");
            Func<float> need = () => WidthOf(key, Thin(k)) + Math.Max(Wide(main, Bold(v)), Wide(like, Bold(v))) + (split ? WidthOf(tail, Thin(u)) + 3 : 0) + (key.Length > 0 && main.Length > 0 ? 6 : 0);
            while (need() > edge - x && (v > 12 || k > 9)) { if (v > 12 && (v > k * 1.45f || k <= 9)) v--; else if (k > 9) k--; if (split && u > 10 && u > v * 0.58f) u--; }
            Font kk = Thin(k), vv = Bold(v), uu = Thin(u); float drop = capBottom - capTop; T(key, kk, Soft, x, y + drop * (vv.Size - kk.Size) / 2, left);
            if (split) { T(tail, uu, Soft, edge, y + drop * (vv.Size - uu.Size) / 2, right); edge -= WidthOf(tail, uu) + 3; } Num(main, vv, color, edge, y, true);
        }
        // The name of a part. It is written as large as its place allows, on one line or on two, and never cut off in the middle of a word:
        // a long name gets smaller letters, then loses the words that every model of its maker has, and only a name no letters can fit loses its last words.
        public string ShortenedName; public int Shortened;      // for the tests: how many names lost words
        void Model(string s, bool bold, Color c, float x, float mid, float width, float high, int big, int least)
        {
            if (string.IsNullOrEmpty(s) || width < 24) return; Func<int, Font> font = p => bold ? Bold(p) : Thin(p); string brief = Hardware.Short(s);
            foreach (string t in brief == s || brief == "" ? new[] { s } : new[] { s, brief }) if (Lines(t, font, c, x, mid, width, high, big, t == brief ? least : Math.Max(least, Math.Min(big, 12)))) return;
            Shortened++; ShortenedName = s + " in " + (int)width + " x " + (int)high; var words = new List<string>((brief == "" ? s : brief).Split(' ')); while (words.Count > 1) { words.RemoveAt(words.Count - 1); if (Lines(string.Join(" ", words) + "\u2026", font, c, x, mid, width, high, least, least)) return; }
            string cut = words[0]; while (cut.Length > 2 && WidthOf(cut + "\u2026", font(least)) > width) cut = cut.Substring(0, cut.Length - 1); T(cut + "\u2026", font(least), c, x, mid, left);
        }
        bool Lines(string s, Func<int, Font> font, Color c, float x, float mid, float width, float high, int big, int least)
        {
            int one = 0, two = 0; string a = "", b = ""; float cap = capBottom - capTop; for (int p = big; p >= least && one == 0; p--) if (cap * p <= high && WidthOf(s, font(p)) <= width) one = p;
            for (int p = big; p >= least && p > one && two == 0; p--)
            {
                if (cap * p + p > high) continue; float best = float.MaxValue; for (int i = s.IndexOf(' '); i > 0; i = s.IndexOf(' ', i + 1)) { string l = s.Substring(0, i), m = s.Substring(i + 1); float need = Math.Max(WidthOf(l, font(p)), WidthOf(m, font(p))); if (need < best) { best = need; a = l; b = m; } } if (best <= width) two = p;
            }
            if (one == 0 && two == 0) return false; if (one > 0 && one >= two * 0.8f) { T(s, font(one), c, x, mid, left); return true; }
            T(a, font(two), c, x, mid - two / 2f, left); T(b, font(two), c, x, mid + two / 2f, left); return true;
        }
        static string Mode(double? p) { return !p.HasValue ? "--" : "P" + p + (p <= 2 ? " full" : p < 8 ? " medium" : " idle"); }
        static string N(double? v, string format, string unit) { return Stats.N(v, format, unit); }
        static string Speed(double? v) { return Stats.Speed(v); }
        string Deg(double? c) { return Stats.Temp(c, look); }
        Color Heat(double? c, int warm, int hot) { return !c.HasValue || c < warm ? Cream : c < hot ? Amber : Hot; }

        void Bar(int x, int y, int w, double? pct)
        {
            using (var b = new SolidBrush(Track)) g.FillRectangle(b, x, y, w, 6);
            int len = pct.HasValue ? (int)Math.Round(w * Math.Max(0, Math.Min(100, pct.Value)) / 100) : 0;
            if (len > 0) using (var b = new SolidBrush(Fill)) g.FillRectangle(b, x, y, len, 6);
        }

        // The same upright, for a temperature: 0 to 100 degrees Celsius from the bottom to the top, in the color of its number.
        // Which points of the screen the bars take, so that a change of a bar and one of the digits beside it are never taken for one.
        readonly bool[] tubes = new bool[W * H]; public bool[] Tubes(int page) { return page == 0 ? tubes : null; }
        void Tube(int x, int y, int h, double? c, Color color)
        {
            if (pw == 0) { int l = (int)Math.Floor(offX + scale * x), t = (int)Math.Floor(offY + scale * y), r = (int)Math.Ceiling(offX + scale * (x + 6)), d = (int)Math.Ceiling(offY + scale * (y + h)); for (int j = Math.Max(0, t); j < Math.Min(ch, d); j++) for (int i = Math.Max(0, l); i < Math.Min(cw, r); i++) tubes[At(i, j, turn)] = true; }
            using (var b = new SolidBrush(Track)) g.FillRectangle(b, x, y, 6, h);
            int len = c.HasValue ? (int)Math.Round(h * Math.Max(0, Math.Min(100, c.Value)) / 100) : 0;
            if (len > 0) using (var b = new SolidBrush(color)) g.FillRectangle(b, x, y + h - len, 6, len);
        }

        string Time(Reading r) { return look.Is("clock24") ? r.Time.ToString("HH:mm", En) : r.Time.ToString("h:mm tt", En); }
        // The time in large digits, with a small AM or PM.
        void Clock(Rectangle b, Reading r)
        {
            string s = Time(r), end = ""; int cut = s.IndexOf(' '); if (cut > 0) { end = s.Substring(cut + 1); s = s.Substring(0, cut); } int p = Math.Max(14, (int)(b.Height * 0.85f)); string like = s; Func<float> need = () => WidthOf(like, Bold(p)) + (end == "" ? 0 : WidthOf(end, Thin(Math.Max(11, p * 5 / 9))) + 4);
            while (p > 12 && need() > b.Width - 20) p--; float w = need(), x = b.X + (b.Width - w) / 2, y = b.Y + b.Height / 2f; var small = Thin(Math.Max(11, p * 5 / 9)); T(s, Bold(p), Cream, x, y, left); if (end != "") T(end, small, Soft, x + w, y + (capBottom - capTop) * (p - small.Size) / 2, right);
        }
        void Header(int page, string what, Reading r)
        {
            In(page, "title", 196, 38, b => Model(what, true, Orange, b.X + 13, b.Y + b.Height / 2, b.Width - 26, b.Height - 10, 27, 11));
            In(page, "clock", 110, 38, b => Clock(b, r));
        }

        // The drive with this letter. Without a choice it is the one in this place, and a drive that is gone shows --.
        static Drive Pick(Reading r, string letter, int place)
        {
            if (letter == "") return place < r.Drives.Count ? r.Drives[place] : null;
            foreach (var d in r.Drives) if (d.Letter.StartsWith(letter, StringComparison.OrdinalIgnoreCase)) return d; return new Drive { Letter = letter };
        }
        // What this line shows: the owner's choice, or another real number when this PC does not have that reading.
        string Own(string slot, Reading r, Drive d)
        {
            string id = look["slot." + slot]; string box = slot.Substring(0, slot.Length - 1), big = box == "cpu" && !r.CpuTemp.HasValue && r.CpuLoad.HasValue ? "cpuload" : box == "gpu" && !r.GpuTemp.HasValue && r.GpuLoad.HasValue ? "gpuload" : ""; if (!Pc.On && big == "") return id; return Pc.Box(box, r, d, look, big)[slot[slot.Length - 1] - (char)48];
        }
        void Line(string slot, Reading r, Drive d, float x, float y, float edge, int k, int v, int u)
        {
            string id = Own(slot, r, d); var s = Stats.Find(id); bool lat = id == "lat", game = lat && r.PcLag.HasValue, ping = id == "ping" || lat && !game;
            Pair(Stats.NameNow(id, r), s.Value(r, d, look), game ? Heat(r.PcLag, 100, 160) : ping ? Heat(r.Ping, 60, 120) : Cream, x, y, edge, k, v, u);
        }

        // Large single readings get their own line for the label. The digits keep a fixed width.
        void LargeValue(Rectangle b, string label, string value, Color color, int maximum)
        {
            float x = b.X + b.Width / 2f;
            Fit(label, Bold(Math.Min(27, b.Height / 4)), Orange, x, b.Y + b.Height * 0.22f, mid, b.Width - 20);
            int p = Math.Min(maximum, (int)(b.Height * 0.58f));
            while (p > 12 && Wide(value, Bold(p)) > b.Width - 24) p--;
            Num(value, Bold(p), color, x - Wide(value, Bold(p)) / 2, b.Y + b.Height * 0.65f, false);
        }
        void LargeLine(string box, Reading r, Drive d)
        {
            In(0, box, 233, 120, b => {
                string id = look["slot." + box + "1"];
                string label = id == "wxnext" ? "In 3 hours" : id == "wxrain" ? "Rain chance" : id == "fpslow" ? "1% low FPS" : Stats.NameNow(id, r);
                LargeValue(b, label, Stats.Find(id).Value(r, d, look), Cream, 84);
            });
        }

        // The two large cards: temperature first, one quiet line underneath, four readings beside it, load along the bottom.
        void Chip(Rectangle b, string id, double? temp, int warm, int hot, double? load, Reading r, Drive disk)
        {
            float tall = b.Height / 150f; int wide = (int)((b.Width - 233) * 0.35f); string model = look.Is("names") ? id == "cpu" ? r.CpuName : r.CardName : "", name = look["name." + id]; bool named = model != "";
            // With a model name the top line belongs to the names, and the four readings stand a little closer below it.
            float first = named ? 45 : 20, step = named ? 26 : 32, middle = named ? 70 : 67; int k = named ? 17 : 18, v = named ? 27 : 29; T(name, Bold(24), Orange, b.X + 20, b.Y + (named ? 18 : 20) * tall, left);
            if (named) { float w = name == "" ? 0 : WidthOf(name, Bold(24)) + 9; Model(model, false, Soft, b.X + 20 + w, b.Y + 18 * tall, b.Width - 31 - w, 25 * tall, 19, 10); }
            if (readyLayout == 1 || readyLayout == 2)
            {
                string number = !temp.HasValue && load.HasValue ? N(load, "0", "%") : Stats.Temp(temp, look);
                int size = Math.Min(86, (int)(b.Height * 0.55f));
                while (size > 12 && Wide(number, Bold(size)) > b.Width - 36) size--;
                Num(number, Bold(size), Heat(temp, warm, hot), b.X + 6 + (b.Width - Wide(number, Bold(size))) / 2, b.Y + b.Height * 0.55f, false);
                Bar(b.X + 7, b.Bottom - 13, b.Width - 14, load); Tube(b.X + 7, b.Y + 13, b.Height - 32, temp, Heat(temp, warm, hot)); return;
            }
            // Big number with a small degree sign and C beside it, level with the top of the digits. It stays where it is for every number with as many digits.
            bool none = !temp.HasValue && load.HasValue; string h = none ? N(load, "0", "") : N(Stats.Deg(temp, look), "0", ""); var used = FitNum(h, Bold(70), Heat(temp, warm, hot), b.X + 20, b.Y + middle * tall, 78 + wide / 2); var deg = Bold(17);
            if (temp.HasValue || none) { T(none ? "%" : Stats.Unit(look), deg, Heat(temp, warm, hot), Snap(b.X + 22 + Wide(h, used)), b.Y + middle * tall - (capBottom - capTop) * (used.Size - deg.Size) / 2, left); }
            var s = Stats.Find(Own(id + "0", r, disk)); string under = s.Id == "cpufan" && !r.CpuFan.HasValue || s.Id == "cpuvolts" ? "Volts " + N(r.CpuVolts, "0.00", "") : (s.Key + " " + s.Value(r, disk, look)).Trim();
            // A PC that does not tell this one gets another real number there.
            if (!Stats.Exact(s.Id) && under.EndsWith("--") && id == "cpu" && r.CpuPeakGhz.HasValue) under = "Boost " + N(r.CpuPeakGhz, "0.0", " GHz"); else if (!Stats.Exact(s.Id) && under.EndsWith("--") && id == "gpu" && r.GpuMemMhz.HasValue) under = "Mem " + N(r.GpuMemMhz, "0", " MHz");
            FitThin(under, Thin(21), Soft, b.X + 20, b.Y + 116 * tall, 92 + wide);
            for (int i = 0; i < 4; i++)
            {
                // The load is the large number then, so its line shows something else that is real.
                float y = b.Y + (first + i * step) * tall; Line(id + (i + 1), r, disk, b.X + 122 + wide, y, b.Right - 10, k, v, 15);
            }
            Bar(b.X + 7, b.Bottom - 13, b.Width - 14, load); Tube(b.X + 7, b.Y + 13, b.Height - 32, temp, Heat(temp, warm, hot));
        }

        void Main(Reading r)
        {
            var c = Pick(r, look["drive"], 0) ?? new Drive { Letter = "C" }; if (Pc.On && r.Drives.Count > 0 && !r.Drives.Exists(x => x.Letter == c.Letter)) c = r.Drives[0];      // the chosen drive is not in this PC any more
            bool cold = look.Is("weather_celsius");
            In(0, "time", 112, 40, b => Clock(b, r));
            if (readyLayout >= 1 && readyLayout <= 3) LargeLine("fps", r, c); else In(0, "fps", 98, 40, b => Line("fps1", r, c, b.X + 10, b.Y + b.Height / 2, b.Right - 10, 19, 34, 16));
            if (readyLayout == 1 || readyLayout == 3) LargeLine("lat", r, c); else In(0, "lat", 115, 40, b => Line("lat1", r, c, b.X + 10, b.Y + b.Height / 2, b.Right - 10, 19, 34, 16));
            In(0, "sky", 132, 40, b => { if (r.OutsideF.HasValue) Pair(r.Sky, N(cold ? (r.OutsideF - 32) * 5 / 9 : r.OutsideF, "0", cold ? "\u00B0C" : "\u00B0F"), Cream, b.X + 10, b.Y + b.Height / 2, b.Right - 10, 19, 30, 16); else if (Pc.On && r.Uptime.TotalSeconds > 0 && Pc.Clock() > 60000) Pair(r.Time.ToString("ddd MMM", System.Globalization.CultureInfo.InvariantCulture), r.Time.Day.ToString(), Cream, b.X + 10, b.Y + b.Height / 2, b.Right - 10, 19, 30, 16);      // no weather to be had: the date
                else Pair("Weather", "--", Cream, b.X + 10, b.Y + b.Height / 2, b.Right - 10, 19, 30, 16); });
            In(0, "cpu", 233, 138, b => Chip(b, "cpu", r.CpuTemp, 80, 92, r.CpuLoad, r, c)); In(0, "gpu", 233, 138, b => Chip(b, "gpu", r.GpuTemp, 80, 88, r.GpuLoad, r, c));
            Small("ram", look["name.ram"], r, c); if (readyLayout == 1) In(0, "net", 154, 116, b => LargeValue(b, "Ping", Stats.Delay(r.Ping), Heat(r.Ping, 60, 120), 52)); else Small("net", look["name.net"], r, c); Small("disk", look["name.disk"] == "" ? "Drive " + c.Letter : look["name.disk"], r, c);
        }

        void Small(string id, string name, Reading r, Drive d)
        {
            In(0, id, 153, 96, b =>
            {
                float tall = b.Height / 112f; Fit(name, Bold(24), Orange, b.X + 11, b.Y + 19 * tall, left, b.Width - 22); for (int i = 0; i < 2; i++) Line(id + (i + 1), r, d, b.X + 11, b.Y + (54 + 37 * i) * tall, b.Right - 11, 20, tall < 0.95f ? 31 : 35, 16);
            });
        }

        // Two columns in a wide box, one in a narrow one. Below stays free at the bottom for the processor's bars.
        void Body(int page, int below, Action<Rectangle> more, params string[] kv)
        {
            // What this PC never tells is left out: at once when most of the page has numbers, otherwise as soon as it is known what this PC tells.
            if (page < 3) { var l = new List<string>(); for (int i = 0; i + 1 < kv.Length; i += 2) if (kv[i + 1] != "--") { l.Add(kv[i]); l.Add(kv[i + 1]); } if (l.Count * 2 > kv.Length || Pc.Settled && l.Count >= 4) kv = l.ToArray(); }
            var box = B(page, "body"); bool two = box.Width > box.Height * 1.2f; int rows = two ? (kv.Length / 2 + 1) / 2 : kv.Length / 2;
            In(page, "body", two ? 472 : 312, two ? 269 : 429, b =>
            {
                float wide = two ? (b.Width - 50) / 2f : b.Width - 28, step = (b.Height - below - 12) / (float)rows; int v = (int)Math.Min(35, step * 0.8f), k = (int)Math.Min(22, step * 0.56f), u = (int)Math.Min(18, step * 0.46f);
                for (int i = 0; i + 1 < kv.Length; i += 2) { int n = i / 2, line = two ? n / 2 : n; float x = b.X + 14 + (two && n % 2 == 1 ? wide + 22 : 0); Pair(kv[i], kv[i + 1], Cream, x, b.Y + 6 + (line + 0.5f) * step, x + wide, k, v, u); }
                if (more != null) more(b);
            });
        }

        void Cpu(Reading r)
        {
            Header(1, look.Is("names") && r.CpuName != "" ? r.CpuName : "Processor", r);
            Body(1, 84, b =>
            {
                int n = r.Cores.Length; if (n == 0) return; int all = b.Width - 24;
                float step = (float)all / n; int baseY = b.Bottom - 12, high = 52; T("Thread load, 0 to 100%", Thin(17), Soft, b.X + 14, b.Bottom - 78, left);
                using (var t = new SolidBrush(Track)) using (var o = new SolidBrush(Fill))
                    for (int i = 0; i < n; i++)
                    {
                        int x = b.X + 14 + (int)Math.Round(i * step), w = Math.Max(2, (int)step - 4), len = (int)Math.Round(high * r.Cores[i] / 100);
                        g.FillRectangle(t, x, baseY - high, w, high); g.FillRectangle(o, x, baseY - len, w, len);
                    }
            }, "Temp", Deg(r.CpuTemp), "Clock", N(r.CpuGhz, "0.0", " GHz"), "Load", N(r.CpuLoad, "0", "%"), "Power", N(r.CpuWatts, "0", " W"),
                r.CpuFan.HasValue ? "Fan" : "Top clock", r.CpuFan.HasValue ? N(r.CpuFan, "0", " RPM") : N(r.CpuPeakGhz, "0.0", " GHz"), "Top core", N(r.CpuBusiest, "0", "%"), "Hottest core", Deg(r.CpuHot), "Voltage", N(r.CpuVolts, "0.000", " V"), "Processes", N(r.Processes, "0", ""), "Threads", N(r.Threads, "0", ""));
        }

        // The card with this name. One that is not in this PC now: the card in front.
        static int Which(Reading r, string id) { for (int i = 0; i < r.Cards.Count; i++) if (r.Cards[i].Id == id) return i; return r.Main; }
        // What the graphics card page shows. By itself: every real card. A small one inside the processor only counts when there is nothing else, or when all are asked for.
        List<Card> CardsOn(Reading r)
        {
            string want = look["gpupage"]; if (want != "" && want != "all" && r.Cards.Exists(c => c.Id == want)) return new List<Card>(); var l = want == "all" ? new List<Card>(r.Cards) : r.Cards.FindAll(c => !c.Small); if (l.Count > 8) l.RemoveRange(8, l.Count - 8); return l;
        }
        // Several cards on one page. Each has its name and its own readings, as many as can be read well.
        void Several(Reading r, List<Card> cards)
        {
            var box = B(2, "body"); bool flat = box.Width > box.Height * 1.2f; In(2, "body", flat ? 472 : 312, flat ? 269 : 429, b =>
            {
                int n = cards.Count, across = flat && n > 4 ? 2 : 1, down = (n + across - 1) / across; float wide = (b.Width - 28 - (across - 1) * 22) / (float)across, high = (b.Height - 10) / (float)down, title = Math.Min(30, high * (high < 60 ? 0.38f : 0.32f));
                for (int i = 0; i < n; i++)
                {
                    var c = cards[i]; float x = b.X + 14 + i % across * (wide + 22), y = b.Y + 5 + i / across * high; string name = c.Name == "" ? c.Id : c.Name; int same = c.Id.LastIndexOf(" #"); if (same > 0) name += c.Id.Substring(same);
                    if (i / across > 0) using (var p = new SolidBrush(Track)) g.FillRectangle(p, x, y - 1, wide, 1);
                    Model(name, true, Orange, x, y + title * 0.56f + 2, wide, title - 1, 22, 10);
                    string vram = N(c.VramUsed, "0.0", "") + (c.VramTotal.HasValue && c.VramUsed.HasValue ? " / " + N(c.VramTotal, "0", " GB") : c.VramUsed.HasValue ? " GB" : ""); var kv = new List<string>();
                    foreach (var one in new[] { new[] { "Temp", Deg(c.Temp) }, new[] { "Load", N(c.Load, "0", "%") }, new[] { "Power", c.Watts.HasValue ? N(c.Watts, "0", " W") : N(c.PowerPct, "0", "%") }, new[] { "VRAM", vram }, new[] { "Clock", N(c.Mhz / 1000, "0.0", " GHz") }, new[] { "Fan", c.Fan.HasValue || !c.FanRpm.HasValue ? N(c.Fan, "0", "%") : N(c.FanRpm, "0", " RPM") } }) if (one[1] != "--" || kv.Count < 4) kv.AddRange(one);
                    float room = high - title - 5; int have = kv.Count / 2, cols = 1, show = 1; float best = 0;
                    // As many readings as can be shown in good size, in the number of columns that makes them largest.
                    for (int count = have; count > 0; count--) { best = 0; for (int k = 1; k <= count; k++) { float row = room / ((count + k - 1) / k), size = Math.Min(33, Math.Min(row * 0.84f, ((wide - (k - 1) * 18) / k) / 5.0f)); if (size > best) { best = size; cols = k; } } show = count; if (best >= 23 || count <= 2) break; }
                    int rows = (show + cols - 1) / cols; float each = (wide - (cols - 1) * 18) / cols, stepY = room / rows; int v = Math.Max(12, (int)best);
                    for (int m = 0; m < show; m++) { float px = x + m % cols * (each + 18); Pair(kv[2 * m], kv[2 * m + 1], kv[2 * m] == "Temp" ? Heat(c.Temp, 80, 88) : Cream, px, y + title + 2 + (m / cols + 0.5f) * stepY, px + each, Math.Max(9, (int)(v * 0.62f)), v, Math.Max(10, (int)(v * 0.54f))); }
                }
            });
        }

        void Gpu(Reading r)
        {
            var many = CardsOn(r); if (many.Count > 1) { Header(2, many.Count + " graphics cards", r); Several(r, many); return; } string want = look["gpupage"]; if (want != "" && want != "all") r = r.With(Which(r, want));
            Header(2, look.Is("names") && r.CardName != "" ? r.CardName : "Graphics card", r);
            Body(2, 0, null, "Temp", Deg(r.GpuTemp), "Load", N(r.GpuLoad, "0", "%"), "Core clock", N(r.GpuMhz, "0", " MHz"), "VRAM clock", N(r.GpuMemMhz, "0", " MHz"),
                "Power", !r.GpuWatts.HasValue ? N(r.GpuPowerPct, "0", "%") : N(r.GpuWatts, "0", "") + (r.GpuLimitWatts.HasValue ? " / " + N(r.GpuLimitWatts, "0", " W") : r.GpuWatts.HasValue ? " W" : ""), "Fan", Stats.GpuFan(r),
                "VRAM", N(r.VramUsed, "0.0", "") + (r.VramTotal.HasValue ? " / " + N(r.VramTotal, "0", " GB") : r.VramUsed.HasValue ? " GB" : ""), r.GpuMemLoad.HasValue ? "VRAM load" : "VRAM usage", r.GpuMemLoad.HasValue ? N(r.GpuMemLoad, "0", "%") : N(Stats.Pct(r.VramUsed, r.VramTotal), "0", "%"),
                "PCIe", r.PcieGen.HasValue && r.PcieWidth.HasValue ? "Gen " + r.PcieGen + " x" + r.PcieWidth : "--", "Mode", Mode(r.PState));
        }

        void Drives(Reading r)
        {
            Header(3, "Drives", r);
            for (int i = 0; i < 3; i++)
            {
                string id = "drive" + (i + 1); var d = Pick(r, look[id], i); if (d == null) continue; var box = B(3, id);
                bool line = box.Width > box.Height * 4; In(3, id, line ? 472 : 312, line ? 87 : 139, b =>
                {
                    float y1 = b.Y + b.Height * (line ? 0.29f : 0.18f), y2 = b.Y + b.Height * (line ? 0.73f : 0.82f), x = b.X + 13, y3 = b.Y + b.Height * 0.5f; bool named = look.Is("names") && d.Name != ""; if (named) { y1 = b.Y + b.Height * (line ? 0.24f : 0.15f); y2 = b.Y + b.Height * (line ? 0.80f : 0.86f); if (!line) y3 = b.Y + b.Height * 0.62f; } float edge = b.Right - 13; int big = line ? named ? 32 : 34 : 31; if (named) Model(d.Name, false, Soft, x, b.Y + b.Height * (line ? 0.52f : 0.385f), edge - x, line ? 13 : 16, line ? 16 : 18, 10); T(d.Letter + ":", Bold(big), Orange, x, y1, left);
                    string t = Deg(d.Temp), full = N(d.UsedPct, "0", "%"); float tw = Math.Max(Wide("00" + Stats.Unit(look), Bold(big)), Wide(t, Bold(big))); Num(t, Bold(big), Heat(d.Temp, 70, 80), edge, y1, true); float f0 = edge - tw - 16 - WidthOf("used", Thin(19)); T("used", Thin(19), Soft, f0, y1 + (capBottom - capTop) * (big - 19) / 2, left); Num(full, Bold(big), Cream, f0 - 4, y1, true);
                    string free = N(d.FreeGb, "0", " GB free"); if (line) FitNum(free, Bold(28), Cream, x + 46, y1, f0 - 14 - Wide(full, Bold(big)) - x - 46); else FitNum(free, Bold(34), Cream, x, y3, edge - x);
                    float half = (edge - x - 20) / 2; Pair("Read", Speed(d.ReadMb), Cream, x, y2, x + half, 20, 32, 17); Pair("Write", Speed(d.WriteMb), Cream, x + half + 20, y2, edge, 20, 32, 17);
                });
            }
        }

        void Memory(Reading r)
        {
            Header(4, "Memory and network", r);
            Body(4, 0, null, "RAM used", N(r.RamUsed, "0.0", " GB"), "Available", N(r.RamTotal - r.RamUsed, "0.0", " GB"), "Virtual used", N(r.CommitUsed, "0.0", " GB"), "Virtual max", N(r.CommitLimit, "0.0", " GB"),
                "Download", N(r.Down, "0.0", " MB/s"), "Upload", N(r.Up, "0.0", " MB/s"), "Received", Stats.Amount(r.DownTotal), "Sent", Stats.Amount(r.UpTotal),
                "Link speed", N(r.LinkGbps, "0.#", " Gbps"), "PC on for", Stats.Duration(r.Uptime));
        }

        // The names of the parts in this PC. Parts of the same kind are counted together. The letters are as large as the number of lines allows.
        void Parts(Reading r)
        {
            Header(5, "This PC", r); var l = new List<string[]>(); Action<string, string, IEnumerable<string>> add = (one, more, names) =>
            {
                var kinds = new List<string>(); var many = new List<int>(); foreach (string s in names) { if (s == "") continue; int at = kinds.IndexOf(s); if (at < 0) { kinds.Add(s); many.Add(1); } else many[at]++; }
                for (int i = 0; i < kinds.Count; i++) l.Add(new[] { i > 0 ? "" : kinds.Count > 1 || many[0] > 1 ? more : one, (many[i] > 1 ? many[i] + " x " : "") + kinds[i] }); if (kinds.Count == 0) l.Add(new[] { one, "--" });
            };
            add("Processor", "Processor", new[] { r.CpuName }); add("Graphics", "Graphics", r.Cards.ConvertAll(c => c.Name)); add("Memory", "Memory", new[] { r.RamName }); add("Board", "Board", new[] { r.BoardName }); add("Drive", "Drives", r.DiskNames); add("Monitor", "Monitors", r.ScreenNames);
            if (l.Count > 16) { int more = l.Count - 15; l.RemoveRange(15, more); l.Add(new[] { "", "and " + more + " more" }); }
            var box = B(5, "body"); bool flat = box.Width > box.Height * 1.2f; In(5, "body", flat ? 472 : 312, flat ? 269 : 429, b =>
            {
                float step = Math.Min(48, (b.Height - 12) / (float)l.Count), y = b.Y + (b.Height - step * l.Count) / 2 + step / 2; int k = (int)Math.Max(9, Math.Min(17, step * 0.6f)); float side = 0; foreach (var one in l) side = Math.Max(side, WidthOf(one[0], Thin(k))); side += 12;
                foreach (var one in l) { T(one[0], Thin(k), Soft, b.X + 14, y, left); Model(one[1], true, Cream, b.X + 14 + side, y, b.Width - 28 - side, step - 5, 20, 10); y += step; }
            });
        }

        public bool[] FireArea(int page) { if (page == TeamOptions.Page) return CampMask; Ready(page); return fire[page]; }
        // The open strip along the bottom of the picture, and where it lies across the panel.
        public bool[] Low(int page) { if (page == TeamOptions.Page) return CampMask; Ready(page); return low[page]; }
        public int LowFrom(int page) { return turn == 0 || turn == 3 ? 0 : ch - StripH; }
        public int LowTo(int page) { return turn == 0 || turn == 3 ? StripH : ch; }
        public bool Upright { get { return look.Upright; } }

        // Page 0 main, 1 processor, 2 graphics card, 3 drives, 4 memory and network, 5 the names of the parts. Copies the cards into the panel picture.
        void Page(Reading r, int page) { string card = look["card"]; if (card != "" && page != 2) r = r.With(Which(r, card)); if (page == 1) Cpu(r); else if (page == 2) Gpu(r); else if (page == 3) Drives(r); else if (page == 4) Memory(r); else if (page == 5) Parts(r); else Main(r); }
        public void Draw(Reading r, int page, bool flip, ushort[] o) { Draw(r, page, o); }
        public void Draw(Reading r, int page, ushort[] o)
        {
            if (page == TeamOptions.Page) { TeamPicture(o, null); return; }
            Ready(page); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(back[page], 0, 0); g.CompositingMode = CompositingMode.SourceOver;
            Edge(r, page); marks = page == 0 ? new List<RectangleF>() : null; Page(r, page);
            g.Flush();
            var now = Pixels(canvas); if (See) { var old = near[page]; near[page] = Near(page, now);
                // During slow transmission the usual 350ms grace can expire before the next stats update.
                // Keep the union of old glyph footprints on the stats layer until animation resumes.
                if (HoldText && freed != null && freedPage == page)
                    for (int k=0; k<old.Length; k++) if (freed[k]>old[k]) old[k]=freed[k];
                freed = old; freedPage = page; Share(page, old); }
            var mask = fire[page]; for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int i = At(x, y, turn), c = now[y * cw + x]; if (!mask[i]) o[i] = Rgb565(light == 100 ? c : ((c >> 16 & 255) * light / 100 << 16) | ((c >> 8 & 255) * light / 100 << 8) | (c & 255) * light / 100); }
        }

        // The page without its text: a new page first shows its empty boxes, so an old and a new page are never seen together. Where flames belong nothing is changed.
        public void Bare(int page, ushort[] o)
        {
            if (page == TeamOptions.Page) { Array.Clear(o, 0, o.Length); return; }
            Ready(page); var mask = fire[page]; var p = plain[page]; for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { int i = At(x, y, turn), c = p[y * cw + x]; if (!mask[i]) o[i] = Rgb565(light == 100 ? c : ((c >> 16 & 255) * light / 100 << 16) | ((c >> 8 & 255) * light / 100 << 8) | (c & 255) * light / 100); }
        }

        // Puts one fire picture into the parts around the cards.
        public void Burn(ushort[] picture, int page, bool flip, ushort[] o) { Burn(picture, page, o); }
        public void Burn(ushort[] picture, int page, ushort[] o)
        {
            if (page == TeamOptions.Page) return;
            Ready(page); var mask = fire[page]; var g1 = glass[page]; var w = weak[page]; for (int i = 0; i < o.Length; i++) if (mask[i]) { int n = from[i]; o[i] = picture == null || n < 0 ? g1[i] ? FireLoop.GlassGround : FireLoop.Ground : FireLoop.Shade(picture[n] & 255, n % W, n / W, w[i], g1[i]); }
        }
        // Newest flames for the open strip only, with the soft shutter.
        public void Strip(FireLoop f, double seconds, int page, ushort[] o)
        {
            if (page == TeamOptions.Page) { Campfires(f, seconds, o, null); return; }
            Ready(page); var g1 = glass[page]; var w = weak[page]; foreach (int i in lowAt[page]) { int n = from[i], x = n % W, y = n / W; o[i] = FireLoop.Shade(f.One(seconds, x, y), x, y, w[i], g1[i]); }
        }

        public static ushort Rgb565(int c) { return (ushort)(((c >> 8) & 0xF800) | ((c >> 5) & 0x07E0) | ((c >> 3) & 0x001F)); }

        // Where a point of the picture sits in the panel's upright 320x480 memory. 0 wide, 1 wide upside down, 2 tall, 3 tall upside down.
        public static int At(int x, int y, int turn)
        {
            return turn == 0 ? x * Proto.W + (H - 1 - y) : turn == 1 ? (W - 1 - x) * Proto.W + y : turn == 2 ? y * Proto.W + x : (Proto.H - 1 - y) * Proto.W + (Proto.W - 1 - x);
        }
        public static int At(int x, int y, bool flip) { return At(x, y, flip ? 1 : 0); }

        // The reverse, so a simulated panel can be saved as an ordinary picture.
        public static Bitmap FromPanel(ushort[] p, bool flip) { return FromPanel(p, flip ? 1 : 0); }
        public static Bitmap FromPanel(ushort[] p, int turn)
        {
            int w = turn > 1 ? 320 : 480, h = turn > 1 ? 480 : 320; var b = new Bitmap(w, h, PixelFormat.Format32bppRgb); var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); var line = new int[w];
            try
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++) { int c = p[At(x, y, turn)]; line[x] = ((c >> 11) * 255 / 31 << 16) | (((c >> 5) & 63) * 255 / 63 << 8) | ((c & 31) * 255 / 31); }
                    Marshal.Copy(line, 0, IntPtr.Add(d.Scan0, y * d.Stride), w);
                }
            }
            finally { b.UnlockBits(d); }
            return b;
        }

        public void Dispose()
        { foreach (var f in sizes.Values) f.Dispose(); g.Dispose(); canvas.Dispose(); foreach (var b in back) if (b != null) b.Dispose(); if (bare != null) bare.Dispose(); foreach (var f in thin.Values) f.Dispose(); left.Dispose(); right.Dispose(); mid.Dispose(); }
    }
}

