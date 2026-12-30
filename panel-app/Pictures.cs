// Still pictures behind the boxes of the plain style: eight scenes the app paints itself, in the sharpness of any screen, and the owner's own pictures.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace PanelApp
{
    // Every scene is a small formula for each point: u goes from 0 left to 1 right, v from 0 top to 1 bottom, a is how much wider than high it is.
    public static class Scenes
    {
        public static readonly string[] Ids = { "@aurora", "@mountains", "@sea", "@nebula", "@silk", "@lights", "@city", "@forest" }, Titles = { "Aurora", "Mountains", "Sunset sea", "Nebula", "Silk", "City lights", "Night city", "Misty forest" };
        public struct C { public float R, G, B; public C(float r, float g, float b) { R = r; G = g; B = b; } public C(int rgb) { R = (rgb >> 16 & 255) / 255f; G = (rgb >> 8 & 255) / 255f; B = (rgb & 255) / 255f; } public static C operator *(C a, float k) { return new C(a.R * k, a.G * k, a.B * k); } public static C operator +(C a, C b) { return new C(a.R + b.R, a.G + b.G, a.B + b.B); } }
        public static C Mix(C a, C b, float t) { t = t < 0 ? 0 : t > 1 ? 1 : t; return new C(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t); }
        // Light added to light, so it never becomes a flat white spot.
        public static C Add(C a, C b) { return new C(a.R + b.R * (1 - Math.Min(1, a.R)), a.G + b.G * (1 - Math.Min(1, a.G)), a.B + b.B * (1 - Math.Min(1, a.B))); }
        static float Hash(int x, int y) { unchecked { uint h = (uint)(x * 374761393 + y * 668265263); h = (h ^ h >> 13) * 1274126177; return ((h ^ h >> 16) & 0xFFFFFF) / 16777215f; } }
        static float Ease(float t) { return t * t * (3 - 2 * t); }
        public static float Step(float a, float b, float x) { float t = (x - a) / (b - a); t = t < 0 ? 0 : t > 1 ? 1 : t; return Ease(t); }
        public static float Noise(float x, float y) { int i = (int)Math.Floor(x), j = (int)Math.Floor(y); float p = Ease(x - i), q = Ease(y - j), a = Hash(i, j), b = Hash(i + 1, j), c = Hash(i, j + 1), d = Hash(i + 1, j + 1); return a + (b - a) * p + (c - a) * q + (a - b - c + d) * p * q; }
        public static float Cloud(float x, float y, int many) { float s = 0, k = 0.5f, n = 0; for (int i = 0; i < many; i++) { s += k * Noise(x, y); n += k; float t = x * 1.6f - y * 1.2f + 17.3f; y = x * 1.2f + y * 1.6f + 9.1f; x = t; k *= 0.5f; } return s / n; }
        static float Exp(float x) { return (float)Math.Exp(x); }
        static float Sin(float x) { return (float)Math.Sin(x); }
        public static float Star(float x, float y, float cell, float rare)
        {
            float gx = x / cell, gy = y / cell; int i = (int)Math.Floor(gx), j = (int)Math.Floor(gy); if (Hash(i + 71, j + 13) > rare) return 0; float dx = gx - i - 0.25f - 0.5f * Hash(i, j + 5), dy = gy - j - 0.25f - 0.5f * Hash(i + 9, j), r = 0.05f + 0.07f * Hash(i + 3, j + 31); return Exp(-(dx * dx + dy * dy) / (r * r)) * (0.35f + 0.65f * Hash(i + 41, j + 7));
        }
        // The height of a mountain line at this place.
        public static float Ridge(float x, float seed, float rough) { float s = 0, k = 0.5f, f = 1; for (int i = 0; i < 6; i++) { float n = Noise(x * f + seed * 7.7f, seed * 3.1f + i); s += k * (1 - Math.Abs(2 * n - 1)); k *= rough; f *= 2.03f; } return s; }

        static readonly float[][] Dots = Spread(46);
        static float[][] Spread(int n) { var r = new Random(12); var d = new float[n][]; for (int i = 0; i < n; i++) { float z = (float)r.NextDouble(); d[i] = new[] { (float)r.NextDouble() * 1.7f - 0.1f, 0.30f + 0.62f * (float)Math.Pow(r.NextDouble(), 0.8), 0.018f + 0.075f * z * z, (float)r.NextDouble(), 0.25f + 0.6f * (float)r.NextDouble() }; } return d; }
        static C Hue(float h) { return h < 0.42f ? new C(1f, 0.62f, 0.24f) : h < 0.62f ? new C(1f, 0.34f, 0.26f) : h < 0.8f ? new C(0.36f, 0.72f, 1f) : h < 0.92f ? new C(0.95f, 0.42f, 0.85f) : new C(0.5f, 1f, 0.75f); }

        public static C At(string id, float u, float v, float a)
        {
            float x = u * a; switch (id)
            {
                case "@aurora":
                {
                    var c = Mix(new C(0x050A1E), new C(0x0E3044), v * 1.25f); c = Add(c, new C(0.8f, 0.9f, 1f) * (Star(x, v, 0.030f, 0.30f) * (1 - v)));
                    for (int i = 0; i < 3; i++)
                    {
                        float line = 0.56f - 0.12f * i + 0.10f * Sin(x * 2.1f + i * 2.4f) + 0.07f * Sin(x * 4.9f + i * 1.3f) + 0.05f * (Cloud(x * 2.4f + i * 9, 1.7f, 3) - 0.5f), d = line - v; if (d < -0.05f) continue;
                        float ray = 0.45f + 0.55f * Cloud(x * 16 + i * 31, v * 0.8f, 3), up = d < 0 ? Exp(-d * d / 0.0006f) : Exp(-d / (0.16f + 0.10f * Noise(x * 3, i * 5f))); c = Add(c, Mix(new C(0.10f, 1f, 0.55f), Mix(new C(0.12f, 0.72f, 0.95f), new C(0.66f, 0.26f, 0.95f), d * 4 - 0.9f), d * 5.2f) * (up * ray * (0.95f - 0.24f * i)));
                    }
                    float r1 = 0.90f - 0.26f * Ridge(x * 1.3f, 3, 0.52f), r2 = 0.99f - 0.20f * Ridge(x * 2.1f, 8, 0.5f); if (v > r1) c = Mix(new C(0x0C2430), new C(0x07141E), (v - r1) * 6); if (v > r2) c = new C(0x030A10); return c;
                }
                case "@mountains":
                {
                    var c = v < 0.42f ? Mix(new C(0x2B2150), new C(0xB4557A), v / 0.42f) : Mix(new C(0xB4557A), new C(0xFFB26B), (v - 0.42f) / 0.22f); float dx = x - a * 0.68f, dy = v - 0.47f, d = (float)Math.Sqrt(dx * dx + dy * dy); c = Add(c, new C(1f, 0.72f, 0.42f) * (0.75f * Exp(-d * 5.5f))); c = Mix(c, new C(0xFFF0CE), 1 - Step(0.050f, 0.056f, d)); c = Mix(c, new C(0xFFC9A0), 0.35f * Step(0.55f, 0.8f, Cloud(x * 2.2f, v * 13, 4)) * (1 - v));
                    for (int i = 0; i < 6; i++) { float t = i / 5f, line = 0.60f + 0.082f * i - (0.27f - 0.028f * i) * (Ridge(x * (0.9f + 0.42f * i) + 0.3f, 2 + i * 1.7f, 0.5f) - 0.30f); if (v < line) continue; var own = Mix(new C(0xC9708A), new C(0x140F2C), (float)Math.Pow(t, 0.72)); c = Mix(own, Mix(own, new C(0xF0A08A), 0.42f * (1 - t)), (v - line) * 5.5f); }
                    return c;
                }
                case "@sea":
                {
                    float hz = 0.56f; var c = Mix(Mix(new C(0x16204C), new C(0x9B3F6C), v / 0.38f), new C(0xFF9A50), (v - 0.30f) / 0.27f); float dx = x - a * 0.5f, dy = v - (hz - 0.055f), d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (v < hz) { float n = Cloud(x * 1.5f + 3, v * 9, 5); c = Mix(c, Mix(new C(0x5C2A5C), new C(0xFF7A58), v / hz), 0.75f * Step(0.50f, 0.74f, n) * (1 - 0.4f * v)); c = Add(c, new C(1f, 0.62f, 0.30f) * (0.85f * Exp(-d * 6))); return Mix(c, new C(0xFFF2CC), (1 - Step(0.066f, 0.073f, d))); }
                    float far = v - hz, wave = Cloud(x * (5 + 3 / (far + 0.09f)), 1.4f / (far + 0.045f) * 2.2f, 3), path = Exp(-dx * dx / (0.0035f + 0.10f * far)); c = Mix(new C(0xC8604E), new C(0x0B1536), (float)Math.Pow(far / (1 - hz), 0.45)); c = Mix(c, c * 0.62f, Step(0.45f, 0.65f, wave)); return Add(c, new C(1f, 0.74f, 0.42f) * (path * Step(0.36f, 0.66f, wave) * (1.0f - 0.6f * far / (1 - hz))));
                }
                case "@nebula":
                {
                    float qx = Cloud(x * 1.7f, v * 1.7f, 4), qy = Cloud(x * 1.7f + 5.2f, v * 1.7f + 1.3f, 4), n = Cloud(x * 1.9f + 2.6f * qx, v * 1.9f + 2.6f * qy, 6), m = Cloud(x * 2.6f + 3 * qy + 8, v * 2.6f + 2 * qx, 5); var c = new C(0x060616); c = Add(c, new C(0.36f, 0.12f, 0.78f) * (1.05f * Step(0.36f, 0.82f, n))); c = Add(c, new C(0.95f, 0.22f, 0.52f) * (0.62f * Step(0.50f, 0.86f, m) * Step(0.30f, 0.62f, n))); c = Add(c, new C(0.10f, 0.55f, 0.95f) * (0.9f * Step(0.50f, 0.78f, qy) * (1 - n))); c = Add(c, new C(1f, 0.72f, 0.45f) * (0.40f * Step(0.60f, 0.86f, n * 0.6f + m * 0.45f)));
                    c = c * (0.45f + 0.75f * Step(0.18f, 0.62f, Cloud(x * 3.3f + 4, v * 3.3f + 7, 5))); return Add(c, new C(0.95f, 0.95f, 1f) * (Star(x, v, 0.026f, 0.34f) + 1.4f * Star(x + 3, v + 7, 0.11f, 0.30f)));
                }
                case "@silk":
                {
                    var c = Mix(new C(0x070B22), new C(0x1A0B30), u * 0.7f + v * 0.5f); for (int i = 0; i < 7; i++)
                    {
                        float line = 0.18f + 0.105f * i + 0.15f * Sin(x * 1.55f + i * 0.42f + 0.6f) + 0.055f * Sin(x * 3.4f - i * 0.75f), wide = 0.13f + 0.05f * Sin(x * 1.1f + i), d = (v - line) / wide; if (d < -0.15f || d > 1.2f) continue;
                        float fold = d < 0 ? Exp(-d * d * 260) : Exp(-d * 2.5f) * (1 - Step(0.9f, 1.2f, d)), edge = Exp(-d * d * 900); c = Mix(c, c * 0.72f, 0.5f * fold); c = Add(c, Mix(Mix(new C(0x18C8D8), new C(0x5A58F0), i / 3f), new C(0xF0488C), (i - 3) / 3f) * (0.52f * fold)); c = Add(c, new C(0.85f, 0.9f, 1f) * (0.42f * edge));
                    }
                    return c;
                }
                case "@lights":
                {
                    var c = Mix(new C(0x070A18), new C(0x241426), v); c = Add(c, new C(0.55f, 0.26f, 0.12f) * (0.5f * Exp(-(v - 0.72f) * (v - 0.72f) * 14))); foreach (var o in Dots) { float dx = x - o[0] * a / 1.5f, dy = v - o[1], d = (float)Math.Sqrt(dx * dx + dy * dy) / o[2]; if (d > 1.12f) continue; float disk = 1 - Step(0.90f, 1.08f, d); c = Add(c, Hue(o[3]) * (o[4] * disk * (0.52f + 0.48f * Step(0.55f, 0.97f, d)))); }
                    return c;
                }
                case "@city":
                {
                    var c = Mix(Mix(new C(0x080B22), new C(0x2A2458), v / 0.55f), new C(0xC05A78), (v - 0.42f) / 0.45f); float mx = x - a * 0.78f, my = v - 0.20f, md = (float)Math.Sqrt(mx * mx + my * my); c = Add(c, new C(0.8f, 0.85f, 1f) * (0.30f * Exp(-md * 7))); c = Mix(c, new C(0xEDEAF6), 1 - Step(0.058f, 0.063f, md)); c = Add(c, new C(0.85f, 0.9f, 1f) * (Star(x, v, 0.040f, 0.22f) * (1 - Step(0.2f, 0.6f, v))));
                    for (int i = 0; i < 3; i++)
                    {
                        float wide = 0.090f + 0.012f * i, g = x / wide + i * 5.3f; int n = (int)Math.Floor(g); float inX = g - n, h = 0.30f + 0.34f * Hash(n + i * 97, 5) - 0.055f * (2 - i) + (Hash(n, i + 60) > 0.72f ? 0.07f : 0), top = 1 - h * (0.98f - 0.14f * i) - 0.06f * (2 - i); if (inX < 0.05f || inX > 0.97f) top += 0.10f; if (v < top) { if (Hash(n + 5, i + 3) > 0.7f && Math.Abs(inX - 0.5f) < 0.02f && v > top - 0.05f) c = Mix(c, new C(0x10122A), 0.9f); continue; }
                        c = Mix(Mix(new C(0x4A3566), new C(0x1A1836), i / 1.4f), new C(0x090B1C), i - 1f); float wx = inX * 7, wy = (v - top) / 0.021f; int px = (int)Math.Floor(wx), py = (int)Math.Floor(wy); float fx = wx - px, fy = wy - py; if (py > 0 && px > 0 && px < 6 && fx > 0.24f && fx < 0.80f && fy > 0.26f && fy < 0.76f && Hash(n * 31 + px + i * 7, py + n) > 0.60f) c = Mix(c, Hash(px + n, py) > 0.2f ? new C(0xFFCB7A) : new C(0x9CC8FF), 0.35f + 0.27f * i);
                    }
                    return c;
                }
                default:
                {
                    var c = Mix(new C(0xB9CFCB), new C(0x7FA3A4), v); c = Mix(c, new C(0xF0EBD4), 0.75f * Exp(-((x - a * 0.36f) * (x - a * 0.36f) + (v - 0.22f) * (v - 0.22f)) * 7)); for (int i = 0; i < 6; i++)
                    {
                        float t = i / 5f, wide = 0.030f + 0.017f * i, ground = 0.40f + 0.125f * i - 0.13f * (Ridge(x * (0.7f + 0.2f * i), 4 + i * 2.3f, 0.42f) - 0.35f), best = 9; float g = x / wide + i * 3.7f; for (int k = -1; k <= 1; k++) { int n = (int)Math.Floor(g) + k; float mid = n + 0.5f + 0.5f * (Hash(n, i + 20) - 0.5f), high = wide * (1.8f + 2.3f * Hash(n + 7, i)), off = Math.Abs(g - mid) * wide, layer = off * 3.9f, jag = 0.16f * wide * Sin(off / wide * 34 + n); best = Math.Min(best, ground - high + layer + jag); }
                        float line = Math.Min(best, ground); if (v < line) continue; var own = Mix(new C(0x8FB0AE), new C(0x0A1E20), (float)Math.Pow(t, 0.8)); c = Mix(own, new C(0xA9C4C0), Math.Min(0.75f, (v - line) * (3.2f - 2.6f * t)) * (1 - t * 0.85f));
                    }
                    return c;
                }
            }
        }
        // Two looks per point and direction keep edges smooth on small screens. A fine grain hides steps in slow gradients.
        public static Bitmap Paint(string id, int w, int h)
        {
            int fine = w * h < 400000 ? 2 : 1; float a = w / (float)h; if (a < 1) a = Math.Max(a, 0.5f); var o = new int[w * h]; Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++) { float r = 0, g = 0, b = 0; for (int k = 0; k < fine * fine; k++) { var c = At(id, (x + (k % fine + 0.5f) / fine) / w, (y + (k / fine + 0.5f) / fine) / h, a); r += c.R; g += c.G; b += c.B; } float q = 255f / (fine * fine), n = Hash(x, y); o[y * w + x] = 255 << 24 | Byte(r * q + n) << 16 | Byte(g * q + n) << 8 | Byte(b * q + n); }
            }); return From(o, w, h);
        }
        public static int Byte(float v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)v; }
        public static Bitmap From(int[] o, int w, int h) { var m = new Bitmap(w, h, PixelFormat.Format32bppRgb); var l = m.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < h; y++) Marshal.Copy(o, y * w, l.Scan0 + y * l.Stride, w); } finally { m.UnlockBits(l); } return m; }
        public static int[] Take(Bitmap b) { var o = new int[b.Width * b.Height]; var l = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < b.Height; y++) Marshal.Copy(l.Scan0 + y * l.Stride, o, y * b.Width, b.Width); } finally { b.UnlockBits(l); } return o; }
    }

    public static class Pictures
    {
        public static string Home; static string Folder { get { return Home == null ? null : Path.Combine(Home, "backgrounds"); } }
        static readonly object gate = new object(); static readonly Dictionary<string, Bitmap> made = new Dictionary<string, Bitmap>(); static readonly List<string> order = new List<string>(); static readonly string[] Kinds = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
        public static bool Known(string id) { return id == "" || Array.IndexOf(Scenes.Ids, id) >= 0 || id.Length > 4 && id[0] != '@' && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Array.IndexOf(Kinds, Path.GetExtension(id).ToLowerInvariant()) >= 0; }
        // The owner's pictures: every picture file in the folder "backgrounds", whether it was added in the settings or simply put there.
        public static string[] Own()
        {
            try { if (Folder == null || !Directory.Exists(Folder)) return new string[0]; var l = new List<string>(); foreach (string f in Directory.GetFiles(Folder)) { string n = Path.GetFileName(f); if (n.Length <= 60 && n[0] != '@' && Known(n)) l.Add(n); } l.Sort(StringComparer.CurrentCultureIgnoreCase); return l.ToArray(); } catch (Exception) { return new string[0]; }
        }
        public static string Title(string id) { int i = Array.IndexOf(Scenes.Ids, id); return i >= 0 ? Scenes.Titles[i] : Path.GetFileNameWithoutExtension(id); }

        // A copy in a sensible size, turned the way the camera was held. Only the picture itself is copied, not the place and time a phone writes into it. Null: this file is no picture.
        public static string Import(string file)
        {
            try
            {
                if (new FileInfo(file).Length > 200L << 20) return null; using (var s = File.OpenRead(file)) using (var i = Image.FromStream(s, false, false))
                {
                    if ((long)i.Width * i.Height > 200000000L || i.Width < 8 || i.Height < 8) return null; Right(i); double k = Math.Min(1, 2560.0 / Math.Max(i.Width, i.Height)); int w = Math.Max(1, (int)(i.Width * k)), h = Math.Max(1, (int)(i.Height * k));
                    using (var b = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(b)) { g.Clear(Color.Black); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; using (var edge = new ImageAttributes()) { edge.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(i, new Rectangle(0, 0, w, h), 0, 0, i.Width, i.Height, GraphicsUnit.Pixel, edge); } }
                        string name = ""; foreach (char c in Path.GetFileNameWithoutExtension(file)) if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0 && !char.IsControl(c) && c != '@') name += c; name = name.Trim(' ', '.'); if (name.Length > 40) name = name.Substring(0, 40).Trim(); if (name == "") name = "My picture"; Directory.CreateDirectory(Folder); byte[] data; using (var m = new MemoryStream()) { ImageCodecInfo jpg = null; foreach (var c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == ImageFormat.Jpeg.Guid) jpg = c; using (var p = new EncoderParameters(1)) { p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L); b.Save(m, jpg, p); } data = m.ToArray(); }
                        for (int n = 1; ; n++) { string to = n == 1 ? name + ".jpg" : name + " " + n + ".jpg", path = Path.Combine(Folder, to); if (File.Exists(path)) { if (Same(path, data)) return to; continue; } File.WriteAllBytes(path + ".part", data); File.Move(path + ".part", path); return to; }
                    }
                }
            }
            catch (Exception) { return null; }
        }
        static bool Same(string path, byte[] data) { try { if (new FileInfo(path).Length != data.Length) return false; using (var h = SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(File.ReadAllBytes(path))) == Convert.ToBase64String(h.ComputeHash(data)); } catch (Exception) { return false; } }
        public static bool Remove(string id) { try { if (Folder == null || id == "" || id[0] == '@' || !Known(id)) return false; File.Delete(Path.Combine(Folder, id)); lock (gate) { foreach (string k in order.ToArray()) if (k.StartsWith(id + "|")) { order.Remove(k); made.Remove(k); } } return true; } catch (Exception) { return false; } }
        static void Right(Image i) { try { if (Array.IndexOf(i.PropertyIdList, 0x112) < 0) return; int o = i.GetPropertyItem(0x112).Value[0]; var t = o == 2 ? RotateFlipType.RotateNoneFlipX : o == 3 ? RotateFlipType.Rotate180FlipNone : o == 4 ? RotateFlipType.Rotate180FlipX : o == 5 ? RotateFlipType.Rotate90FlipX : o == 6 ? RotateFlipType.Rotate90FlipNone : o == 7 ? RotateFlipType.Rotate270FlipX : o == 8 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone; if (t != RotateFlipType.RotateNoneFlipNone) i.RotateFlip(t); } catch (Exception) { } }

        // The picture in exactly this size, filled to every edge from its middle. The points are a copy for the caller. Null: there is none, or its file is gone or damaged, and the plain color is shown.
        public static int[] Get(string id, int w, int h)
        {
            if (id == "" || w < 1 || h < 1) return null; string key = id + "|" + w + "x" + h; Bitmap b; lock (gate)
            {
                if (!made.TryGetValue(key, out b))
                {
                    try { b = id[0] == '@' ? Scenes.Paint(id, w, h) : Filled(Path.Combine(Folder, id), w, h); } catch (Exception) { b = null; } if (b == null) return null;
                    made[key] = b; order.Add(key); long all = 0; for (int i = order.Count - 1; i >= 0; i--) { var q = made[order[i]]; all += (long)q.Width * q.Height; if (all > 12000000 && i < order.Count - 1) { q.Dispose(); made.Remove(order[i]); order.RemoveAt(i); } }
                }
                return Scenes.Take(b);
            }
        }
        static Bitmap Filled(string file, int w, int h)
        {
            if (!File.Exists(file)) return null; using (var s = new MemoryStream(File.ReadAllBytes(file))) using (var i = Image.FromStream(s, false, false))
            {
                Right(i); double k = Math.Max(w / (double)i.Width, h / (double)i.Height), cw = w / k, ch = h / k; var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.Black); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; using (var edge = new ImageAttributes()) { edge.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(i, new Rectangle(0, 0, w, h), (float)((i.Width - cw) / 2), (float)((i.Height - ch) / 2), (float)cw, (float)ch, GraphicsUnit.Pixel, edge); } } return b;
            }
        }
    }
}
