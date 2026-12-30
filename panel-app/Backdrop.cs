// What is behind everything in the remote: a painted night landscape in the color of the flames, the frame around the picture, the header, and a few slow embers.
// All but the embers is painted once into a picture and only again when the window or the flame color changes.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PanelApp
{
    sealed class Backdrop : IDisposable
    {
        Bitmap map; Size size; Rectangle pic, card; bool plain; Color accent; float s; int room; static float[] grain;
        public Bitmap Map { get { return map; } } public long BuildMs;
        public RectangleF Frame { get { return RectangleF.Inflate(pic, 13 * s, 13 * s); } }

        // True when it was painted anew.
        public bool Ensure(Size size, int room, Rectangle pic, float s, Color accent, Icon icon, Rectangle card, bool plain)
        {
            if (map != null && size == this.size && room == this.room && pic == this.pic && accent == this.accent && card == this.card && plain == this.plain) return false; this.card = card; this.plain = plain; if (size.Width < 2 || size.Height < 2) return false;
            var watch = System.Diagnostics.Stopwatch.StartNew(); this.size = size; this.room = room; this.pic = pic; this.s = s; this.accent = accent; if (map == null || map.Size != size) { if (map != null) map.Dispose(); map = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb); }
            Glow(); using (var g = Graphics.FromImage(map)) { g.SmoothingMode = SmoothingMode.AntiAlias; Device(g); Header(g, icon); if (card.Width > 0) for (int k = 16; k > 0; k--) using (var p = Skin.Round(new RectangleF(card.X - k * s, card.Y - k * s + 6 * s, card.Width + 2 * k * s, card.Height + 2 * k * s), (28 + 2 * k) * s)) using (var b = new SolidBrush(Color.FromArgb(9, 0, 0, 0))) g.FillPath(b, p); } BuildMs = watch.ElapsedMilliseconds; return true;
        }

        // A night landscape in the color of the flames: veils of light in the sky, a glow behind the picture, stars, and mountain lines in the mist below.
        // It stays dark where words are written, and the fine grain keeps such slow gradients free of visible steps.
        void Glow()
        {
            int w = size.Width, h = size.Height; if (grain == null) { var r = new Random(7); var fresh = new float[128 * 128]; for (int i = 0; i < fresh.Length; i++) fresh[i] = (float)(r.NextDouble() + r.NextDouble()) * 0.5f; grain = fresh; }
            float unit = 840 * s, cx = pic.X + pic.Width / 2f, cy = pic.Y + pic.Height / 2f, sx = pic.Width * 0.50f, sy = pic.Height * 0.52f, power = plain ? 0.62f : 1; var o = new int[w * h];
            // The second color lies a little further round the circle of colors, so the light is never of one flat color.
            float tone, sat, val; Hue.From(accent, out tone, out sat, out val); var near = One(accent); var far = One(Hue.Of((tone + (tone < 60 ? 318 : tone < 180 ? 46 : 52)) % 360, Math.Min(1, sat * 0.86f), 0.92f)); var deep = One(Hue.Of((tone + 24) % 360, Math.Min(0.72f, sat), 0.30f)); if (tone < 40) near = near * 0.96f;
            const int Hills = 4; var line = new float[Hills][]; for (int i = 0; i < Hills; i++) { line[i] = new float[w]; for (int x = 0; x < w; x++) { float q = x / unit; line[i][x] = h - unit * (0.250f - 0.052f * i + (0.200f - 0.022f * i) * (Scenes.Ridge(q * (0.75f + 0.42f * i) + 0.2f, 5 + i * 2.7f, 0.47f) - 0.42f)); } }
            var veil = new float[3][]; for (int i = 0; i < 3; i++) { veil[i] = new float[w]; for (int x = 0; x < w; x++) { float q = x / unit; veil[i][x] = h * (0.60f - 0.135f * i) + unit * (0.090f * (float)Math.Sin(q * 2.0f + i * 2.2f) + 0.050f * (float)Math.Sin(q * 4.3f + i * 1.1f) + 0.09f * (Scenes.Cloud(q * 1.8f + i * 7, 2.3f, 3) - 0.5f)); } }
            Parallel.For(0, h, y =>
            {
                float v = y / (float)h, gy = (y - cy) / sy; int at = y * w, n = (y & 127) * 128; var sky = Scenes.Mix(new Scenes.C(0x0B0C17), Scenes.Mix(new Scenes.C(0x191624), deep, 0.34f), v * 1.1f);
                for (int x = 0; x < w; x++)
                {
                    float q = x / unit, p = y / unit; var c = sky; float gx = (x - cx) / sx, glow = (float)Math.Exp(-(gx * gx + gy * gy) * 0.62f);
                    for (int i = 0; i < 3; i++)
                    {
                        float d = (veil[i][x] - y) / unit; if (d < -0.05f || d > 0.62f) continue; float up = d < 0 ? (float)Math.Exp(-d * d / 0.0005f) : (float)Math.Exp(-d / (0.10f + 0.05f * i)), ray = 0.42f + 0.58f * Scenes.Cloud(q * 9 + i * 23, p * 0.9f + i, 3); c = Scenes.Add(c, Scenes.Mix(near, far, d * 3.6f + 0.16f * i) * (up * ray * (0.50f - 0.085f * i) * power));
                    }
                    c = Scenes.Add(c, near * (0.15f * glow * power)); if (v < 0.72f) { float star = Stars(q, p); if (star > 0.02f) c = Scenes.Add(c, new Scenes.C(0.9f, 0.92f, 1f) * (0.55f * star * (1 - v / 0.72f))); }
                    for (int i = 0; i < Hills; i++) { float d = y - line[i][x]; if (d < -1) continue; float t = i / (float)(Hills - 1), mist = (float)Math.Exp(-Math.Max(0, d) / (unit * 0.055f)); var own = Scenes.Mix(Scenes.Mix(new Scenes.C(0x1E1B2A), deep, 0.36f), new Scenes.C(0x07070D), 0.25f + 0.75f * t); own = Scenes.Add(own, Scenes.Mix(near, far, 0.3f) * (0.30f * (1 - 0.60f * t) * mist * power)); c = Scenes.Mix(c, own, Math.Min(1, d + 1)); }
                    float ex = (x / (float)w - 0.5f) * 2, ey = (v - 0.5f) * 2, dim = 1 - 0.30f * Math.Min(1, (ex * ex * ex * ex + ey * ey * ey * ey) * 0.55f), g = grain[n + (x & 127)]; c = c * (255 * dim); o[at + x] = 255 << 24 | Scenes.Byte(c.R + g) << 16 | Scenes.Byte(c.G + g) << 8 | Scenes.Byte(c.B + g);
                }
            });
            var l = map.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb); try { for (int y = 0; y < h; y++) Marshal.Copy(o, y * w, l.Scan0 + y * l.Stride, w); } finally { map.UnlockBits(l); }
        }
        static Scenes.C One(Color c) { return new Scenes.C(c.R / 255f, c.G / 255f, c.B / 255f); }
        static float Stars(float x, float y) { return Math.Min(1.4f, Scenes.Star(x, y, 0.016f, 0.10f) + 1.3f * Scenes.Star(x + 3, y + 7, 0.026f, 0.05f)); }
        // The picture sits in a frame like a real screen, with a soft shadow.
        void Device(Graphics g)
        {
            var f = Frame; for (int k = 14; k > 0; k--) using (var p = Skin.Round(new RectangleF(f.X - k * s, f.Y - k * s + 7 * s, f.Width + 2 * k * s, f.Height + 2 * k * s), (24 + 2 * k) * s)) using (var b = new SolidBrush(Color.FromArgb(9, 0, 0, 0))) g.FillPath(b, p);
            using (var p = Skin.Round(f, 24 * s)) { using (var b = new LinearGradientBrush(RectangleF.Inflate(f, 1, 1), Color.FromArgb(52, 50, 57), Color.FromArgb(24, 23, 27), 90f)) g.FillPath(b, p); using (var b = new LinearGradientBrush(RectangleF.Inflate(f, 2, 2), Color.FromArgb(118, 114, 124), Color.FromArgb(48, 46, 52), 90f)) using (var pen = new Pen(b, 1.2f * s)) g.DrawPath(pen, p); }
            using (var p = Skin.Round(RectangleF.Inflate(pic, 4 * s, 4 * s), 8 * s)) { using (var b = new SolidBrush(Color.FromArgb(8, 8, 9))) g.FillPath(b, p); using (var pen = new Pen(Color.FromArgb(70, accent), s)) g.DrawPath(pen, p); }
        }

        void Header(Graphics g, Icon icon)
        {
            float y = 56 * s; using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(b, 0, 0, size.Width, y); using (var pen = new Pen(Color.FromArgb(26, 255, 255, 255), Math.Max(1, s))) g.DrawLine(pen, 0, y, size.Width, y);
            if (icon != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; using (var i = icon.ToBitmap()) g.DrawImage(i, new RectangleF(16 * s, 12 * s, 32 * s, 32 * s)); }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; using (var f1 = new Font("Segoe UI Semibold", 14 * s * 96 / 72f, GraphicsUnit.Pixel)) using (var f2 = new Font("Segoe UI", 14 * s * 96 / 72f, GraphicsUnit.Pixel)) using (var b1 = new SolidBrush(Skin.Text1)) using (var b2 = new SolidBrush(Skin.Text2)) { g.DrawString("Fire Panel", f1, b1, 55 * s, 14 * s); float x = 55 * s + g.MeasureString("Fire Panel", f1).Width - 1 * s; g.DrawString("Remote", f2, b2, x, 14 * s); }
        }

        // A few embers that drift up slowly beside the picture. Left out when Windows is told not to animate.
        public void Embers(Graphics g, double t)
        {
            if (plain || !SystemInformation.UIEffectsEnabled) return; var had = g.Save(); g.SetClip(Frame, CombineMode.Exclude); g.SetClip(new RectangleF(0, 57 * s, room, size.Height), CombineMode.Intersect); g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < 30; i++)
            {
                double q = (i * 0.61803) % 1, z = (i * 0.75488 + 0.3) % 1, u = (t / (15 + 14 * z) + q) % 1; float x = (float)(((i * 0.41421 + 0.13) % 1) * room + Math.Sin(t * 0.35 + i * 2.1) * 16 * s), y = (float)(size.Height * (1.02 - u * (0.45 + 0.4 * z))), r = (float)(0.9 + 1.3 * q) * s; int a = (int)(Math.Sin(Math.PI * u) * (90 + 90 * z)); if (a < 4) continue;
                using (var b = new SolidBrush(Color.FromArgb(a / 7, accent))) { g.FillEllipse(b, x - 4 * r, y - 4 * r, 8 * r, 8 * r); g.FillEllipse(b, x - 2.4f * r, y - 2.4f * r, 4.8f * r, 4.8f * r); } using (var b = new SolidBrush(Color.FromArgb(a, (accent.R + 255) / 2, (accent.G + 255) / 2, (accent.B + 220) / 2))) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            }
            g.Restore(had);
        }

        // For the buttons that lie on it: the piece that is behind them.
        public void Under(Graphics g, Control c) { g.DrawImage(map, new Rectangle(0, 0, c.Width, c.Height), c.Left, c.Top, c.Width, c.Height, GraphicsUnit.Pixel); }
        public void Dispose() { if (map != null) map.Dispose(); map = null; }
    }
}