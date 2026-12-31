// The fire. A gas simulation (Burner.cs) is run once and saved as a seamless loop of heat pictures ("fire.loop").
// Playing it back is only a table lookup, so it costs almost nothing during a game.
using System;
using System.IO;
using System.Threading.Tasks;

namespace PanelApp
{
    public sealed class FireLoop
    {
        public const int W = Face.W, H = Face.H, Magic = 0x34524946;
        public int Frames; public double Fps; byte[][] data;

        // Glowing soot as a camera records it: red fills up first, then green, and blue only in the brightest cores.
        // A stored value v stands for the light Full * (v / 255) squared.
        // The colours follow Codex's measurements of real fire footage, kept slightly more orange.
        static readonly double[][] Real = { new double[] { 0, 0, 0 }, new double[] { 34, 7, 0 }, new double[] { 128, 50, 7 }, new double[] { 200, 98, 19 }, new double[] { 243, 152, 44 }, new double[] { 255, 208, 100 }, new double[] { 255, 237, 173 } };
        public const double Full = 3.2;
        static ushort[] Colour = Table(Real, 1, 0, 0, 0);
        // The colour behind the flames, and other flame colours, picked in the remote. Without a palette it is the real one above. (Claude, for the owner's wish of 28 December.)
        public static ushort Ground, GlassGround;
        public static void Paint(double[][] palette, double light, int r, int g, int b) { Paint(palette, light, r, g, b, 0, 0, 0); }
        // The last three: the color of the boxes, because some flames are seen through them.
        public static void Paint(double[][] palette, double light, int r, int g, int b, int br, int bg, int bb)
        {
            Colour = Table(palette ?? Real, light, r, g, b); Ground = Colour[0]; LevelOf = Levels(Colour); Glass = Table(palette ?? Real, light, br, bg, bb); GlassGround = Glass[0]; GlassLevelOf = Levels(Glass);
        }
        static ushort[] Glass = Table(Real, 1, 0, 0, 0);
        // The color for this much heat (0 to 255). Weak: how much of it is left, 256 is all.
        public static ushort Shade(int heat, int x, int y, int weak, bool glass) { return (glass ? Glass : Colour)[(heat * weak >> 8 << 4) | ((y & 3) << 2) | (x & 3)]; }
        static ushort[] Table(double[][] Real, double light, int br, int bg, int bb)
        {
            ushort ground = Face.Rgb565(br << 16 | bg << 8 | bb);      // cut off like everywhere else: rounded, a dark box was black above the flames and brown behind them (seen by the owner on 30 December 2026)
            // 16 slightly different versions of each colour hide the steps of the panel's 65,536 colours.
            int[] bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }; var t = new ushort[256 * 16]; for (int i = 0; i < t.Length; i++) t[i] = ground;
            for (int v = 14; v < 256; v++)
            {
                double p = (1 - Math.Exp(-1.15 * Full * v / 255.0 * v / 255.0)) / (1 - Math.Exp(-1.15 * Full)) * (Real.Length - 1); if (p < 1) p = Math.Max(0, (p - 0.45) / 0.55);   // faint haze is left out, like in real footage
                int i = Math.Min(Real.Length - 2, (int)p); double f = p - i;
                double r = Real[i][0] * (1 - f) + Real[i + 1][0] * f, g = Real[i][1] * (1 - f) + Real[i + 1][1] * f, b = Real[i][2] * (1 - f) + Real[i + 1][2] * f; r *= light; g *= light; b *= light;
                if (ground != 0) { if (r + g + b <= 0) continue; r = 255 - (255 - r) * (255 - br) / 255; g = 255 - (255 - g) * (255 - bg) / 255; b = 255 - (255 - b) * (255 - bb) / 255; }      // flames add their light to the background
                for (int d = 0; d < 16; d++)
                {
                    double o = (bayer[d] + 0.5) / 16;
                    t[v * 16 + d] = (ushort)((Math.Min(31, (int)(r * 31 / 255 + o)) << 11) | (Math.Min(63, (int)(g * 63 / 255 + o)) << 5) | Math.Min(31, (int)(b * 31 / 255 + (b < 1 ? 0 : o))));
                }
            }
            return t;
        }

        // The same colors in full depth for a monitor: 1024 steps of heat, each the light it adds.
        public static int[] Smooth(double[][] palette, double light)
        {
            var Real = palette ?? FireLoop.Real; var t = new int[1024]; for (int n = 56; n < 1024; n++)
            {
                double v = n / 4.0, p = (1 - Math.Exp(-1.15 * Full * v / 255.0 * v / 255.0)) / (1 - Math.Exp(-1.15 * Full)) * (Real.Length - 1); if (p < 1) p = Math.Max(0, (p - 0.45) / 0.55); int i = Math.Min(Real.Length - 2, (int)p); double f = p - i; Func<int, int> c = k => (int)Math.Min(255, (Real[i][k] * (1 - f) + Real[i + 1][k] * f) * light + 0.5); t[n] = c(0) << 16 | c(1) << 8 | c(2);
            }
            return t;
        }

        // How bright a fire colour is, 0 to 156, and the fire colour for a brightness. So a blend of two flames always stays a fire colour.
        public static int Bright(int c) { return 2 * (c >> 11) + ((c >> 5) & 63) + (c & 31); }
        static byte[] LevelOf = Levels(Colour), GlassLevelOf = Levels(Glass);
        static byte[] Levels(ushort[] Colour) { var l = new byte[157]; int v = 0; for (int b = 0; b < l.Length; b++) { while (v < 255 && Bright(Colour[v * 16 + 5]) < b) v++; l[b] = (byte)v; } return l; }
        public static ushort OfBright(double b, int x, int y, bool glass) { ushort ground = glass ? GlassGround : Ground; return b < Bright(ground) + 1 ? ground : (glass ? Glass : Colour)[((glass ? GlassLevelOf : LevelOf)[b > 156 ? 156 : (int)(b + 0.5)] << 4) | ((y & 3) << 2) | (x & 3)]; }

        public static FireLoop Load(string file)
        {
            if (!File.Exists(file)) return null;
            try
            {
                using (var r = new BinaryReader(File.OpenRead(file)))
                {
                    if (r.ReadInt32() != Magic || r.ReadInt32() != W || r.ReadInt32() != H) return null;
                    var f = new FireLoop { Frames = r.ReadInt32(), Fps = r.ReadDouble() };
                    if (f.Frames < 1 || f.Frames > 600 || !(f.Fps > 0 && f.Fps <= 60)) return null;
                    f.data = new byte[f.Frames][];
                    for (int i = 0; i < f.Frames; i++) { f.data[i] = r.ReadBytes(W * H); if (f.data[i].Length != W * H) return null; }
                    f.Grow(); return f;
                }
            }
            catch (IOException) { return null; }
        }

        // The boxes reach down to the edge, so the flames are drawn larger to stand well above it. Done once after loading, with soft steps in between, so playing costs nothing extra.
        public static double Wider = 1.3, Taller = 1.75;
        // The glowing ground the flames grow out of, made in the lowest rows at load time only. Second version, 30 December 2026: the first one was dark charcoal,
        // and the owner saw a black strip. Now nothing here is black by itself: where a bright band stood still it becomes the deep orange of the flame roots,
        // bent into small uneven embers that slowly breathe, each patch in its own time. Measured by Codex in real footage: the ground has about three quarters of the light of the roots.
        const int Low = 32;
        void CoalBed()
        {
            Func<int, int, int, double> noise = (x, y, salt) => { unchecked { uint n = (uint)(x * 73856093 ^ y * 19349663 ^ salt * 83492791); n ^= n >> 16; n *= 0x7feb352du; n ^= n >> 15; n *= 0x846ca68bu; n ^= n >> 16; return (n & 65535) / 65535.0; } };
            Func<double, double, int, double> field = (x, y, salt) => { int i = (int)Math.Floor(x), j = (int)Math.Floor(y); double u = x - i, v = y - j; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); return (1 - v) * ((1 - u) * noise(i, j, salt) + u * noise(i + 1, j, salt)) + v * ((1 - u) * noise(i, j + 1, salt) + u * noise(i + 1, j + 1, salt)); };
            Func<double, double> soft = v => { v = Math.Max(0, Math.Min(1, v)); return v * v * (3 - 2 * v); };
            var few = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 3) }; int count = Low * W, start = W * H - count; var mix = new int[count]; var bend = new int[count];
            for (int k = 0; k < count; k++) { int x = k % W, y = Low - 1 - k / W; mix[k] = (int)(256 * soft((23 - y) / 14.0)); bend[k] = (int)Math.Round(BendA * (field(x / 9.0, y / 5.0, 31) - 0.5) + BendB * (field(x / 4.0, y / 3.0, 32) - 0.5)); }
            Parallel.For(0, Frames, few, n =>
            {
                var o = data[n]; var was = new byte[count]; Buffer.BlockCopy(o, start, was, 0, count);
                for (int k = 0; k < count; k++) { if (mix[k] == 0) continue; int row = k / W * W, c = k - row + bend[k], sum = 0; for (int d = -3; d <= 3; d++) sum += was[row + Math.Max(0, Math.Min(W - 1, c + d))] * (4 - Math.Abs(d)); o[start + k] = (byte)((was[k] * (256 - mix[k]) + (sum >> 4) * mix[k]) >> 8); }
            });
            var floor = new byte[count]; Buffer.BlockCopy(data[0], start, floor, 0, count); for (int n = 1; n < Frames; n++) { var o = data[n]; for (int k = 0; k < count; k++) if (o[start + k] < floor[k]) floor[k] = o[start + k]; }
            // Smooth travelling waves, whole cycles per loop. Two speeds avoid a shared pulse.
            var wave = new int[Frames * 2]; for (int i = 0; i < wave.Length; i++) wave[i] = (int)Math.Round(127 * Math.Sin(2 * Math.PI * i / Frames)); var loss = new int[count]; var depth = new int[count]; var p = new int[count]; var q = new int[count];
            for (int k = 0; k < count; k++)
            {
                int x = k % W, y = Low - 1 - k / W; double px = x + 5 * (field(x / 6.0, y / 4.0, 11) - 0.5), py = y + 3 * (field(x / 5.0, y / 3.0, 13) - 0.5), low = soft((28 - y) / 17.0), rest = Math.Min((double)floor[k], Keep);
                double patch = soft((0.46 * field(px / 13, py / 6, 9) + 0.34 * field(px / 5.5, py / 3.6, 5) + 0.20 * field(px / 2.7, py / 2.2, 7) - 0.28) / 0.40);
                loss[k] = (int)Math.Round(low * ((floor[k] - rest) * Hard + rest * Dim * (1 - patch))); depth[k] = (int)Math.Round(low * (0.13 + 0.12 * patch) * rest);
                double a = px / 44 - py / 66 + 0.52 * field(px / 27, py / 14, 22), b = -px / 73 - py / 38 + 0.40 * field(px / 15, py / 12, 23); p[k] = Math.Min(Frames - 1, (int)((a - Math.Floor(a)) * Frames)); q[k] = Math.Min(Frames - 1, (int)((b - Math.Floor(b)) * Frames));
            }
            Parallel.For(0, Frames, few, n =>
            {
                var o = data[n]; int u = n * 3 % Frames, v = n * 5 % Frames; for (int k = 0; k < count; k++) if (loss[k] + depth[k] > 0) o[start + k] = (byte)Math.Max(0, Math.Min(255, o[start + k] - Math.Max(0, loss[k] - ((depth[k] * (wave[u + p[k]] + wave[v + q[k]]) + 128) >> 8))));
            });
        }
        const double BendA = 10, BendB = 5, Keep = 116, Hard = 0.85, Dim = 0.34;
        void Grow()
        {
            if (Wider == 1 && Taller == 1) return; var xs = new int[W]; for (int x = 0; x < W; x++) xs[x] = (int)Math.Round((W / 2.0 + (x + 0.5 - W / 2.0) / Wider - 0.5) * 256);
            Parallel.For(0, Frames, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 3) }, n =>
            {
                var a = data[n]; var o = new byte[W * H];
                for (int y = 0; y < H; y++) { int p = Math.Max(0, (int)Math.Round((H - (H - y - 0.5) / Taller - 0.5) * 256)), j = Math.Min(H - 1, p >> 8), j2 = Math.Min(H - 1, j + 1), v = p & 255; for (int x = 0; x < W; x++) { int q = xs[x], i = q >> 8, u = q & 255; o[y * W + x] = (byte)(((a[j * W + i] * (256 - u) + a[j * W + i + 1] * u) * (256 - v) + (a[j2 * W + i] * (256 - u) + a[j2 * W + i + 1] * u) * v + 32768) >> 16); } }
                data[n] = o;
            });
            CoalBed();
        }

        public int One(double seconds, int x, int y)
        {
            double p = seconds * Fps; long n = (long)p; int k = (int)((p - n) * 256), i = y * W + x;
            // A touch of real motion blur, like a camera shutter: the moment before and after count a quarter each (Codex).
            int a = data[(int)((n + Frames - 1) % Frames)][i], b = data[(int)(n % Frames)][i], c = data[(int)((n + 1) % Frames)][i], d = data[(int)((n + 2) % Frames)][i];
            int v0 = (a * (256 - k) + b * k) >> 8, v1 = (b * (256 - k) + c * k) >> 8, v2 = (c * (256 - k) + d * k) >> 8;
            return (int)Math.Sqrt((v0 * v0 + 2 * v1 * v1 + v2 * v2) / 4.0);
        }

        // Fills picture (480x320) with the heat of the fire at this moment, 0 to 255, blended between the two nearest stored pictures.
        public void At(double seconds, ushort[] picture)
        {
            double p = seconds * Fps; long n = (long)p; int k = (int)((p - n) * 256), q = 256 - k; var a = data[(int)(n % Frames)]; var b = data[(int)((n + 1) % Frames)];
            for (int i = 0; i < W * H; i++) picture[i] = (ushort)((a[i] * q + b[i] * k) >> 8);
        }
    }

    public static class FireBaker
    {
        // Moment in the loop, shift, direction, size, brightness, softness, depth below the edge.
        public static float Air = 22, Burn = 0.46f, Size = 1f, Flick = 0.5f;   // updraft and burn-out, chosen by comparing pictures
        static readonly float[][] Sheets = { new float[] { 0f, 16, 1, 1f, 2.0f, 0, 6 }, new float[] { 0.37f, 900, -1, 1.25f, 1.0f, 0.8f, 10 }, new float[] { 0.68f, 400, 1, 1.8f, 0.4f, 1.2f, 13 } };
        const int W = Face.W, H = Face.H, SW = 1024, SH = 256;
        static readonly ParallelOptions Few = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 3) };

        static float[] Blur(float[] a, int r)
        {
            var b = new float[a.Length]; float k = 1f / (2 * r + 1);
            for (int pass = 0; pass < 2; pass++)
            {
                var c = new float[a.Length]; var s0 = a;
                Parallel.For(0, H, Few, y => { float s = 0; for (int i = -r; i <= r; i++) s += s0[y * W + Math.Max(0, i)]; for (int x = 0; x < W; x++) { b[y * W + x] = s * k; s += s0[y * W + Math.Min(W - 1, x + r + 1)] - s0[y * W + Math.Max(0, x - r)]; } });
                Parallel.For(0, W, Few, x => { float s = 0; for (int i = -r; i <= r; i++) s += b[Math.Max(0, i) * W + x]; for (int y = 0; y < H; y++) { c[y * W + x] = s * k; s += b[Math.Min(H - 1, y + r + 1) * W + x] - b[Math.Max(0, y - r) * W + x]; } });
                a = c;
            }
            return a;
        }

        static float Pick(float[] q, float x, float y)
        {
            x -= SW * (float)Math.Floor(x / SW); y = y < 0 ? 0 : y > SH - 1.001f ? SH - 1.001f : y; int i = (int)x % SW, i2 = (i + 1) % SW, j = (int)y * SW; float fx = x - (int)x, fy = y - (int)y;
            return (q[j + i] * (1 - fx) + q[j + i2] * fx) * (1 - fy) + (q[j + SW + i] * (1 - fx) + q[j + SW + i2] * fx) * fy;
        }

        // speed is how many simulated seconds pass per second on the panel. Slow motion keeps each step small, so movement looks fluid.
        public static void Bake(string file, int frames, double fps, double speed, double amount, double stretch, int seed, Action<string> say)
        {
            int fade = frames / 6; var sim = new Burner(SW, SH, seed) { Fuel = (float)amount, Flicker = Flick, Swirl = 3f + 2.5f * Flick, Jitter = 150 + 85 * Flick, Rise = 420, Expand = 4.5f, Lift = Air, Cool = Burn }; float dt = (float)(speed / fps); int sub = Math.Max(1, (int)Math.Ceiling(dt / 0.0135)); dt /= sub;
            for (int i = 0; i < 320; i++) sim.Step(1 / 70f);
            var all = new float[frames + fade][];
            for (int f = 0; f < all.Length; f++) { for (int s = 0; s < sub; s++) sim.Step(dt); all[f] = (float[])sim.Heat.Clone(); if (f % 90 == 89) say("Simulated " + (f + 1) + " of " + all.Length); }
            // The end is laid over the beginning at full strength, then fades, so the loop has no jump and no dip.
            for (int f = 0; f < fade; f++)
            {
                float k = (f + 0.5f) / fade, old = Math.Min(1, 2 * (1 - k)), young = Math.Min(1, 2 * k); var a = all[f]; var b = all[frames + f];
                for (int i = 0; i < a.Length; i++) a[i] = Math.Max(a[i] * young, b[i] * old);
            }
            var rnd = new Random(5); const int embers = 40; var e = new double[embers, 7];
            for (int i = 0; i < embers; i++) { e[i, 0] = rnd.NextDouble() * W; e[i, 1] = rnd.NextDouble(); e[i, 2] = 2 + rnd.Next(3); e[i, 3] = 8 + 20 * rnd.NextDouble(); e[i, 4] = rnd.NextDouble() * 6.283; e[i, 5] = 0.55 + 0.5 * rnd.NextDouble(); e[i, 6] = 0.35 + 0.65 * rnd.NextDouble(); }
            string tmp = file + ".tmp";
            using (var o = new BinaryWriter(File.Create(tmp)))
            {
                o.Write(FireLoop.Magic); o.Write(W); o.Write(H); o.Write(frames); o.Write(fps); var line = new byte[W * H];
                for (int f = 0; f < frames; f++)
                {
                    // Real flames are thick and glow all the way through, so several sheets of fire at different depths add up their light.
                    var heat = new float[W * H]; double phase = (double)f / frames;
                    Parallel.For(0, H, Few, y => {
                        float up = H - 1 - y;
                        for (int x = 0; x < W; x++)
                        {
                            float light = 0;
                            for (int n = 0; n < Sheets.Length; n++)
                            {
                                var c = Sheets[n]; var q = all[(f + (int)(c[0] * frames)) % frames]; float size = c[3] * Size, sx = c[1] + c[2] * x / size, sy = SH - 9 - c[6] - up / (size * (float)stretch);
                                float h = Pick(q, sx, sy); if (c[5] > 0) h = 0.4f * h + 0.15f * (Pick(q, sx - c[5], sy) + Pick(q, sx + c[5], sy) + Pick(q, sx, sy - c[5]) + Pick(q, sx, sy + c[5]));
                                light += c[4] * h * h * (0.35f + 0.9f * h);
                            }
                            heat[y * W + x] = light;
                        }
                    });
                    var halo = Blur(heat, 22); for (int i = 0; i < heat.Length; i++) heat[i] = (float)Math.Sqrt(Math.Min(1, (heat[i] + 0.05f * halo[i]) / FireLoop.Full));
                    for (int k = 0; k < embers; k++)
                    {
                        double life = (e[k, 1] + phase * e[k, 2]) % 1, reach = 90 + 240 * e[k, 6], y = H + 4 - life * reach, x = e[k, 0] + e[k, 3] * Math.Sin(life * 7 + e[k, 4]) + 7 * Math.Sin(life * 19 + e[k, 4]);
                        double power = Math.Min(1, life * 8) * Math.Min(1, (1 - life) * 2.5) * e[k, 5];
                        for (int j = -4; j <= 4; j++) for (int i = -4; i <= 4; i++)
                            {
                                int px = (int)Math.Round(x) + i, py = (int)Math.Round(y) + j; if (px < 0 || py < 0 || px >= W || py >= H) continue;
                                double dy = py - y, dx = px - x, a = power * (Math.Exp(-(dx * dx * 1.3 + dy * dy * 0.6)) + 0.12 * Math.Exp(-(dx * dx + dy * dy) / 7)); int c = py * W + px; heat[c] = (float)Math.Max(heat[c], Math.Min(0.95, heat[c] * 0.5 + a));
                            }
                    }
                    for (int i = 0; i < heat.Length; i++) line[i] = (byte)(255 * Math.Max(0, Math.Min(1, heat[i])) + 0.5f);
                    o.Write(line);
                }
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file); say("Saved " + frames + " fire pictures");
        }
    }
}
