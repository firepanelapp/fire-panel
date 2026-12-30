// Draws the Fire Panel icon: a small dark screen with a gauge, a smooth flame in it, and a glow of fire along the bottom.
//   MakeIcon.exe OUT.ico SHEET.png
// Large sizes are drawn four times too large and made smaller. Small sizes leave out the fine parts, so they stay clear on the taskbar.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

static class MakeIcon
{
    static GraphicsPath Round(RectangleF r, float d) { var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
    static Color C(int a, int r, int g, int b) { return Color.FromArgb(a, r, g, b); }

    // Flames in a box of 100 by 130. Each has a main tongue that leans over and smaller ones beside it.
    static GraphicsPath Outer()
    {
        var p = new GraphicsPath(); p.StartFigure();
        p.AddBezier(50, 130, 18, 130, 2, 108, 4, 82); p.AddBezier(4, 82, 6, 66, 17, 58, 20, 42); p.AddBezier(20, 42, 28, 48, 32, 56, 32, 66); p.AddBezier(32, 66, 44, 50, 52, 28, 44, 0);
        p.AddBezier(44, 0, 66, 12, 78, 34, 76, 56); p.AddBezier(76, 56, 82, 52, 84, 46, 84, 38); p.AddBezier(84, 38, 94, 54, 98, 68, 96, 86); p.AddBezier(96, 86, 94, 112, 78, 130, 50, 130); p.CloseFigure(); return p;
    }
    static GraphicsPath Middle()
    {
        var p = new GraphicsPath(); p.StartFigure(); p.AddBezier(50, 128, 28, 128, 16, 114, 18, 94); p.AddBezier(18, 94, 20, 84, 26, 80, 29, 70); p.AddBezier(29, 70, 35, 76, 37, 82, 37, 88); p.AddBezier(37, 88, 48, 74, 56, 56, 54, 32);
        p.AddBezier(54, 32, 68, 46, 72, 62, 70, 78); p.AddBezier(70, 78, 75, 75, 77, 70, 78, 65); p.AddBezier(78, 65, 84, 76, 85, 84, 84, 94); p.AddBezier(84, 94, 82, 114, 70, 128, 50, 128); p.CloseFigure(); return p;
    }
    static GraphicsPath Core()
    {
        var p = new GraphicsPath(); p.StartFigure(); p.AddBezier(51, 126, 37, 126, 30, 116, 32, 104); p.AddBezier(32, 104, 35, 92, 52, 84, 53, 64); p.AddBezier(53, 64, 66, 78, 71, 92, 70, 104); p.AddBezier(70, 104, 69, 118, 63, 126, 51, 126); p.CloseFigure(); return p;
    }
    static Brush Down(RectangleF r, float[] at, Color[] c) { return new LinearGradientBrush(RectangleF.Inflate(r, 2, 2), Color.Black, Color.Black, 90f) { InterpolationColors = new ColorBlend { Positions = at, Colors = c } }; }

    static Bitmap Blur(Bitmap b, int r)
    {
        int w = b.Width, h = b.Height; var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb); var a = new byte[d.Stride * h]; Marshal.Copy(d.Scan0, a, 0, a.Length); var o = new byte[a.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < h; y++) for (int k = 0; k < 4; k++) { int sum = 0, row = y * d.Stride; for (int x = -r; x <= r; x++) sum += x >= 0 && x < w ? a[row + x * 4 + k] : 0; for (int x = 0; x < w; x++) { o[row + x * 4 + k] = (byte)(sum / (2 * r + 1)); int u = x + r + 1, v = x - r; sum += (u < w ? a[row + u * 4 + k] : 0) - (v >= 0 ? a[row + v * 4 + k] : 0); } }
            for (int x = 0; x < w; x++) for (int k = 0; k < 4; k++) { int sum = 0, c = x * 4 + k; for (int y = -r; y <= r; y++) sum += y >= 0 && y < h ? o[y * d.Stride + c] : 0; for (int y = 0; y < h; y++) { a[y * d.Stride + c] = (byte)(sum / (2 * r + 1)); int u = y + r + 1, v = y - r; sum += (u < h ? o[u * d.Stride + c] : 0) - (v >= 0 ? o[v * d.Stride + c] : 0); } }
        }
        Marshal.Copy(a, 0, d.Scan0, a.Length); b.UnlockBits(d); return b;
    }
    static void Soft(Graphics g, int n, int r, Action<Graphics> draw) { using (var b = new Bitmap(n, n, PixelFormat.Format32bppPArgb)) { using (var h = Graphics.FromImage(b)) { h.SmoothingMode = SmoothingMode.AntiAlias; h.Transform = g.Transform; draw(h); } Blur(b, r); var t = g.Transform; g.ResetTransform(); g.DrawImage(b, 0, 0, n, n); g.Transform = t; } }

    static Bitmap Draw(int size)
    {
        int n = size * 4; float k = n / 256f; bool tiny = size <= 24, small = size <= 48; var b = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.ScaleTransform(k, k); float edge = tiny ? 4 : 10; var body = new RectangleF(edge, edge, 256 - 2 * edge, 256 - 2 * edge); float bezel = tiny ? 14 : small ? 12 : 11;
            if (!small) Soft(g, n, (int)(4 * k), h => { using (var p = Round(new RectangleF(body.X, body.Y + 5, body.Width, body.Height), 104)) using (var c = new SolidBrush(C(150, 0, 0, 0))) h.FillPath(c, p); });
            using (var p = Round(body, 104)) { using (var c = Down(body, new[] { 0, 0.5f, 1 }, new[] { C(255, 86, 84, 94), C(255, 44, 42, 49), C(255, 74, 40, 24) })) g.FillPath(c, p); using (var c = Down(body, new[] { 0, 0.45f, 1 }, new[] { C(230, 176, 172, 184), C(120, 90, 86, 96), C(255, 255, 138, 44) })) using (var pen = new Pen(c, tiny ? 5 : 2.5f)) g.DrawPath(pen, p); }
            var screen = RectangleF.Inflate(body, -bezel, -bezel);
            using (var p = Round(screen, 84))
            {
                using (var c = Down(screen, new[] { 0, 0.55f, 1 }, new[] { C(255, 20, 17, 24), C(255, 24, 11, 9), C(255, 98, 26, 6) })) g.FillPath(c, p); var had = g.Save(); g.SetClip(p);
                // The glow behind the flame, and fire along the lower edge.
                using (var q = new GraphicsPath()) { q.AddEllipse(28, 44, 200, 230); using (var c = new PathGradientBrush(q) { CenterColor = C(210, 255, 96, 16), SurroundColors = new[] { C(0, 255, 60, 0) } }) g.FillPath(c, q); }
                if (!small) Tongues(g, n, k);
                g.Restore(had);
                if (!small) using (var pen = new Pen(C(150, 0, 0, 0), 2)) g.DrawPath(pen, p);
            }
            Gauge(g, n, k, tiny, small); Flame(g, n, k, tiny, small);
            // A soft reflection along the top of the glass.
            if (!small) using (var p = Round(RectangleF.Inflate(screen, -3, -3), 78)) { var had = g.Save(); g.SetClip(p); using (var q = new GraphicsPath()) { q.AddEllipse(-60, -150, 376, 236); using (var c = new LinearGradientBrush(new RectangleF(0, 0, 256, 100), C(44, 255, 255, 255), C(0, 255, 255, 255), 90f)) g.FillPath(c, q); } g.Restore(had); }
        }
        var o = new Bitmap(size, size, PixelFormat.Format32bppPArgb); var src = b.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb); var s = new byte[src.Stride * n]; Marshal.Copy(src.Scan0, s, 0, s.Length); b.UnlockBits(src);
        var dst = o.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb); var t = new byte[dst.Stride * size]; for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) for (int c = 0; c < 4; c++) { int sum = 0; for (int v = 0; v < 4; v++) for (int u = 0; u < 4; u++) sum += s[(y * 4 + v) * src.Stride + (x * 4 + u) * 4 + c]; t[y * dst.Stride + x * 4 + c] = (byte)((sum + 8) / 16); } Marshal.Copy(t, 0, dst.Scan0, t.Length); o.UnlockBits(dst); b.Dispose(); return o;
    }

    static void Tongues(Graphics g, int n, float k)
    {
        var r = new[] { new[] { 14, 78, 74 }, new[] { 52, 46, 52 }, new[] { 170, 50, 58 }, new[] { 202, 88, 78 }, new[] { 92, 32, 60 }, new[] { 134, 30, 56 } };      // middle, height, width
        Soft(g, n, (int)(2.4f * k), h => { foreach (var t in r) using (var p = Outer()) using (var m = new Matrix()) { m.Translate(t[0] - t[2] / 2f, 246 - t[1]); m.Scale(t[2] / 100f, t[1] / 130f); p.Transform(m); using (var c = Down(new RectangleF(0, 246 - t[1], 256, t[1]), new[] { 0, 0.45f, 1 }, new[] { C(70, 220, 40, 4), C(190, 255, 92, 12), C(255, 255, 190, 70) })) h.FillPath(c, p); } });
    }

    // The gauge around the flame, like a rev counter: most of it is lit, from yellow to red.
    static void Gauge(Graphics g, int n, float k, bool tiny, bool small)
    {
        if (tiny) return; float w = small ? 19 : 13; var r = new RectangleF(44, 38, 168, 168); const float from = 140, all = 260, lit = 196;
        using (var pen = new Pen(C(255, 62, 56, 64), w) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, r, from, all);
        Action<Graphics, float, int> arc = (h, wide, a) => { for (float d = 0; d < lit; d += 2) { float u = d / lit; var c = u < 0.5f ? C(a, 255, (int)(214 - 80 * u), (int)(84 - 100 * u)) : C(a, 255, (int)(174 - 200 * (u - 0.5f)), (int)(34 - 30 * (u - 0.5f))); using (var pen = new Pen(c, wide) { StartCap = d == 0 ? LineCap.Round : LineCap.Flat, EndCap = d + 2 >= lit ? LineCap.Round : LineCap.Flat }) h.DrawArc(pen, r, from + d, d + 2 >= lit ? 2 : 3); } };
        if (!small) Soft(g, n, (int)(5 * k), h => arc(h, w + 6, 150)); arc(g, w, 255);
        if (small) return;
        for (int i = 1; i < 10; i++) { double a = (from + all * i / 10) * Math.PI / 180; float x = (float)Math.Cos(a), y = (float)Math.Sin(a), cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2; using (var pen = new Pen(C(i * 26 <= lit ? 230 : 120, 255, 226, 190), i % 5 == 0 ? 3 : 2) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, cx + x * 71, cy + y * 71, cx + x * (i % 5 == 0 ? 63 : 66), cy + y * (i % 5 == 0 ? 63 : 66)); }
    }

    static void Flame(Graphics g, int n, float k, bool tiny, bool small)
    {
        float high = tiny ? 200 : small ? 150 : 138, wide = high * 100 / 130, x = 128 - wide / 2, y = tiny ? 28 : small ? 62 : 66; Action<Graphics, GraphicsPath, Brush> put = (h, p, c) => { using (var m = new Matrix()) { m.Translate(x, y); m.Scale(wide / 100, high / 130); p.Transform(m); h.FillPath(c, p); } c.Dispose(); p.Dispose(); };
        var r = new RectangleF(x, y, wide, high); if (!small) Soft(g, n, (int)(6 * k), h => put(h, Outer(), new SolidBrush(C(200, 255, 80, 8))));
        put(g, Outer(), Down(r, new[] { 0, 0.4f, 1 }, new[] { C(255, 226, 34, 14), C(255, 255, 84, 12), C(255, 255, 142, 24) }));
        put(g, Middle(), Down(r, new[] { 0, 0.3f, 1 }, new[] { C(255, 255, 122, 16), C(255, 255, 148, 22), C(255, 255, 204, 58) }));
        put(g, Core(), Down(r, new[] { 0, 0.55f, 1 }, new[] { C(255, 255, 196, 60), C(255, 255, 224, 110), C(255, 255, 250, 226) }));
    }

    static void Main(string[] a)
    {
        var sizes = new[] { 256, 128, 96, 64, 48, 40, 32, 24, 20, 16 }; var files = new List<byte[]>(); var pics = new List<Bitmap>(); foreach (int s in sizes) { var b = Draw(s); pics.Add(b); using (var m = new MemoryStream()) { using (var c = b.Clone(new Rectangle(0, 0, s, s), PixelFormat.Format32bppArgb)) { if (s == 256) c.Save(m, ImageFormat.Png); else Dib(c, m); } files.Add(m.ToArray()); } }
        using (var f = new BinaryWriter(File.Create(a[0]))) { f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length); int at = 6 + 16 * sizes.Length; for (int i = 0; i < sizes.Length; i++) { f.Write((byte)sizes[i]); f.Write((byte)sizes[i]); f.Write((short)0); f.Write((short)1); f.Write((short)32); f.Write(files[i].Length); f.Write(at); at += files[i].Length; } foreach (var b in files) f.Write(b); }
        using (var o = new Bitmap(1180, 560)) { using (var g = Graphics.FromImage(o)) { g.Clear(C(255, 32, 34, 40)); g.FillRectangle(Brushes.WhiteSmoke, 0, 420, 1180, 140); int x = 20; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; foreach (var p in pics) { g.DrawImage(p, x, 20, p.Width, p.Height); g.DrawImage(p, x, 430, Math.Min(120, p.Width), Math.Min(120, p.Width)); x += p.Width + 24; } x = 20; foreach (int i in new[] { 4, 6, 7, 9 }) { g.DrawImage(pics[i], 420 + x, 200, 170, 170); x += 184; } } o.Save(a[1]); }
    }
    static void Dib(Bitmap b, Stream s)
    {
        int n = b.Width; var w = new BinaryWriter(s); w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(0); w.Write(0L); w.Write(0L); for (int y = n - 1; y >= 0; y--) for (int x = 0; x < n; x++) w.Write(b.GetPixel(x, y).ToArgb()); w.Write(new byte[(n + 31) / 32 * 4 * n]); w.Flush();
    }
}
