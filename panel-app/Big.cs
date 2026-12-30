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
        readonly int pw, ph; readonly float big = 1, sx = 1, sy = 1; Bitmap bare; int barePage = -1; int[] barePix;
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
            if (bare == null) bare = new Bitmap(pw, ph, PixelFormat.Format32bppRgb); if (barePage != page) { barePage = -1; Cards(bare, Shown(page), Ground, Card, Rim, RimLow, true); var pix = new int[pw * ph]; Take(bare, pix); barePix = pix; barePage = page; } return barePix;
        }
        // The page with its readings, in full brightness.
        public void Sheet(Reading r, int page, int[] o)
        {
            Bare(page); g.ResetTransform(); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(bare, new Rectangle(0, 0, pw, ph), 0, 0, pw, ph, GraphicsUnit.Pixel); g.CompositingMode = CompositingMode.SourceOver; g.ScaleTransform(big, big); Page(r, page); g.Flush(); Take(canvas, o);
        }
        void Take(Bitmap b, int[] o) { var d = b.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < ph; y++) Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), o, y * pw, pw); } finally { b.UnlockBits(d); } }
        public int Percent { get { return light; } }
        public int GroundRgb { get { return Ground.ToArgb() & 0xFFFFFF; } }
    }

    // The flames behind the boxes of a large picture. They are weaker close to letters, so every number stays easy to read.
    public sealed class BigFire
    {
        readonly int w, h, rows, cols, off, unitsH; public readonly int Top; readonly ushort[] keep; readonly float[] low; readonly int[] xi; readonly float[] xw; readonly float unit; int[] table;
        public BigFire(int w, int h, Look look, int light)
        {
            this.w = w; this.h = h; var u = Face.Units(w, h); unitsH = u.Height; bool up = h > w; rows = Face.StripH; cols = up ? 320 : FireLoop.W; off = (FireLoop.W - cols) / 2; unit = h / (float)unitsH; Top = Math.Max(0, h - (int)Math.Round(rows * unit)); keep = new ushort[w * (h - Top)]; low = new float[rows * cols];
            xi = new int[w]; xw = new float[w * 4]; for (int x = 0; x < w; x++) { float p = (x + 0.5f) * cols / w - 0.5f; int i = (int)Math.Floor(p); xi[x] = i; Weights(p - i, xw, x * 4); } table = FireLoop.Smooth(look.Palette(), look.Num("flame_light") / 100.0 * light / 100.0); most = look.Num("flame_inside") / 100f;
        }
        readonly float most;
        // Soft steps between the pictures' own pixels (Mitchell and Netravali).
        static void Weights(float t, float[] o, int at) { for (int k = -1; k <= 2; k++) { float d = Math.Abs(t - k); o[at + k + 1] = d < 1 ? (7 * d * d * d - 12 * d * d + 16 / 3f) / 6 : d < 2 ? (-7 / 3f * d * d * d + 12 * d * d - 20 * d + 32 / 3f) / 6 : 0; } }

        // Where flames may go. Called when the readings changed.
        public void Prepare(int[] now, int[] bare, int ground)
        {
            int n = h - Top, r = Math.Max(1, (int)Math.Round(1.9f * unit)); if (cover == null) { soft = new float[w * n]; cover = new float[w * n]; } var a = cover; Parallel.For(0, n, y => { int at = (y + Top) * w; for (int x = 0; x < w; x++) a[y * w + x] = ((now[at + x] ^ bare[at + x]) & 0xFFFFFF) != 0 ? 1 : 0; });
            for (int pass = 0; pass < 2; pass++) Blur(a, soft, n, r); float k = 34 * unit;
            Parallel.For(0, n, y =>
            {
                float up = Math.Min(1, y / k); up = up * up * (3 - 2 * up); int at = (y + Top) * w;
                for (int x = 0; x < w; x++) { float v = (bare[at + x] & 0xFFFFFF) == ground ? 1 : most * up; keep[y * w + x] = (ushort)(256 * v * Math.Max(0, 1 - 3.2f * a[y * w + x])); }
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
    }
}
