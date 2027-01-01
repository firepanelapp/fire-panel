// The same pages for any screen: a monitor, a small extra display or a window, in its own sharpness and shape.
// Letters and boxes are drawn anew in the size of the screen, never blown up. Only the flames are enlarged, softly.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace PanelApp
{
    public sealed partial class Face
    {
        readonly int pw, ph; readonly float big = 1, sx = 1, sy = 1; Bitmap bare; int barePage = -1; int[] barePix; bool[] open;
        // How large the page is in its own units for a screen of this shape. The shorter side keeps the size the boxes were made for.
        public static Size Units(int w, int h)
        {
            double a = Math.Max(w, h) / (double)Math.Min(w, h); int u = a >= 1.5 ? 320 : (int)Math.Round(480 / a), v = a >= 1.5 ? (int)Math.Round(320 * a) : 480; return h > w ? new Size(u, v) : new Size(v, u);
        }
        static Look Shaped(Look l, int w, int h) { var c = l.Copy(); c.Put("turn", h > w ? 2 : 0); return c; }
        public Face(Look l, int percent, int w, int h) : this(Shaped(l, w, h), percent, new Size(w, h)) { }

        Rectangle B(int page, string id) { var b = look.Box(page, id); if (pw == 0) return b; int x = (int)Math.Round(b.X * sx), y = (int)Math.Round(b.Y * sy); return new Rectangle(x, y, (int)Math.Round(b.Right * sx) - x, (int)Math.Round(b.Bottom * sy) - y); }
        Rectangle[] Shown(int page) { var l = new System.Collections.Generic.List<Rectangle>(); foreach (var id in Look.Boxes(page)) if (look.Shown(page, id)) l.Add(B(page, id)); return l.ToArray(); }

        // Only the empty boxes of a page.
        public int[] Bare(int page)
        {
            if (bare == null) bare = new Bitmap(pw, ph, PixelFormat.Format32bppRgb); if (barePage != page) { barePage = -1; var pix = new int[pw * ph]; if (look.Is("flames") && !none) { Cards(bare, Shown(page), Color.Black, CardMark, RimMark, RimLowMark); Take(bare, pix); var o = new bool[pix.Length]; for (int i = 0; i < o.Length; i++) o[i] = (pix[i] & 0xFFFFFF) == 0; open = o; } Cards(bare, Shown(page), Ground, Card, Rim, RimLow, true); Take(bare, pix); barePix = pix; barePage = page; } return barePix;
        }
        // Which points lie between the boxes. They can have the same color as the inside of the boxes, so it cannot be seen in the picture. Null: there are no boxes.
        public bool[] Open(int page) { Bare(page); return open; }
        // The page with its readings, in full brightness.
        public void Sheet(Reading r, int page, int[] o)
        {
            if (page == TeamOptions.Page) { TeamPicture(null, o); return; }
            Bare(page); g.ResetTransform(); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(bare, new Rectangle(0, 0, pw, ph), 0, 0, pw, ph, GraphicsUnit.Pixel); g.CompositingMode = CompositingMode.SourceOver; g.ScaleTransform(big, big); Edge(r, page); Page(r, page); g.Flush(); Take(canvas, o);
        }
        void Take(Bitmap b, int[] o) { var d = b.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < ph; y++) Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), o, y * pw, pw); } finally { b.UnlockBits(d); } }
        public int Percent { get { return light; } }
        public int CardRgb { get { return Card.ToArgb() & 0xFFFFFF; } } public int GroundRgb { get { return Ground.ToArgb() & 0xFFFFFF; } }
    }

    // The flames behind the boxes of a large picture. They are weaker close to letters, so every number stays easy to read.
    public sealed class BigFire
    {
        readonly int w, h, rows, cols, off, unitsH; public readonly int Top; readonly ushort[] keep; readonly float[] low; readonly int[] xi; readonly float[] xw; readonly float unit; int[] table;
        public BigFire(int w, int h, Look look, int light)
        {
            this.w = w; this.h = h; var u = Face.Units(w, h); unitsH = u.Height; bool up = h > w; rows = Face.StripH; cols = up ? 320 : FireLoop.W; off = (FireLoop.W - cols) / 2; unit = h / (float)unitsH; Top = Math.Max(0, h - (int)Math.Round(rows * unit)); keep = new ushort[w * (h - Top)]; low = new float[rows * cols];
            xi = new int[w]; xw = new float[w * 4]; for (int x = 0; x < w; x++) { float p = (x + 0.5f) * cols / w - 0.5f; int i = (int)Math.Floor(p); xi[x] = i; Weights(p - i, xw, x * 4); } table = FireLoop.Smooth(look.Palette(), look.Num("flame_light") / 100.0 * light / 100.0); most = look.NoBoxes ? 1 : look.Num("flame_inside") / 100f;
        }
        readonly float most;
        // Soft steps between the pictures' own pixels (Mitchell and Netravali).
        static void Weights(float t, float[] o, int at) { for (int k = -1; k <= 2; k++) { float d = Math.Abs(t - k); o[at + k + 1] = d < 1 ? (7 * d * d * d - 12 * d * d + 16 / 3f) / 6 : d < 2 ? (-7 / 3f * d * d * d + 12 * d * d - 20 * d + 32 / 3f) / 6 : 0; } }

        // Where flames may go. Called when the readings changed.
        public void Prepare(int[] now, int[] bare, bool[] open)
        {
            int n = h - Top, r = Math.Max(1, (int)Math.Round(1.9f * unit)); if (cover == null) { soft = new float[w * n]; cover = new float[w * n]; } var a = cover; Parallel.For(0, n, y => { int at = (y + Top) * w; for (int x = 0; x < w; x++) a[y * w + x] = ((now[at + x] ^ bare[at + x]) & 0xFFFFFF) != 0 ? 1 : 0; });
            for (int pass = 0; pass < 2; pass++) Blur(a, soft, n, r); float k = 34 * unit;
            Parallel.For(0, n, y =>
            {
                float up = Math.Min(1, y / k); up = up * up * (3 - 2 * up); int at = (y + Top) * w;
                for (int x = 0; x < w; x++) { float v = open != null && open[at + x] ? 1 : most * up; keep[y * w + x] = (ushort)(256 * v * Math.Max(0, 1 - 3.2f * a[y * w + x])); }
            });
        }
        float[] cover, soft;
        void Blur(float[] a, float[] b, int n, int r)
        {
            float q = 1f / (2 * r + 1);
            Parallel.For(0, n, y => { int row = y * w; float s = 0; for (int x = 0; x <= Math.Min(r, w - 1); x++) s += a[row + x]; for (int x = 0; x < w; x++) { b[row + x] = s * q; if (x + r + 1 < w) s += a[row + x + r + 1]; if (x - r >= 0) s -= a[row + x - r]; } });
            Parallel.For(0, (w + 63) / 64, part => { int from = part * 64, to = Math.Min(w, from + 64); var s = new float[to - from]; for (int y = 0; y <= Math.Min(r, n - 1); y++) for (int x = from; x < to; x++) s[x - from] += b[y * w + x]; for (int y = 0; y < n; y++) for (int x = from; x < to; x++) { a[y * w + x] = Math.Max(0, s[x - from] * q); if (y + r + 1 < n) s[x - from] += b[(y + r + 1) * w + x]; if (y - r >= 0) s[x - from] -= b[(y - r) * w + x]; } });
        }

        static readonly ParallelOptions Few = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) };
        // Adds the light of the flames of this moment to the page, from the row Top to the bottom.
        public void Burn(FireLoop f, double seconds, int[] now, int[] o)
        {
            Parallel.For(0, rows, Few, y => { int fy = FireLoop.H - rows + y; for (int x = 0; x < cols; x++) low[y * cols + x] = f.One(seconds, off + x, fy); }); int n = h - Top;
            Parallel.For(0, (n + 15) / 16, Few, part =>
            {
                var line = new float[cols + 6]; var v = new float[4]; for (int y = part * 16; y < Math.Min(n, part * 16 + 16); y++)
                {
                    float p = (y + 0.5f) * rows / n - 0.5f; int j = (int)Math.Floor(p); Weights(p - j, v, 0); int r0 = Clip(j - 1) * cols, r1 = Clip(j) * cols, r2 = Clip(j + 1) * cols, r3 = Clip(j + 2) * cols;
                    for (int x = 0; x < cols; x++) line[x + 2] = low[r0 + x] * v[0] + low[r1 + x] * v[1] + low[r2 + x] * v[2] + low[r3 + x] * v[3]; line[0] = line[1] = line[2]; line[cols + 2] = line[cols + 3] = line[cols + 4] = line[cols + 1];
                    int at = (y + Top) * w, k = y * w; for (int x = 0; x < w; x++)
                    {
                        int c = now[at + x], g = keep[k + x]; if (g == 0) { o[at + x] = c; continue; } int i = xi[x] + 1, q = x * 4; float e = line[i] * xw[q] + line[i + 1] * xw[q + 1] + line[i + 2] * xw[q + 2] + line[i + 3] * xw[q + 3]; int m = (int)(e * g * (4 / 256f)); if (m <= 0) { o[at + x] = c; continue; }
                        int t = table[m > 1023 ? 1023 : m]; if (t == 0) { o[at + x] = c; continue; } int cr = c >> 16 & 255, cg = c >> 8 & 255, cb = c & 255, tr = t >> 16 & 255, tg = t >> 8 & 255, tb = t & 255; o[at + x] = (cr + tr - cr * tr / 255) << 16 | (cg + tg - cg * tg / 255) << 8 | (cb + tb - cb * tb / 255);
                    }
                }
            });
        }
        int Clip(int j) { return j < 0 ? 0 : j >= rows ? rows - 1 : j; }
        public int[] Table { get { return table; } }
    }

    // The floating embers of the USB screen, on a monitor, in a window or on another small screen: the same tracks, drawn in the size of that screen.
    // They stay behind the text and the borders, and beside a letter only the points next to it get dark, in the shape of the letter. Above the flames only the little places they touch are drawn anew.
    public sealed class BigEmbers
    {
        readonly int w, h, top, reach; readonly float unit, high; readonly int[] table; readonly Embers all; readonly Dot[] dots = new Dot[60]; readonly byte[] full, soft; readonly Rectangle[] was = new Rectangle[60]; public readonly System.Collections.Generic.List<Rectangle> Touched = new System.Collections.Generic.List<Rectangle>(); public int Shown;
        public BigEmbers(int w, int h, int top, int[] table)
        {
            this.w = w; this.h = h; this.top = top; this.table = table; var u = Face.Units(w, h); unit = Math.Min(w / (float)u.Width, h / (float)u.Height); high = u.Height; reach = (int)Math.Ceiling(13 * unit); full = new byte[w * h]; soft = new byte[w * h]; all = new Embers(u.Width, u.Height, Math.Max(20, Math.Min(60, (int)Math.Round(35.0 * u.Width * u.Height / 153600))), 7);
        }
        // Where something stands in the way: 1 a letter or a bar, 2 a border. Called when the readings changed, before the picture is dimmed.
        public void Prepare(int[] now, int[] bare, int card, int ground)
        {
            Parallel.For(0, h, y => { for (int i = y * w; i < y * w + w; i++) { int b = bare[i] & 0xFFFFFF; full[i] = (byte)(b != (now[i] & 0xFFFFFF) ? 1 : b == card || b == ground ? 0 : 2); } }); Array.Clear(was, 0, was.Length); Array.Clear(soft, 0, soft.Length);
        }
        float Room(int x0, int y0)
        {
            int step = Math.Max(1, (int)(unit / 1.5f)), best = reach * reach + 1; for (int y = Math.Max(0, y0 - reach); y <= Math.Min(h - 1, y0 + reach); y += step) for (int x = Math.Max(0, x0 - reach); x <= Math.Min(w - 1, x0 + reach); x += step) { if (full[y * w + x] != 1) continue; int far = (x - x0) * (x - x0) + (y - y0) * (y - y0); if (far < best) best = far; } return (float)Math.Sqrt(best) / unit;
        }
        // How much of an ember is seen on this point, as on the USB screen. Worked out when an ember comes by, and kept until the readings change.
        float Clear(int x0, int y0)
        {
            int k = y0 * w + x0; if (soft[k] > 0) return (soft[k] - 1) / 200f; float most = 4 * unit; int far0 = (int)Math.Ceiling(most), step = Math.Max(1, (int)(unit / 3)); float best = most * most; for (int y = Math.Max(0, y0 - far0); y <= Math.Min(h - 1, y0 + far0); y += step) for (int x = Math.Max(0, x0 - far0); x <= Math.Min(w - 1, x0 + far0); x += step) { if (full[y * w + x] != 1) continue; float far = (x - x0) * (x - x0) + (y - y0) * (y - y0); if (far < best) best = far; }
            float seen = Face.Edge(Math.Sqrt(best) / unit); soft[k] = (byte)(1 + 200 * seen); return (soft[k] - 1) / 200f;
        }
        // Now: the page without flames. O: the picture, its flames are new already.
        public void Burn(double seconds, int[] now, int[] o)
        {
            Touched.Clear(); Shown = 0; foreach (var r in was) for (int y = r.Top; y < Math.Min(r.Bottom, top); y++) Array.Copy(now, y * w + r.X, o, y * w + r.X, r.Width);
            int n = all.Fill(seconds, dots); for (int k = 0; k < dots.Length; k++)
            {
                var old = was[k]; was[k] = Rectangle.Empty; if (k < n && dots[k].Heat >= 40) was[k] = One(dots[k], o); if (was[k].Width > 0) Shown++;
                // The old and the new place together, so nothing flickers. When an ember begins anew elsewhere they are two.
                var a = Above(old); var b = Above(was[k]); if (a.Width > 0 && b.Width > 0) { var both = Rectangle.Union(a, b); if (both.Width * both.Height <= 2 * (a.Width * a.Height + b.Width * b.Height)) { Touched.Add(both); continue; } } if (a.Width > 0) Touched.Add(a); if (b.Width > 0) Touched.Add(b);
            }
        }
        Rectangle Above(Rectangle r) { return r.Width <= 0 || r.Y >= top ? Rectangle.Empty : new Rectangle(r.X, r.Y, r.Width, Math.Min(r.Bottom, top) - r.Y); }
        Rectangle One(Dot d, int[] o)
        {
            float r = Math.Max(1.3f, Math.Min(2.4f, d.Size * 1.2f)), cx = (d.X + 0.5f) * unit, cy = (d.Y + 0.5f) * unit; bool deep = d.Y > high - Face.StripH + 6; if (cy < -4 * r * unit || cx < 0 || cx >= w) return Rectangle.Empty;
            bool close = Room((int)cx, (int)cy) < 13; float heat = Math.Min(255, d.Heat * (deep ? 1.35f : 1.15f)), size = Math.Max(0.8f, r * (unit > 1 ? (float)Math.Pow(unit, 0.6) : unit)), trail = unit > 1 ? 0.16f + 0.24f * Math.Min(1, (unit - 1) / 2) : 0.16f;
            int x0 = Math.Max(0, (int)(cx - 1.5f * size)), x1 = Math.Min(w, (int)(cx + 1.5f * size) + 2), y0 = Math.Max(0, (int)(cy - 1.5f * size)), y1 = Math.Min(h, (int)(cy + 3.6f * size) + 2); if (x1 <= x0 || y1 <= y0) return Rectangle.Empty;
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
            {
                int i = y * w + x; if (full[i] != 0) continue; float dx = (x + 0.5f - cx) / size, dy = (y + 0.5f - cy) / size, far = dx * dx + dy * dy * (dy < 0 ? 1 : trail); if (far > 2.6f) continue; float glow = close ? heat * Clear(x, y) : heat; int t = table[(int)(4 * glow * Math.Exp(-0.9f * far))]; if (t == 0) continue;
                int c = o[i]; o[i] = Math.Max(c & 0xFF0000, t & 0xFF0000) | Math.Max(c & 0xFF00, t & 0xFF00) | Math.Max(c & 0xFF, t & 0xFF);
            }
            return new Rectangle(x0, y0, x1 - x0, y1 - y0);
        }
    }
}
