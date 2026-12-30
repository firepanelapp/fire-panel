// A small combustion simulation: hot gas rises, swirls and burns out. Runs once, offline.
using System;
using System.Threading.Tasks;

namespace PanelApp
{
    public sealed class Burner
    {
        public readonly int W, H; float[] u, v, t, a, b, u2, v2; readonly float[] div, curl; readonly float[][] P, R; readonly int levels;
        readonly double[] ph = new double[64]; public double Time;
        public float Flicker = 0; // local, out-of-step changes in fuel, so necks thin and tips break off (Codex)
        public float Lift = 0;   // air drawn in from below, which pulls flames into points
        public float Rise = 390, Cool = 0.30f, Swirl = 7f, Jitter = 260, Expand = 3.6f, Fuel = 0.70f, Vary = 0.32f;
        readonly ParallelOptions po = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 3) };

        public Burner(int w, int h, int seed)
        {
            W = w; H = h; int n = w * h; var r = new Random(seed); for (int i = 0; i < ph.Length; i++) ph[i] = r.NextDouble() * 6.2831853;
            u = new float[n]; v = new float[n + w]; u2 = new float[n]; v2 = new float[n + w]; t = new float[n]; a = new float[n]; b = new float[n]; div = new float[n]; curl = new float[n];
            Array.Clear(v, 0, v.Length); int l = 1; while ((w >> l) >= 6 && (h >> l) >= 6 && ((w >> (l - 1)) & 1) == 0 && ((h >> (l - 1)) & 1) == 0) l++;
            levels = l; P = new float[l][]; R = new float[l][]; for (int i = 0; i < l; i++) { P[i] = new float[(w >> i) * (h >> i)]; R[i] = new float[(w >> i) * (h >> i)]; }
        }
        public float[] Heat { get { return t; } }

        void Rows(int from, int to, Action<int> f) { if (to - from < 48) for (int y = from; y < to; y++) f(y); else Parallel.For(from, to, po, f); }

        // x wraps around, y is clamped.
        float Get(float[] q, float x, float y, int h)
        {
            y = y < 0 ? 0 : y > h - 1.001f ? h - 1.001f : y; int j = (int)y; float fy = y - j; float fl = (float)Math.Floor(x); float fx = x - fl;
            int i = (int)fl % W; if (i < 0) i += W; int i2 = i + 1 == W ? 0 : i + 1; int k = j * W;
            return (q[k + i] * (1 - fx) + q[k + i2] * fx) * (1 - fy) + (q[k + W + i] * (1 - fx) + q[k + W + i2] * fx) * fy;
        }
        // Velocity at a point given in cell-centre coordinates. u sits on left faces, v on top faces.
        void Vel(float x, float y, out float vx, out float vy) { vx = Get(u, x + 0.5f, y, H); vy = Get(v, x, y + 0.5f, H + 1); }


        public void Step(float dt)
        {
            Time += dt; double T = Time, wx = 6.2831853 / W;
            // Fuel: separate burners that wander, swell and fade, so tongues have dark space between them.
            for (int x = 0; x < W; x++)
            {
                double q = 0; for (int k = 0; k < 7; k++) q += Math.Sin(wx * x * (k * 3 + 8) + ph[k] + Math.Sin(T * (0.5 + 0.17 * k) + ph[k + 8]) * 2.2) * (0.8 + 0.5 * Math.Sin(T * (0.9 + 0.31 * k) + ph[k + 16])) / (1 + 0.18 * k);
                double fine = 0; for (int k = 0; k < 5; k++) fine += Math.Sin(wx * x * (17 + 9 * k) + ph[k + 24] + T * (k % 2 == 0 ? 3.1 + k : -2.6 - k));
                double at = wx * x, pulse = 0.47 * Math.Sin(7.3 * T + ph[48] + 1.5 * Math.Sin(at * 10 + ph[49]) + at * 6) + 0.35 * Math.Cos(10.7 * T + at * 17 + ph[50] + 0.9 * Math.Cos(T * 4.5 - at * 9)) + 0.18 * Math.Sin(17.5 * T + at * 28 + ph[51]);
                double pocket = Math.Sin(8.3 * T - at * 9 + ph[53]) * Math.Sin(9.9 * T + at * 13 + ph[54]);
                float f = (float)Math.Max(0, Math.Min(1, Fuel + (Vary - 0.065 * Flicker) * q + 0.08 * fine + Flicker * (0.24 * pulse + 0.15 * pocket)));
                for (int y = H - 7; y < H; y++) { int c = y * W + x; if (f > t[c]) t[c] = f; else t[c] = t[c] * 0.8f + f * 0.2f; }
                for (int y = H - 5; y <= H; y++) v[y * W + x] = -34 * f - Lift;
            }
            Rows(1, H, y => {
                int c = y * W; for (int x = 0; x < W; x++, c++) v[c] -= dt * Rise * 0.5f * (t[c] + t[c - W]);
            });
            // Swirl: puts back the small eddies that a grid smooths away.
            Rows(1, H - 1, y => { for (int x = 0; x < W; x++) { int c = y * W + x, l = y * W + (x == 0 ? W - 1 : x - 1); curl[c] = v[c] - v[l] - u[c] + u[c - W]; } });
            Rows(2, H - 2, y => {
                for (int x = 0; x < W; x++)
                {
                    int c = y * W + x, l = y * W + (x == 0 ? W - 1 : x - 1), r = y * W + (x == W - 1 ? 0 : x + 1);
                    float gx = Math.Abs(curl[r]) - Math.Abs(curl[l]), gy = Math.Abs(curl[c + W]) - Math.Abs(curl[c - W]), m = (float)Math.Sqrt(gx * gx + gy * gy) + 0.5f, w = curl[c]; if (w > 60) w = 60; if (w < -60) w = -60;
                    float hot = 0.25f + Math.Min(1, t[c] * 2);
                    double n1 = Math.Sin(wx * 11 * x + y * 0.13 + T * 7 + ph[40]) * Math.Sin(wx * 23 * x - y * 0.09 - T * 9 + ph[41]), n2 = Math.Sin(wx * 37 * x + y * 0.21 + T * 15 + ph[42]);
                    u[c] += dt * (Swirl * gy / m * w * hot + Jitter * t[c] * (float)(n1 + 0.5 * n2));
                    v[c] -= dt * Swirl * gx / m * w * hot;
                }
            });
            Project(dt);
            var pu = u; var pv = v;
            Rows(0, H, y => {
                for (int x = 0; x < W; x++)
                {
                    float vx, vy, X = x - 0.5f, Y = y; Vel(X, Y, out vx, out vy); Vel(X - 0.5f * dt * vx, Y - 0.5f * dt * vy, out vx, out vy); u2[y * W + x] = Get(pu, X - dt * vx + 0.5f, Y - dt * vy, H) * 0.9992f;
                }
            });
            Rows(0, H + 1, y => {
                for (int x = 0; x < W; x++)
                {
                    float vx, vy, X = x, Y = y - 0.5f; Vel(X, Y, out vx, out vy); Vel(X - 0.5f * dt * vx, Y - 0.5f * dt * vy, out vx, out vy); v2[y * W + x] = Get(pv, X - dt * vx, Y - dt * vy + 0.5f, H + 1) * 0.9992f;
                }
            });
            // Heat: forward and back again, then corrected. Keeps edges crisp.
            Rows(0, H, y => { for (int x = 0; x < W; x++) { float vx, vy; Vel(x, y, out vx, out vy); Vel(x - 0.5f * dt * vx, y - 0.5f * dt * vy, out vx, out vy); a[y * W + x] = Get(t, x - dt * vx, y - dt * vy, H); } });
            Rows(0, H, y => {
                for (int x = 0; x < W; x++)
                {
                    float vx, vy; Vel(x, y, out vx, out vy); Vel(x + 0.5f * dt * vx, y + 0.5f * dt * vy, out vx, out vy); int c = y * W + x; float back = Get(a, x + dt * vx, y + dt * vy, H), val = a[c] + 0.5f * (t[c] - back);
                    Vel(x, y, out vx, out vy); float sx = x - dt * vx, sy = y - dt * vy; sy = sy < 0 ? 0 : sy > H - 1.001f ? H - 1.001f : sy; int i = (int)Math.Floor(sx) % W; if (i < 0) i += W; int i2 = i + 1 == W ? 0 : i + 1, k = (int)sy * W;
                    float p = t[k + i], q = t[k + i2], r = t[k + W + i], s = t[k + W + i2], lo = Math.Min(Math.Min(p, q), Math.Min(r, s)), hi = Math.Max(Math.Max(p, q), Math.Max(r, s));
                    val = val < lo ? lo : val > hi ? hi : val;
                    // Burn-out: steady, and faster where the gas is already cool, which leaves clean dark gaps.
                    val -= dt * Cool * (0.75f + 1.1f * (1 - val) * (1 - val)); b[c] = val < 0 ? 0 : val;
                }
            });
            var z = u; u = u2; u2 = z; z = v; v = v2; v2 = z; z = t; t = b; b = z;
        }

        void Project(float dt)
        {
            Rows(0, H, y => { for (int x = 0; x < W; x++) { int c = y * W + x, r = y * W + (x == W - 1 ? 0 : x + 1); float hot = t[c]; div[c] = u[r] - u[c] + v[c + W] - v[c] - Expand * hot * (1 - hot); } });
            Array.Copy(div, R[0], div.Length); Array.Clear(P[0], 0, P[0].Length);
            for (int i = 0; i < 3; i++) Cycle(0);
            var p = P[0];
            Rows(0, H, y => { for (int x = 0; x < W; x++) { int c = y * W + x, l = y * W + (x == 0 ? W - 1 : x - 1); u[c] -= p[c] - p[l]; if (y > 0) v[c] -= p[c] - p[c - W]; else v[c] -= p[c]; } });
        }

        void Smooth(int l, int times)
        {
            int w = W >> l, h = H >> l; var p = P[l]; var r = R[l];
            for (int n = 0; n < times * 2; n++)
            {
                int col = n & 1;
                Rows(0, h, y => {
                    for (int x = (y + col) & 1; x < w; x += 2)
                    {
                        int c = y * w + x; float s = p[y * w + (x == 0 ? w - 1 : x - 1)] + p[y * w + (x == w - 1 ? 0 : x + 1)]; float k = 4;
                        if (y > 0) s += p[c - w]; if (y < h - 1) s += p[c + w]; else k = 3;
                        p[c] = (s - r[c]) / k;
                    }
                });
            }
        }

        void Cycle(int l)
        {
            if (l == levels - 1) { Smooth(l, 24); return; }
            Smooth(l, 2); int w = W >> l, h = H >> l, w2 = w / 2, h2 = h / 2; var p = P[l]; var r = R[l]; var r2 = R[l + 1]; var p2 = P[l + 1]; Array.Clear(p2, 0, p2.Length);
            Func<int, int, float> res = (x, y) => {
                int c = y * w + x; float s = p[y * w + (x == 0 ? w - 1 : x - 1)] + p[y * w + (x == w - 1 ? 0 : x + 1)], k = 4; if (y > 0) s += p[c - w]; if (y < h - 1) s += p[c + w]; else k = 3; return r[c] - (s - k * p[c]);
            };
            Rows(0, h2, y => { for (int x = 0; x < w2; x++) r2[y * w2 + x] = res(2 * x, 2 * y) + res(2 * x + 1, 2 * y) + res(2 * x, 2 * y + 1) + res(2 * x + 1, 2 * y + 1); });
            Cycle(l + 1);
            Rows(0, h, y => {
                int j = y >> 1, j2 = (y & 1) == 0 ? j - 1 : j + 1; bool top = j2 < 0; if (j2 >= h2) j2 = h2 - 1;
                for (int x = 0; x < w; x++)
                {
                    int i = x >> 1, i2 = (x & 1) == 0 ? (i == 0 ? w2 - 1 : i - 1) : (i == w2 - 1 ? 0 : i + 1);
                    float near = 0.75f * p2[j * w2 + i] + 0.25f * p2[j * w2 + i2], far = top ? 0 : 0.75f * p2[j2 * w2 + i] + 0.25f * p2[j2 * w2 + i2]; p[y * w + x] += 0.75f * near + 0.25f * far;
                }
            });
            Smooth(l, 2);
        }
    }
}
